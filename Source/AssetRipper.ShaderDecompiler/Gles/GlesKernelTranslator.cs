using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A compute kernel translated from GLSL: its declarations and its kernel function.
/// </summary>
/// <param name="Declarations">The resource, constant buffer, uniform and struct declarations.</param>
/// <param name="GroupShared">The <c>groupshared</c> variables, by name, with their declarations.</param>
/// <param name="Lines">The helper functions and the kernel function, one line each.</param>
/// <param name="Issues">Approximations the translation made.</param>
internal sealed record class GlesTranslatedKernel(IReadOnlyList<HlslDeclaration> Declarations, IReadOnlyList<(string Name, string Text)> GroupShared, IReadOnlyList<string> Lines, IReadOnlyList<string> Issues);

/// <summary>
/// Translates the GLSL of a Unity compute kernel (OpenGL ES 3.1 or OpenGL Core) to an HLSL kernel function.
/// </summary>
/// <remarks>
/// <para>
/// Unity's GLSL compute kernels come from HLSLcc, which translates the DXBC program of the kernel. The whole text is the kernel;
/// it is parsed and translated as a compute stage by <see cref="GlslStageTranslator"/>: <c>gl_GlobalInvocationID</c>,
/// <c>gl_WorkGroupID</c>, <c>gl_LocalInvocationID</c> and <c>gl_LocalInvocationIndex</c> become the thread ID parameters,
/// <c>shared</c> variables <c>groupshared</c> ones, the <c>local_size</c> layout the <c>[numthreads]</c> attribute, and the atomic
/// counter of a buffer its IncrementCounter and DecrementCounter.
/// </para>
/// <para>
/// The thread ID parameters take names no identifier of the source has (see <see cref="GlslStageTranslator.NameComputeParameters"/>),
/// because uniforms, buffers and textures keep their GLSL names, which bind them, and a parameter of the same name would hide them.
/// </para>
/// <para>
/// HLSLcc declares structured thread group memory as an array of an unnamed struct, which the GLSL parser does not read, so the
/// struct is named after the variable first. It writes one DXBC <c>sync</c> as a call per memory kind followed by
/// <c>barrier()</c>; the calls of one sync become one HLSL barrier again, which covers the memory of all of them.
/// </para>
/// </remarks>
internal static partial class GlesKernelTranslator
{
	/// <summary>
	/// Translates <paramref name="source"/> as the kernel function <paramref name="functionName"/>.
	/// </summary>
	/// <param name="source">The kernel's GLSL text.</param>
	/// <param name="functionName">The HLSL function name, which is the kernel name of the compute shader.</param>
	/// <param name="recordedThreadGroupSize">The thread group size Unity records, used when the text has no <c>local_size</c>.</param>
	/// <param name="options">What Unity's metadata tells about the program, or null for nothing.</param>
	/// <exception cref="GlslTranslationException">The kernel cannot be translated.</exception>
	public static GlesTranslatedKernel Translate(string source, string functionName, IReadOnlyList<int> recordedThreadGroupSize, GlesTranslationOptions? options = null)
	{
		GlslPreprocessorResult text = GlslPreprocessor.Process(NameSharedStructs(source), []);
		GlslTranslationUnit unit = GlslParser.Parse(text.Text);
		GlslStageTranslator stage = new(GlesShaderStage.Compute, unit, null, options);
		if (!stage.HasMain)
		{
			throw new GlslTranslationException("The kernel has no main function.");
		}
		IReadOnlyDictionary<string, string> parameterNames = stage.NameComputeParameters(FindIdentifiers(text.Text));
		if (stage.Inputs.Count > 0 || stage.Outputs.Count > 0)
		{
			throw new GlslTranslationException("The kernel declares inputs or outputs, which compute kernels do not have.");
		}
		GlesStageOutput output = stage.Translate(new Dictionary<string, string>(StringComparer.Ordinal), "return;");

		IReadOnlyList<int> size = stage.LocalSize.Count == 3 ? stage.LocalSize : recordedThreadGroupSize;
		string numThreads = string.Join(", ", Enumerable.Range(0, 3).Select(i => (i < size.Count ? Math.Max(size[i], 1) : 1).ToString(CultureInfo.InvariantCulture)));
		List<string> parameters = [];
		foreach ((string builtin, string type, string _, string semantic) in GlesBuiltinVariables.ComputeParameters)
		{
			if (output.BuiltinsUsed.Contains(builtin))
			{
				string name = parameterNames[builtin];
				if (output.Declarations.Any(d => d.Identifiers.Contains(name, StringComparer.Ordinal)) || output.GroupShared.Any(g => string.Equals(g.Name, name, StringComparison.Ordinal)))
				{
					// The translation named a declaration of its own like the parameter, which would hide it.
					throw new GlslTranslationException($"The thread ID parameter {name} has the name of a declaration.");
				}
				parameters.Add($"{type} {name} : {semantic}");
			}
		}

		List<string> lines = [];
		foreach (string helper in output.Helpers.Concat(output.Functions.Select(f => f.Text)))
		{
			lines.AddRange(helper.Split('\n'));
		}
		lines.Add($"[numthreads({numThreads})]");
		lines.Add($"void {functionName}({string.Join(", ", parameters)})");
		lines.Add("{");
		lines.AddRange(MergeBarriers(output.EntryBody));
		lines.Add("}");
		return new GlesTranslatedKernel(output.Declarations, output.GroupShared, lines, output.Issues);
	}

