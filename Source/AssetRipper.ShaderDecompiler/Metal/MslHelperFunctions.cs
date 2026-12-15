using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates the helper functions an entry function calls, on first use, and instantiates templates.
/// </summary>
/// <remarks>
/// HLSLcc defines helpers such as <c>bitFieldInsert</c> as C++ templates over the vector type. HLSL has no templates but
/// overloads, so each template is written once per argument type it is called with, under the same name.
/// Helpers are added after the helpers they call, so every function is declared before its first use.
/// </remarks>
internal sealed class MslHelperFunctions(MslStageContext context)
{
	private readonly Dictionary<string, (string Name, MslType ReturnType)> translated = new(StringComparer.Ordinal);
	private readonly HashSet<string> inProgress = new(StringComparer.Ordinal);
	private readonly HashSet<string> textureSizeHelpers = new(StringComparer.Ordinal);
	private bool normalMapHelper;

	/// <summary>
	/// The name of the helper that returns the size of a texture as <c>uint4(width, height, depth or slices, levels or samples)</c>.
	/// </summary>
	public const string TextureSizeFunction = "mtl_GetDimensions";

	/// <summary>
	/// Translates the helper <paramref name="name"/> for arguments of <paramref name="argumentTypes"/> if it was not translated yet.
	/// </summary>
	/// <returns>False when no overload fits or the function calls itself.</returns>
	public bool Request(string name, IReadOnlyList<MslType> argumentTypes, out string hlslName, out MslType returnType)
	{
		hlslName = name;
		returnType = MslType.Unknown;
		if (!context.Functions.TryGetValue(name, out List<MslFunctionDeclaration>? overloads))
		{
			return false;
		}
		MslFunctionDeclaration? function = overloads.FirstOrDefault(f => f.Parameters.Count == argumentTypes.Count) ?? overloads.FirstOrDefault();
		if (function?.Body is null)
		{
			return false;
		}

		Dictionary<string, MslType> bindings = BindTemplate(function, argumentTypes);
		string key = name + "(" + string.Join(",", function.Parameters.Select(p => p.Type.Name)) + ")" + string.Join(",", bindings.Select(b => $"{b.Key}={b.Value}"));
		if (translated.TryGetValue(key, out (string Name, MslType ReturnType) existing))
		{
			hlslName = existing.Name;
			returnType = existing.ReturnType;
			return true;
		}
		if (!inProgress.Add(key))
		{
			context.ReportUnsupported($"recursive function {name}");
			return false;
		}

		try
		{
			foreach ((string parameter, MslType type) in bindings)
			{
				context.Aliases[parameter] = type;
			}
			returnType = context.ResolveType(function.ReturnType);
			MslType resolvedReturn = returnType;
			List<string> lines = [];
			context.WithIsolatedScopes(() => lines = Translate(function, resolvedReturn));
			context.AddFunction(new MetalDeclaration(MetalDeclarationKind.Function, key, lines));
			translated[key] = (name, returnType);
			return true;
		}
		finally
		{
			foreach (string parameter in bindings.Keys)
			{
				context.Aliases.Remove(parameter);
			}
			inProgress.Remove(key);
		}
	}

	private static Dictionary<string, MslType> BindTemplate(MslFunctionDeclaration function, IReadOnlyList<MslType> argumentTypes)
	{
		Dictionary<string, MslType> bindings = new(StringComparer.Ordinal);
		foreach (string parameter in function.TemplateParameters)
		{
			MslType? bound = null;
			for (int i = 0; i < function.Parameters.Count && i < argumentTypes.Count; i++)
			{
				if (string.Equals(function.Parameters[i].Type.Name, parameter, StringComparison.Ordinal) && argumentTypes[i].IsNumeric)
				{
					bound = argumentTypes[i];
					break;
				}
			}
			// HLSLcc's templates are bit operations, so an unknown argument type is most likely uint.
			bindings[parameter] = bound ?? MslType.UInt;
		}
		return bindings;
	}

