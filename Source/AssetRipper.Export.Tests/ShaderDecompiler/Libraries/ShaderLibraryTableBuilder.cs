using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Validation;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Builds the layout table of a Unity shader library from its sources, in the text form <see cref="AssetRipper.ShaderDecompiler.Hlsl.Libraries.ShaderLibrary"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The library is preprocessed for Direct3D 11 to find what it declares at global scope, and a fragment program that reads
/// one member of every constant buffer is compiled with it, whose reflection data gives the layouts the compiler builds,
/// unused members included (the compiler keeps every global in <c>$Globals</c>).
/// </para>
/// <para>
/// A keyword changes the declarations when defining it changes what the preprocessed library declares; every name tested
/// in a conditional of the library's files is tried. The identifiers are every name the library declares or defines as a macro.
/// </para>
/// </remarks>
internal static partial class ShaderLibraryTableBuilder
{
	/// <summary>
	/// The table and the names it was built from.
	/// </summary>
	/// <param name="Layout">The layout text.</param>
	/// <param name="Identifiers">Every identifier the library declares or defines, sorted.</param>
	/// <param name="Keywords">The keywords that change the declarations, sorted.</param>
	public sealed record class Table(string Layout, IReadOnlyList<string> Identifiers, IReadOnlyList<string> Keywords);

	/// <summary>
	/// Builds the table of the library that <paramref name="include"/> names.
	/// </summary>
	public static Table Build(string include, UnityIncludeResolver resolver)
	{
		HashSet<string> files = new(StringComparer.Ordinal);
		D3DShaderCompiler.IncludeResolver recording = (name, parent) =>
		{
			string? path = resolver.Resolve(name, parent);
			if (path is not null)
			{
				files.Add(path);
			}
			return path;
		};
		string source = $"#include \"{include}\"\n";
		HlslTopLevelScanner scanner = Scan(source, UnityLibrarySources.Direct3D11Defines, recording)
			?? throw new InvalidOperationException($"{include} does not preprocess.");

		StringBuilder layout = new();
		DxbcResourceDefinitions resources = CompileReadingEveryBuffer(source, scanner, resolver);
		DxbcConstantBufferDescription? globals = resources.ConstantBuffers.FirstOrDefault(b => b.Name == "$Globals");
		if (globals is not null)
		{
			AppendBuffer(layout, globals);
		}
		foreach ((string name, List<HlslTopLevelScanner.Variable> _) in scanner.Buffers)
		{
			DxbcConstantBufferDescription buffer = resources.ConstantBuffers.FirstOrDefault(b => b.Name == name)
				?? throw new InvalidOperationException($"The buffer {name} is not in the compiled program.");
			AppendBuffer(layout, buffer);
		}
		foreach (HlslTopLevelScanner.Variable variable in scanner.Globals.Where(v => !v.IsStatic && IsResource(v.Type)))
		{
			layout.Append(variable.Type.StartsWith("Sampler", StringComparison.Ordinal) || variable.Type.StartsWith("sampler", StringComparison.Ordinal) ? "sampler " : "resource ")
				.Append(variable.Type).Append(' ').Append(variable.Name);
			if (variable.ArraySize.Length > 0)
			{
				layout.Append('[').Append(variable.ArraySize).Append(']');
			}
			layout.Append('\n');
		}

		// The names the layout lists are compared through the layout; the identifiers are the other names the library
		// takes: functions, types, statics and the macros it defines for any graphics API Unity compiles for.
		HashSet<string> layoutNames = new(StringComparer.Ordinal);
		layoutNames.UnionWith(scanner.Globals.Where(v => !v.IsStatic).Select(v => v.Name));
		layoutNames.UnionWith(scanner.Buffers.SelectMany(b => b.Members).Select(m => m.Name));
		SortedSet<string> identifiers = new(StringComparer.Ordinal);
		identifiers.UnionWith(scanner.TypeAndFunctionNames);
		identifiers.UnionWith(scanner.Globals.Where(v => v.IsStatic).Select(v => v.Name));
		SortedSet<string> conditions = new(StringComparer.Ordinal);
		SortedSet<string> macros = new(StringComparer.Ordinal);
		foreach (string file in files)
		{
			string text = File.ReadAllText(file);
			macros.UnionWith(Define().Matches(text).Select(m => m.Groups[1].Value));
			foreach (Match line in Conditional().Matches(text))
			{
				conditions.UnionWith(Identifier().Matches(line.Groups[1].Value).Select(m => m.Value).Where(n => n != "defined"));
			}
		}
		foreach (string api in (ReadOnlySpan<string>)["SHADER_API_D3D11", "SHADER_API_VULKAN", "SHADER_API_GLES3", "SHADER_API_METAL", "SHADER_API_GLCORE"])
		{
			List<KeyValuePair<string, string>> defines = [.. UnityLibrarySources.Direct3D11Defines.Where(d => d.Key != "SHADER_API_D3D11"), new(api, "1")];
			if (api is "SHADER_API_GLES3" or "SHADER_API_METAL")
			{
				defines.Add(new("SHADER_API_MOBILE", "1"));
			}
			identifiers.UnionWith(FindDefinedMacros(source, macros, defines, resolver));
		}
		identifiers.RemoveWhere(name => layoutNames.Contains(name) || name.EndsWith("_INCLUDED", StringComparison.Ordinal));

		string signature = GetSignature(scanner);
		List<string> keywords = [];
		foreach (string condition in conditions)
		{
			if (condition.StartsWith("SHADER_API_", StringComparison.Ordinal) || condition.EndsWith("_INCLUDED", StringComparison.Ordinal)
				|| UnityLibrarySources.Direct3D11Defines.Any(d => d.Key == condition))
			{
				continue;
			}
			List<KeyValuePair<string, string>> defines = [.. UnityLibrarySources.Direct3D11Defines, new(condition, "1")];
			HlslTopLevelScanner? withKeyword = Scan(source, defines, resolver.Resolve);
			if (withKeyword is null || GetSignature(withKeyword) != signature)
			{
				keywords.Add(condition);
			}
		}
		return new Table(layout.ToString(), [.. identifiers], keywords);
	}