	/// <summary>
	/// Every identifier in <paramref name="source"/>, including those in comments, which can only make the set larger.
	/// </summary>
	public static HashSet<string> FindIdentifiers(string source)
	{
		HashSet<string> identifiers = new(StringComparer.Ordinal);
		foreach (Match match in Identifier().Matches(source))
		{
			identifiers.Add(match.Value);
		}
		return identifiers;
	}

	/// <summary>
	/// Names the unnamed struct of each <c>shared</c> array HLSLcc declares for structured thread group memory:
	/// <c>shared struct { uint value[1]; } TGSM0[64];</c> becomes a struct <c>TGSM0_type</c> and a variable of that type.
	/// </summary>
	public static string NameSharedStructs(string source)
	{
		return SharedStruct().Replace(source, m => $"struct {m.Groups["name"].Value}_type {{{m.Groups["body"].Value}}};\nshared {m.Groups["name"].Value}_type {m.Groups["name"].Value}{m.Groups["array"].Value};");
	}

	/// <summary>
	/// Replaces each run of memory barrier statements, and the barrier that waits for the group after them, with one barrier over
	/// the memory of all of them that waits for the group when the last one does.
	/// </summary>
	public static List<string> MergeBarriers(IReadOnlyList<string> lines)
	{
		List<string> result = [];
		int i = 0;
		while (i < lines.Count)
		{
			if (GetBarrier(lines[i]) is not { } first)
			{
				result.Add(lines[i]);
				i++;
				continue;
			}
			string indent = lines[i][..^lines[i].TrimStart('\t', ' ').Length];
			(bool group, bool device, bool sync) = first;
			int end = i + 1;
			while (!sync && end < lines.Count && GetBarrier(lines[end]) is { } next && lines[end].StartsWith(indent, StringComparison.Ordinal)
				&& lines[end].Length - lines[end].TrimStart('\t', ' ').Length == indent.Length)
			{
				group |= next.Group;
				device |= next.Device;
				sync |= next.Sync;
				end++;
			}
			result.Add(end - i == 1 ? lines[i] : $"{indent}{GetBarrierName(group, device, sync)}();");
			i = end;
		}
		return result;
	}

	/// <summary>
	/// The memory and synchronization of a barrier statement, or null when the line is none.
	/// </summary>
	/// <remarks>
	/// GroupMemoryBarrierWithGroupSync is what <c>barrier()</c> becomes, which only waits for the group; the memory barrier of
	/// the same sync is a call of its own before it.
	/// </remarks>
	private static (bool Group, bool Device, bool Sync)? GetBarrier(string line)
	{
		return line.Trim() switch
		{
			"GroupMemoryBarrier();" => (true, false, false),
			"DeviceMemoryBarrier();" => (false, true, false),
			"AllMemoryBarrier();" => (true, true, false),
			"GroupMemoryBarrierWithGroupSync();" => (false, false, true),
			"DeviceMemoryBarrierWithGroupSync();" => (false, true, true),
			"AllMemoryBarrierWithGroupSync();" => (true, true, true),
			_ => null,
		};
	}

	private static string GetBarrierName(bool group, bool device, bool sync)
	{
		string memory = device ? group ? "AllMemoryBarrier" : "DeviceMemoryBarrier" : "GroupMemoryBarrier";
		return sync ? $"{memory}WithGroupSync" : memory;
	}

	[GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\b", RegexOptions.CultureInvariant)]
	private static partial Regex Identifier();

	[GeneratedRegex(@"\bshared\s+struct\s*\{(?<body>[^{}]*)\}\s*(?<name>\w+)\s*(?<array>\[[^\]]*\])?\s*;", RegexOptions.CultureInvariant)]
	private static partial Regex SharedStruct();
}
