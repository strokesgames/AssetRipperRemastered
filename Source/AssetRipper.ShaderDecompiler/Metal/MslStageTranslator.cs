using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates the vertex or fragment entry function of an MSL program, as Unity's compilers write it, into HLSL pieces.
/// </summary>
/// <remarks>
/// <para>
/// The entry function's parameters carry the bindings: <c>[[stage_in]]</c> structs become the input struct,
/// <c>[[buffer(n)]]</c> references become cbuffers (<c>VGlobals</c>, <c>FGlobals</c> and <c>_Globals</c> become loose
/// uniforms, which HLSL collects in <c>$Globals</c> as the original did), <c>[[texture(n)]]</c> and <c>[[sampler(n)]]</c>
/// become texture objects and sampler states, and system values such as <c>[[vertex_id]]</c> become parameters with
/// semantics. Parameters behind a false function constant are dropped.
/// </para>
/// <para>
/// HLSLcc names the struct members after the original semantics (<c>TEXCOORD0</c>, <c>POSITION0</c>); SPIRV-Cross after
/// the variables (<c>in_var_TEXCOORD0</c>). Both are read back into semantics.
/// </para>
/// <para>
/// Metal's clip space, depth range and texture origin match Direct3D's, so positions and coordinates need no conversion.
/// The only difference is the fragment position: its w is 1/w in Metal and w in Direct3D.
/// </para>
/// </remarks>
internal static partial class MslStageTranslator
{
	private static readonly HashSet<string> GlobalBufferNames = new(StringComparer.Ordinal)
	{
		"VGlobals", "FGlobals", "CGlobals", "_Globals", "Globals",
	};

	private static readonly string[] SemanticPrefixes = ["in_var_", "out_var_"];

	/// <summary>
	/// The name of the parameter that receives the Direct3D fragment position.
	/// </summary>
	public const string FragmentPositionParameter = "hlsl_Position";

	/// <summary>
	/// Translates the entry function <paramref name="entryPoint"/> of <paramref name="program"/>.
	/// </summary>
	/// <param name="program">The parsed program.</param>
	/// <param name="entryPoint">The entry function name from the program header.</param>
	/// <param name="stage">The stage the program belongs to.</param>
	/// <param name="inputStructName">The HLSL name of the stage input struct.</param>
	/// <param name="outputStructName">The HLSL name of the stage output struct.</param>
	/// <param name="parameters">Unity's parameters of the program, used for the length of struct arrays, or null.</param>
	/// <param name="normalMapTextures">The textures whose samples are converted for a mobile program, see <see cref="Hlsl.NormalMapSamples"/>, or null for none.</param>
	/// <exception cref="MetalProgramException">The program has no entry function for <paramref name="stage"/>.</exception>
	public static MetalStageTranslation Translate(MslProgram program, string entryPoint, ShaderType stage, string inputStructName, string outputStructName, ShaderParameters? parameters, IReadOnlyCollection<string>? normalMapTextures = null)
	{
		string qualifier = stage switch
		{
			ShaderType.Vertex => "vertex",
			ShaderType.Fragment => "fragment",
			_ => throw new MetalProgramException($"{stage} programs are not supported."),
		};
		MslFunctionDeclaration entry = program.EntryPoints.FirstOrDefault(f => string.Equals(f.Name, entryPoint, StringComparison.Ordinal) && f.StageQualifier == qualifier)
			?? program.EntryPoints.FirstOrDefault(f => f.StageQualifier == qualifier)
			?? throw new MetalProgramException($"The program has no {qualifier} function.");
		if (entry.GetAttribute("patch") is { } patch)
		{
			// Unity runs the vertex and hull programs of a tessellated pass in a compute kernel and the domain program as this
			// post-tessellation vertex function, which reads the kernel's control points; neither is a vertex program.
			throw new MetalProgramException($"The vertex program is a Metal post-tessellation vertex function ([[patch({string.Join(", ", patch.Arguments)})]]) that runs the domain program; Metal tessellation is not converted.");
		}

		MslStageContext context = new(program, stage);
		context.NormalMapTextures.UnionWith(normalMapTextures ?? []);
		MetalStageTranslation result = new(stage);
		if (stage == ShaderType.Fragment && entry.GetAttribute("early_fragment_tests") is not null)
		{
			result.FunctionAttributes.Add("[earlydepthstencil]");
		}
		DefineGlobals(context, program);

		context.PushScope();
		ReadParameters(context, result, entry, inputStructName, parameters);
		MslType returnType = context.ResolveType(entry.ReturnType);
		if (returnType.Kind == MslTypeKind.Struct)
		{
			result.Output = new MetalIoStruct(string.Empty, ReadIoMembers(context, result, returnType.Name, stage, isInput: false));
			context.StructRenames[returnType.Name] = outputStructName;
		}
		else if (returnType.Kind != MslTypeKind.Void)
		{
			context.ReportUnsupported($"entry function returning {entry.ReturnType}");
		}

		TranslateBody(context, result, entry, returnType);
		return result;
	}