	private List<string> Translate(MslFunctionDeclaration function, MslType returnType)
	{
		context.PushScope();
		List<string> parameters = [];
		foreach (MslParameter parameter in function.Parameters)
		{
			MslType type = context.GetDeclaredType(parameter.Type, parameter.Declarator);
			MslType element = type;
			string dimensions = string.Empty;
			while (element.Kind == MslTypeKind.Array && element.Element is not null)
			{
				dimensions += $"[{element.ArrayLength.ToString(CultureInfo.InvariantCulture)}]";
				element = element.Element;
			}
			bool isOutput = parameter.Type.IsReference && !parameter.Type.IsConst && parameter.Type.AddressSpace is "thread" or "";
			if (parameter.Type.PointerDepth > 0 || parameter.Type.AddressSpace is "device" or "threadgroup")
			{
				context.ReportUnsupported($"parameter {parameter.Name} of {function.Name} in {parameter.Type.AddressSpace} memory");
			}
			string name = context.DeclareLocal(parameter.Name, type);
			string prefix = isOutput ? "inout " : string.Empty;
			parameters.Add(element.Kind == MslTypeKind.Texture
				? $"{MslTextureMethods.GetHlslType(element)} {name}"
				: $"{prefix}{context.GetHlslTypeName(element)} {name}{dimensions}");
		}

		MslStatementTranslator statements = new(context, returnType);
		List<string> lines = [$"{(returnType.Kind == MslTypeKind.Void ? "void" : context.GetHlslTypeName(returnType))} {function.Name}({string.Join(", ", parameters)})"];
		lines.AddRange(statements.TranslateBlock(function.Body!));
		context.PopScope();
		return lines;
	}

	/// <summary>
	/// Declares the texture size helper for the HLSL type of <paramref name="texture"/> and returns its name.
	/// </summary>
	public string RequestTextureSize(MslType texture)
	{
		string type = MslTextureMethods.GetHlslType(texture);
		if (!textureSizeHelpers.Add(type))
		{
			return TextureSizeFunction;
		}
		string name = texture.Name;
		bool multisampled = name.Contains("_ms", StringComparison.Ordinal);
		bool array = name.Contains("_array", StringComparison.Ordinal);
		bool threeDimensional = name.Contains("3d", StringComparison.Ordinal);
		bool oneDimensional = name.Contains("1d", StringComparison.Ordinal);
		List<string> outputs = ["size.x"];
		if (!oneDimensional)
		{
			outputs.Add("size.y");
		}
		if (array || threeDimensional)
		{
			outputs.Add("size.z");
		}
		outputs.Add("size.w");
		string parameters = multisampled ? $"{type} t" : $"{type} t, uint lod";
		string arguments = multisampled ? string.Join(", ", outputs) : "lod, " + string.Join(", ", outputs);
		if (texture.IsWritableTexture)
		{
			// RW textures have no mip levels to query.
			outputs.RemoveAt(outputs.Count - 1);
			arguments = string.Join(", ", outputs);
			parameters = $"{type} t, uint lod";
			context.RequiresShaderModel5 = true;
		}
		context.AddFunction(new MetalDeclaration(MetalDeclarationKind.Function, $"{TextureSizeFunction}({type})",
		[
			$"uint4 {TextureSizeFunction}({parameters})",
			"{",
			"\tuint4 size = 0;",
			$"\tt.GetDimensions({arguments});",
			"\treturn size;",
			"}",
		]));
		return TextureSizeFunction;
	}

	/// <summary>
	/// Declares the helper that converts normal map samples for mobile programs (<see cref="NormalMapSamples.Mobile"/>) and returns its name.
	/// </summary>
	public string RequestNormalMap()
	{
		if (!normalMapHelper)
		{
			normalMapHelper = true;
			context.AddFunction(new MetalDeclaration(MetalDeclarationKind.Function, $"{NormalMapSamples.MobileName}(float4)", NormalMapSamples.Mobile.Split('\n')));
		}
		return NormalMapSamples.MobileName;
	}
}