	/// <summary>
	/// The names of <paramref name="candidates"/> that are macros after the library is included with <paramref name="defines"/>.
	/// </summary>
	private static IEnumerable<string> FindDefinedMacros(string source, IReadOnlyCollection<string> candidates, IReadOnlyList<KeyValuePair<string, string>> defines, UnityIncludeResolver resolver)
	{
		List<string> names = [.. candidates];
		StringBuilder probe = new(source);
		for (int i = 0; i < names.Count; i++)
		{
			probe.Append("#ifdef ").Append(names[i]).Append("\nmacro_probe_").Append(i.ToString(CultureInfo.InvariantCulture)).Append("\n#endif\n");
		}
		D3DCompileResult preprocessed = D3DShaderCompiler.Preprocess(probe.ToString(), defines, resolver.Resolve);
		if (!preprocessed.Success)
		{
			// A configuration the library does not support defines nothing to compare.
			return [];
		}
		string text = Encoding.UTF8.GetString(preprocessed.Bytecode);
		return MacroProbe().Matches(text).Select(m => names[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)]);
	}

	private static HlslTopLevelScanner? Scan(string source, IReadOnlyList<KeyValuePair<string, string>> defines, D3DShaderCompiler.IncludeResolver resolver)
	{
		D3DCompileResult preprocessed = D3DShaderCompiler.Preprocess(source, defines, resolver);
		return preprocessed.Success ? HlslTopLevelScanner.Scan(Encoding.UTF8.GetString(preprocessed.Bytecode)) : null;
	}

	/// <summary>
	/// The names and types of everything the library declares outside functions, to tell whether a keyword changes them.
	/// </summary>
	private static string GetSignature(HlslTopLevelScanner scanner)
	{
		StringBuilder builder = new();
		foreach (HlslTopLevelScanner.Variable variable in scanner.Globals)
		{
			builder.Append(variable.Type).Append(' ').Append(variable.Name).Append('[').Append(variable.ArraySize).Append(']').Append(variable.IsStatic ? 's' : 'g').Append(';');
		}
		foreach ((string name, List<HlslTopLevelScanner.Variable> members) in scanner.Buffers)
		{
			builder.Append("cbuffer ").Append(name).Append('{');
			foreach (HlslTopLevelScanner.Variable member in members)
			{
				builder.Append(member.Type).Append(' ').Append(member.Name).Append('[').Append(member.ArraySize).Append("];");
			}
			builder.Append('}');
		}
		return builder.ToString();
	}

	/// <summary>
	/// Compiles a fragment program that reads one member of every constant buffer and one global, so every buffer is in
	/// the reflection data with all its members.
	/// </summary>
	private static DxbcResourceDefinitions CompileReadingEveryBuffer(string source, HlslTopLevelScanner scanner, UnityIncludeResolver resolver)
	{
		StringBuilder code = new(source);
		code.Append("float4 frag() : SV_Target\n{\n\tfloat4 r = 0;\n");
		foreach ((string _, List<HlslTopLevelScanner.Variable> members) in scanner.Buffers)
		{
			HlslTopLevelScanner.Variable? member = members.FirstOrDefault(m => GetScalarAccess(m) is not null);
			if (member is not null)
			{
				code.Append("\tr.x += (float)(").Append(GetScalarAccess(member)).Append(");\n");
			}
		}
		HlslTopLevelScanner.Variable? global = scanner.Globals.FirstOrDefault(g => !g.IsStatic && GetScalarAccess(g) is not null);
		if (global is not null)
		{
			code.Append("\tr.x += (float)(").Append(GetScalarAccess(global)).Append(");\n");
		}
		code.Append("\treturn r;\n}\n");
		D3DCompileResult compiled = D3DShaderCompiler.Compile(code.ToString(), "frag", "ps_5_0", UnityLibrarySources.Direct3D11Defines, resolver.Resolve);
		if (!compiled.Success)
		{
			throw new InvalidOperationException(compiled.Messages);
		}
		return DxbcContainer.Parse(compiled.Bytecode).ResourceDefinitions ?? throw new InvalidOperationException("No reflection data.");
	}

	/// <summary>
	/// An expression that reads one scalar of a numeric variable, or null for other types.
	/// </summary>
	private static string? GetScalarAccess(HlslTopLevelScanner.Variable variable)
	{
		Match match = NumericType().Match(variable.Type);
		if (!match.Success)
		{
			return null;
		}
		string access = variable.Name + (variable.ArraySize.Length > 0 ? "[0]" : string.Empty);
		if (match.Groups[4].Success)
		{
			return access + "._m00";
		}
		return match.Groups[3].Success ? access + ".x" : access;
	}

	private static bool IsResource(string type)
	{
		return type.StartsWith("Texture", StringComparison.Ordinal) || type.StartsWith("RWTexture", StringComparison.Ordinal)
			|| type.Contains("Buffer", StringComparison.Ordinal) || type.StartsWith("Sampler", StringComparison.Ordinal)
			|| type.StartsWith("sampler", StringComparison.Ordinal);
	}

	private static void AppendBuffer(StringBuilder layout, DxbcConstantBufferDescription buffer)
	{
		layout.Append("cbuffer ").Append(buffer.Name).Append(' ').Append(buffer.Size.ToString(CultureInfo.InvariantCulture)).Append('\n');
		foreach (DxbcConstantBufferVariable variable in buffer.Variables)
		{
			layout.Append(variable.StartOffset.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(GetDeclaration(variable)).Append('\n');
		}
	}

	/// <summary>
	/// The declaration of a reflected variable, in the form the decompiler writes members.
	/// </summary>
	private static string GetDeclaration(DxbcConstantBufferVariable variable)
	{
		DxbcVariableType type = variable.Type;
		string baseName = type.Type switch
		{
			1 => "bool",
			2 => "int",
			19 => "uint",
			_ => "float",
		};
		string typeName = type.Class switch
		{
			2 or 3 => $"{baseName}{type.Rows}x{type.Columns}",
			5 => "struct",
			_ => type.Columns == 1 ? baseName : $"{baseName}{type.Columns}",
		};
		string array = type.Elements > 0 ? $"[{type.Elements.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;
		return $"{typeName} {variable.Name}{array}";
	}

	[GeneratedRegex(@"^\s*#\s*define\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Multiline)]
	private static partial Regex Define();

	[GeneratedRegex(@"^\s*#\s*(?:if|ifdef|ifndef|elif)\b(.*)$", RegexOptions.Multiline)]
	private static partial Regex Conditional();

	[GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]*")]
	private static partial Regex Identifier();

	[GeneratedRegex(@"\bmacro_probe_([0-9]+)\b")]
	private static partial Regex MacroProbe();

	[GeneratedRegex(@"^(float|half|int|uint|bool|real|min16float|min16int|min16uint)(([1-4])(x[1-4])?)?$")]
	private static partial Regex NumericType();
}