	/// <summary>
	/// Translates the body of <paramref name="entry"/>, whose parameters are read, and collects the declarations and diagnostics.
	/// </summary>
	private static void TranslateBody(MslStageContext context, MetalStageTranslation result, MslFunctionDeclaration entry, MslType returnType)
	{
		context.InitializeLocals = MslStatementTranslator.RemovesBranches(entry.Body!.Statements, context.Constants);
		MslStatementTranslator statements = new(context, returnType);
		statements.TranslateStatements(entry.Body.Statements, result.Body, 0);
		context.PopScope();

		List<MetalDeclaration> resources = DeclareResources(context);
		result.Declarations.AddRange(context.CodeDeclarations.Where(d => d.Kind == MetalDeclarationKind.Struct));
		result.Declarations.AddRange(resources);
		result.Declarations.AddRange(context.CodeDeclarations.Where(d => d.Kind != MetalDeclarationKind.Struct));
		result.Unsupported.AddRange(context.Unsupported);
		result.Assumptions.AddRange(context.Constants.Assumptions);
		result.RequiresShaderModel5 |= context.RequiresShaderModel5;
		result.RequiresWaveOperations |= context.RequiresWaveOperations;
	}

	private static void DefineGlobals(MslStageContext context, MslProgram program)
	{
		foreach (MslGlobalVariableDeclaration global in program.Declarations.OfType<MslGlobalVariableDeclaration>())
		{
			MslDeclarationStatement declaration = global.Declaration;
			foreach (MslDeclarator declarator in declaration.Declarators)
			{
				MslType type = context.GetDeclaredType(declaration.Type, declarator);
				if (declarator.GetAttribute("function_constant") is not null)
				{
					context.Constants.DefineFunctionConstant(declarator.Name, type);
				}
				else if (type.Kind == MslTypeKind.Sampler && declarator.Initializer is MslCallExpression samplerArguments)
				{
					MslSamplerBinding binding = new(MslSamplerNames.GetInlineName(declarator.Name, samplerArguments.Arguments), true);
					binding.IsComparison = MslSamplerNames.IsComparison(samplerArguments.Arguments);
					context.Samplers[declarator.Name] = binding;
				}
				else if (type.Kind == MslTypeKind.Scalar && declarator.Initializer is not null && context.Constants.TryEvaluate(declarator.Initializer) is { } value)
				{
					context.Constants.Define(declarator.Name, value);
				}
				else
				{
					context.GlobalVariables[declarator.Name] = declaration;
				}
			}
		}
	}

	private static bool IsEnabled(MslStageContext context, MslDeclarator declarator)
	{
		MslAttribute? functionConstant = declarator.GetAttribute("function_constant");
		if (functionConstant is null)
		{
			return true;
		}
		MslConstant? value = context.Constants.TryEvaluate(new MslIdentifierExpression(functionConstant.Argument));
		return value is not { } known || known.IsTrue;
	}

	private static void ReadParameters(MslStageContext context, MetalStageTranslation result, MslFunctionDeclaration entry, string inputStructName, ShaderParameters? parameters)
	{
		foreach (MslParameter parameter in entry.Parameters)
		{
			MslDeclarator declarator = parameter.Declarator;
			if (!IsEnabled(context, declarator))
			{
				continue;
			}
			MslType type = context.GetDeclaredType(parameter.Type, declarator);
			if (declarator.GetAttribute("stage_in") is not null)
			{
				if (type.Kind != MslTypeKind.Struct)
				{
					context.ReportUnsupported($"stage input of type {parameter.Type}");
					continue;
				}
				string name = context.DeclareLocal(parameter.Name, type);
				context.StageInputName = parameter.Name;
				result.Input = new MetalIoStruct(name, ReadIoMembers(context, result, type.Name, context.Stage, isInput: true));
				context.StructRenames[type.Name] = inputStructName;
			}
			else if (declarator.GetAttribute("buffer") is not null)
			{
				ReadBuffer(context, parameter, parameters);
			}
			else if (declarator.GetAttribute("texture") is { } textureBinding && type.Kind == MslTypeKind.Texture)
			{
				context.Textures[parameter.Name] = type;
				if (type.IsWritableTexture && MslDeviceBuffers.GetRegister(context, textureBinding) is >= 0 and int textureRegister)
				{
					context.UavRegisters[parameter.Name] = textureRegister;
				}
				// Read-write textures and multisampled textures without a sample count need Shader Model 5 (4.1 for the latter).
				if (type.IsWritableTexture || type.Name.Contains("_ms", StringComparison.Ordinal))
				{
					context.RequiresShaderModel5 = true;
				}
			}
			else if (declarator.GetAttribute("sampler") is not null)
			{
				context.Samplers[parameter.Name] = new MslSamplerBinding(MslStageContext.GetSafeName(parameter.Name), false);
			}
			else
			{
				ReadSystemValue(context, result, parameter, type);
			}
		}
	}

	private static void ReadBuffer(MslStageContext context, MslParameter parameter, ShaderParameters? parameters)
	{
		MslTypeReference reference = parameter.Type;
		if (reference.AddressSpace == "device")
		{
			MslDeviceBuffers.Read(context, parameter);
			return;
		}
		MslType type = context.ResolveType(reference);
		if (type.Kind != MslTypeKind.Struct)
		{
			context.ReportUnsupported($"buffer {parameter.Name} of type {reference}");
			return;
		}
		string name = parameter.Name;
		if (reference.PointerDepth > 0)
		{
			string arrayName = GetStructArrayName(type.Name);
			int length = GetStructArrayLength(parameters, name, arrayName);
			if (length <= 0)
			{
				context.ReportUnsupported($"length of the struct array {arrayName} in {name}");
				length = 1;
			}
			context.Buffers[name] = new MslBufferBinding(name, MslBufferKind.StructArray, type.Name, arrayName, length, false);
			return;
		}
		MslBufferKind kind = GlobalBufferNames.Contains(name) ? MslBufferKind.Globals : MslBufferKind.ConstantBuffer;
		context.Buffers[name] = new MslBufferBinding(name, kind, type.Name, string.Empty, 0, false);
	}

	/// <summary>
	/// The name of the array variable of a struct array buffer: HLSLcc names the element struct after it, with a <c>_Type</c> suffix.
	/// </summary>
	private static string GetStructArrayName(string structName)
	{
		if (structName.EndsWith("_Type", StringComparison.Ordinal))
		{
			return structName[..^"_Type".Length];
		}
		return structName.StartsWith("type_", StringComparison.Ordinal) ? structName["type_".Length..] : structName + "_Array";
	}

	private static int GetStructArrayLength(ShaderParameters? parameters, string bufferName, string arrayName)
	{
		ConstantBuffer? buffer = parameters?.FindConstantBuffer(bufferName);
		if (buffer is null)
		{
			return 0;
		}
		StructParameter? structParameter = buffer.Structs.FirstOrDefault(s => string.Equals(s.Name, arrayName, StringComparison.Ordinal)) ?? buffer.Structs.FirstOrDefault();
		if (structParameter is not null && structParameter.ArraySize > 0)
		{
			return structParameter.ArraySize;
		}
		return structParameter is not null && structParameter.Size > 0 ? buffer.Size / structParameter.Size : 0;
	}

	private static void ReadSystemValue(MslStageContext context, MetalStageTranslation result, MslParameter parameter, MslType type)
	{
		MslDeclarator declarator = parameter.Declarator;
		string? semantic = null;
		foreach (MslAttribute attribute in declarator.Attributes)
		{
			semantic ??= attribute.Name switch
			{
				"vertex_id" => "SV_VertexID",
				"instance_id" => "SV_InstanceID",
				"front_facing" => "SV_IsFrontFace",
				"sample_id" => "SV_SampleIndex",
				"sample_mask" => "SV_Coverage",
				"render_target_array_index" => "SV_RenderTargetArrayIndex",
				"viewport_array_index" => "SV_ViewportArrayIndex",
				"primitive_id" => "SV_PrimitiveID",
				"position" => "SV_POSITION",
				"base_vertex" or "base_instance" => string.Empty,
				"thread_index_in_simdgroup" or "threads_per_simdgroup" or "thread_index_in_quadgroup" => "wave",
				"thread_position_in_grid" when context.IsKernel => "SV_DispatchThreadID",
				"threadgroup_position_in_grid" when context.IsKernel => "SV_GroupID",
				"thread_position_in_threadgroup" when context.IsKernel => "SV_GroupThreadID",
				"thread_index_in_threadgroup" when context.IsKernel => "SV_GroupIndex",
				"threads_per_threadgroup" when context.IsKernel => "numthreads",
				_ => null,
			};
		}
		if (semantic is null || !type.IsNumeric)
		{
			context.ReportUnsupported($"entry parameter {parameter.Type} {parameter.Name} [[{string.Join(", ", declarator.Attributes)}]]");
			context.DeclareLocal(parameter.Name, type.IsNumeric ? type : MslType.Unknown);
			return;
		}
		string name = context.DeclareLocal(parameter.Name, type);
		string hlslType = type.GetHlslName();
		switch (semantic)
		{
			case "":
				// Direct3D's vertex and instance IDs do not include the base vertex or instance, so they count as 0.
				result.Prologue.Add($"{hlslType} {name} = 0;");
				result.Notes.Add($"{parameter.Name} (base vertex or instance) is 0 in Direct3D's vertex and instance IDs.");
				break;
			case "wave":
				{
					// The lane of a SIMD-group or quad-group is a wave intrinsic in HLSL, not an input.
					string lane = declarator.GetAttribute("threads_per_simdgroup") is not null ? "WaveGetLaneCount()"
						: declarator.GetAttribute("thread_index_in_quadgroup") is not null ? "(WaveGetLaneIndex() & 3u)"
						: "WaveGetLaneIndex()";
					result.Prologue.Add($"{hlslType} {name} = {lane};");
					context.RequiresWaveOperations = true;
				}
				break;
			case "numthreads":
				// The threadgroup size is the kernel's [numthreads], which MetalKernelWriter declares as a constant.
				result.Prologue.Add($"{hlslType} {name} = ({hlslType}){MetalKernelWriter.ThreadGroupSizeName};");
				break;
			case "SV_POSITION":
				// Metal passes 1/w in the w component of the fragment position, Direct3D passes w.
				result.SpecialParameters.Add(new MetalEntryParameter("float4", FragmentPositionParameter, semantic));
				result.Prologue.Add($"{hlslType} {name} = float4({FragmentPositionParameter}.xyz, 1.0 / {FragmentPositionParameter}.w);");
				break;
			default:
				if (semantic is "SV_SampleIndex" or "SV_Coverage")
				{
					context.RequiresShaderModel5 = true;
				}
				result.SpecialParameters.Add(new MetalEntryParameter(hlslType, name, semantic));
				break;
		}
	}

	private static List<MetalIoMember> ReadIoMembers(MslStageContext context, MetalStageTranslation result, string structName, ShaderType stage, bool isInput)
	{
		List<MetalIoMember> members = [];
		if (!context.Structs.TryGetValue(structName, out MslStructDeclaration? declaration))
		{
			context.ReportUnsupported($"struct {structName}");
			return members;
		}
		foreach (MslDeclarationStatement statement in declaration.Members)
		{
			foreach (MslDeclarator declarator in statement.Declarators)
			{
				MslType type = context.GetDeclaredType(statement.Type, declarator);
				int arrayLength = 0;
				if (type.Kind == MslTypeKind.Array && type.Element is not null)
				{
					arrayLength = type.ArrayLength;
					type = type.Element;
				}
				if (!type.IsNumeric)
				{
					context.ReportUnsupported($"stage member {statement.Type} {declarator.Name}");
					continue;
				}
				string? semantic = GetSemantic(declarator, stage, isInput, result);
				if (semantic is null)
				{
					context.ReportUnsupported($"stage member {declarator.Name} [[{string.Join(", ", declarator.Attributes)}]]");
					semantic = "TEXCOORD" + (15 - members.Count).ToString(CultureInfo.InvariantCulture);
				}
				members.Add(new MetalIoMember(MslStageContext.GetSafeName(declarator.Name), type, semantic, GetInterpolation(statement.Type, declarator), arrayLength));
			}
		}
		return members;
	}

	private static string? GetSemantic(MslDeclarator declarator, ShaderType stage, bool isInput, MetalStageTranslation result)
	{
		foreach (MslAttribute attribute in declarator.Attributes)
		{
			switch (attribute.Name)
			{
				case "attribute":
					return GetSemanticFromName(declarator.Name) ?? "TEXCOORD" + attribute.Argument;
				case "user":
					return attribute.Argument.StartsWith("locn", StringComparison.Ordinal)
						? GetSemanticFromName(declarator.Name) ?? "TEXCOORD" + attribute.Argument["locn".Length..]
						: attribute.Argument;
				case "position":
					return "SV_POSITION";
				case "color":
					return "SV_Target" + GetColorIndex(attribute.Argument, declarator.Name).ToString(CultureInfo.InvariantCulture);
				case "depth":
					if (attribute.Argument is "greater" or "less")
					{
						result.RequiresShaderModel5 = true;
						return attribute.Argument == "greater" ? "SV_DepthGreaterEqual" : "SV_DepthLessEqual";
					}
					return "SV_Depth";
				case "sample_mask":
					result.RequiresShaderModel5 = true;
					return "SV_Coverage";
				case "render_target_array_index":
					return "SV_RenderTargetArrayIndex";
				case "viewport_array_index":
					return "SV_ViewportArrayIndex";
				case "point_size":
					return "PSIZE";
				case "clip_distance":
					return "SV_ClipDistance";
			}
		}
		return null;
	}

	/// <summary>
	/// The render target index of a <c>[[color(n)]]</c> output: the number, the index in a remap constant such as
	/// <c>rp_output_remap_1</c>, or the digits at the end of the member name.
	/// </summary>
	private static int GetColorIndex(string argument, string memberName)
	{
		Match digits = TrailingDigits().Match(argument);
		if (digits.Success)
		{
			return int.Parse(digits.Value, CultureInfo.InvariantCulture);
		}
		digits = TrailingDigits().Match(memberName);
		return digits.Success ? int.Parse(digits.Value, CultureInfo.InvariantCulture) : 0;
	}

	/// <summary>
	/// The semantic a member name encodes: HLSLcc uses the semantic itself (<c>TEXCOORD0</c>), SPIRV-Cross prefixes it with
	/// <c>in_var_</c> or <c>out_var_</c>. Returns null when the name is not a semantic.
	/// </summary>
	public static string? GetSemanticFromName(string name)
	{
		string text = name;
		foreach (string prefix in SemanticPrefixes)
		{
			if (text.StartsWith(prefix, StringComparison.Ordinal))
			{
				text = text[prefix.Length..];
				break;
			}
		}
		return SemanticName().IsMatch(text) ? text : null;
	}

	private static string GetInterpolation(MslTypeReference type, MslDeclarator declarator)
	{
		foreach (MslAttribute attribute in declarator.Attributes)
		{
			string? interpolation = attribute.Name switch
			{
				"flat" => "nointerpolation",
				"center_no_perspective" => "noperspective",
				"centroid_perspective" => "centroid",
				"centroid_no_perspective" => "centroid noperspective",
				"sample_perspective" => "sample",
				"sample_no_perspective" => "sample noperspective",
				_ => null,
			};
			if (interpolation is not null)
			{
				return interpolation;
			}
		}
		// SPIRV-Cross declares an input that is also read at other positions as interpolant<T, interpolation::...>.
		bool noPerspective = type.Name == "interpolant" && type.TemplateArguments.Count > 1 && type.TemplateArguments[1].Name == "interpolation::no_perspective";
		return noPerspective ? "noperspective" : string.Empty;
	}

	private static List<MetalDeclaration> DeclareResources(MslStageContext context)
	{
		List<MetalDeclaration> constantBuffers = [];
		List<MetalDeclaration> globals = [];
		List<MetalDeclaration> textures = [];
		List<MetalDeclaration> samplers = [];
		List<MetalDeclaration> buffers = [];
		Dictionary<string, int> registers = MslDeviceBuffers.AssignRegisters(
			context.Buffers.Values.Where(b => b.Register >= 0).Select(b => ("buffer:" + b.Name, b.Register))
				.Concat(context.UavRegisters.Select(t => ("texture:" + t.Key, t.Value))), context.IsKernel ? 0 : 1);
		foreach (MslBufferBinding buffer in context.Buffers.Values)
		{
			switch (buffer.Kind)
			{
				case MslBufferKind.Globals:
					foreach (string member in context.GetMemberDeclarations(buffer.StructName))
					{
						globals.Add(new MetalDeclaration(MetalDeclarationKind.Global, GetDeclaredName(member), [member]));
					}
					break;
				case MslBufferKind.ConstantBuffer:
					{
						List<string> lines = [$"cbuffer {buffer.Name}", "{"];
						lines.AddRange(context.GetMemberDeclarations(buffer.StructName).Select(m => "\t" + m));
						lines.Add("};");
						constantBuffers.Add(new MetalDeclaration(MetalDeclarationKind.ConstantBuffer, buffer.Name, lines));
					}
					break;
				case MslBufferKind.StructArray:
					{
						context.RequestStruct(buffer.StructName);
						List<string> lines = [$"cbuffer {buffer.Name}", "{", $"\t{buffer.StructName} {buffer.ArrayName}[{buffer.ArrayLength.ToString(CultureInfo.InvariantCulture)}];", "};"];
						constantBuffers.Add(new MetalDeclaration(MetalDeclarationKind.ConstantBuffer, buffer.Name, lines));
					}
					break;
				case MslBufferKind.StructuredBuffer:
				case MslBufferKind.RawBuffer:
					{
						int register = registers.TryGetValue("buffer:" + buffer.Name, out int assigned) ? assigned : -1;
						buffers.Add(new MetalDeclaration(MetalDeclarationKind.Buffer, buffer.Name, [MslDeviceBuffers.Declare(context, buffer, register)]));
					}
					break;
			}
		}
		foreach ((string name, MslType texture) in context.Textures)
		{
			string binding = registers.TryGetValue("texture:" + name, out int register) ? $" : register(u{register.ToString(CultureInfo.InvariantCulture)})" : string.Empty;
			textures.Add(new MetalDeclaration(MetalDeclarationKind.Texture, name, [$"{MslTextureMethods.GetHlslType(texture)} {name}{binding};"]));
		}
		foreach (MslSamplerBinding sampler in context.Samplers.Values.DistinctBy(s => s.Name, StringComparer.Ordinal))
		{
			if (sampler.IsComparison && sampler.IsSampling && !sampler.IsInline)
			{
				context.ReportUnsupported($"sampler {sampler.Name} used both with and without comparison");
			}
			string type = sampler.IsComparison ? "SamplerComparisonState" : "SamplerState";
			samplers.Add(new MetalDeclaration(MetalDeclarationKind.Sampler, sampler.Name, [$"{type} {sampler.Name};"]));
		}
		return [.. constantBuffers, .. globals, .. textures, .. samplers, .. buffers];
	}

	private static string GetDeclaredName(string declaration)
	{
		Match match = DeclaredName().Match(declaration);
		return match.Success ? match.Groups[1].Value : declaration;
	}

	[GeneratedRegex(@"\d+$")]
	private static partial Regex TrailingDigits();

	[GeneratedRegex(@"^[A-Za-z_]+\d*$")]
	private static partial Regex SemanticName();

	[GeneratedRegex(@"(\w+)(\[\d+\])*;$")]
	private static partial Regex DeclaredName();
}
