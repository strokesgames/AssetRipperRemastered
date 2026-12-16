using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// Writes srp_batcher.txt and srp_batcher.json: how the decompiled shaders declare <c>UnityPerMaterial</c> and
/// <c>UnityPerDraw</c>, and whether the original and the recompiled programs follow the SRP Batcher's constant buffer rules.
/// </summary>
/// <remarks>
/// The rules are checked per sub-shader with <see cref="SrpBatcherCheck.Evaluate"/>: for the original programs from the
/// buffers Unity recorded (Direct3D 11 programs only), for the recompiled programs from their reflection data. A sub-shader
/// whose programs do not all have that data (a stage that did not compile, a stage without an original DXBC program, a stage
/// compiled with DXC, whose DXIL has no DXBC reflection data) has no verdict.
/// </remarks>
internal static class SrpBatcherReport
{
	private const int MaxListed = 40;

	/// <summary>
	/// The verdict of one sub-shader.
	/// </summary>
	/// <param name="Shader">The shader name.</param>
	/// <param name="SubShader">The sub-shader index.</param>
	/// <param name="PerMaterial">How the passes declare UnityPerMaterial.</param>
	/// <param name="PerDraw">How the passes declare UnityPerDraw.</param>
	/// <param name="UsesPerMaterial">Whether a program reads UnityPerMaterial or a material property from another buffer.</param>
	/// <param name="Original">The rule the original programs break, empty when they follow every rule, or null when unknown.</param>
	/// <param name="Recompiled">The rule the recompiled programs break, empty when they follow every rule, or null when unknown.</param>
	private sealed record class SubShaderResult(string Shader, int SubShader, DeclarationComparison PerMaterial, DeclarationComparison PerDraw, bool UsesPerMaterial, string? Original, string? Recompiled);

	/// <summary>
	/// Writes both files and returns the summary text.
	/// </summary>
	public static string Write(string output, IReadOnlyList<ShaderTestResult> results)
	{
		List<SubShaderResult> subShaders = [];
		foreach (ShaderTestResult test in results)
		{
			foreach (IGrouping<int, PassReport> group in test.Result.Passes.Where(p => p.HlslProgram.Length > 0).GroupBy(p => p.SubShaderIndex))
			{
				subShaders.Add(Evaluate(test, group.Key, [.. group]));
			}
		}

		StringBuilder text = new();
		AppendDeclarationTotals(text, subShaders, "UnityPerMaterial", s => s.PerMaterial);
		AppendDeclarationTotals(text, subShaders, "UnityPerDraw", s => s.PerDraw);
		List<SubShaderResult> relevant = subShaders.Where(s => s.UsesPerMaterial).ToList();
		int originalKnown = relevant.Count(s => s.Original is not null);
		int originalOk = relevant.Count(s => s.Original is { Length: 0 });
		int recompiledKnown = relevant.Count(s => s.Recompiled is not null);
		int recompiledOk = relevant.Count(s => s.Recompiled is { Length: 0 });
		List<SubShaderResult> regressions = relevant.Where(s => s.Original is { Length: 0 } && s.Recompiled is { Length: > 0 }).ToList();
		text.AppendLine(CultureInfo.InvariantCulture, $"SRP Batcher buffer rules, {relevant.Count} sub-shaders that read material properties: original {originalOk} of {originalKnown} known, recompiled {recompiledOk} of {recompiledKnown} known, broken only after recompiling {regressions.Count}");
		foreach (SubShaderResult result in regressions)
		{
			text.AppendLine(CultureInfo.InvariantCulture, $"  broken: {result.Shader} (sub-shader {result.SubShader}): {result.Recompiled}");
		}
		foreach (SubShaderResult result in relevant.Where(s => s.Original is { Length: > 0 }).Take(MaxListed))
		{
			text.AppendLine(CultureInfo.InvariantCulture, $"  original breaks a rule: {result.Shader} (sub-shader {result.SubShader}): {result.Original}");
		}
		foreach (SubShaderResult result in subShaders.Where(s => s.PerMaterial.Declared && !s.PerMaterial.Identical).Take(MaxListed))
		{
			text.AppendLine(CultureInfo.InvariantCulture, $"  UnityPerMaterial differs: {result.Shader} (sub-shader {result.SubShader}): {result.PerMaterial.DistinctDeclarations} declarations in {result.PerMaterial.DeclaringPasses} of {result.PerMaterial.Passes} passes");
		}
		string summary = text.ToString();
		File.WriteAllText(Path.Combine(output, "srp_batcher.txt"), summary, new UTF8Encoding(false));
		WriteJson(Path.Combine(output, "srp_batcher.json"), subShaders);
		return summary;
	}

	private static void AppendDeclarationTotals(StringBuilder text, List<SubShaderResult> subShaders, string name, Func<SubShaderResult, DeclarationComparison> select)
	{
		List<SubShaderResult> declared = subShaders.Where(s => select(s).Declared).ToList();
		int shaders = declared.Select(s => s.Shader).Distinct(StringComparer.Ordinal).Count();
		int identicalShaders = declared.GroupBy(s => s.Shader, StringComparer.Ordinal).Count(g => g.All(s => select(s).Identical));
		text.AppendLine(CultureInfo.InvariantCulture, $"{name}: declared in {declared.Count} sub-shaders of {shaders} shaders; the same in every pass and variant that declares it: {declared.Count(s => select(s).Identical)} sub-shaders, {identicalShaders} shaders; declared the same in every pass: {declared.Count(s => select(s).IdenticalInEveryPass)} sub-shaders");
	}

	private static SubShaderResult Evaluate(ShaderTestResult test, int subShader, List<PassReport> passes)
	{
		DeclarationComparison perMaterial = SrpBatcherCheck.CompareDeclarations(passes.Select(p => p.HlslProgram), SrpBatcherCheck.PerMaterialBuffer);
		DeclarationComparison perDraw = SrpBatcherCheck.CompareDeclarations(passes.Select(p => p.HlslProgram), SrpBatcherCheck.PerDrawBuffer);

		List<IReadOnlyList<ReflectedConstantBuffer>> original = [];
		List<IReadOnlyList<ReflectedConstantBuffer>> recompiled = [];
		bool originalKnown = true;
		bool recompiledKnown = true;
		foreach (VariantReport variant in passes.SelectMany(p => p.Variants).Where(v => v.Emitted))
		{
			foreach (StageReport stage in variant.Stages)
			{
				if (SrpBatcherCheck.FromOriginal(stage) is { } buffers)
				{
					original.Add(buffers);
				}
				else
				{
					originalKnown = false;
				}
			}
			if (test.Compiles.TryGetValue(variant, out List<CompileResult>? compiles))
			{
				foreach (CompileResult compile in compiles)
				{
					if (compile.Success && !string.Equals(compile.Compiler, DxcStageCompiler.CompilerName, StringComparison.Ordinal))
					{
						recompiled.Add(compile.Buffers);
					}
					else
					{
						recompiledKnown = false;
					}
				}
			}
			else
			{
				recompiledKnown = false;
			}
		}
		bool usesPerMaterial = original.Concat(recompiled).Any(p => p.Any(b => b.Members.Any(m => m.Used && (string.Equals(b.Name, SrpBatcherCheck.PerMaterialBuffer, StringComparison.Ordinal) || test.MaterialProperties.Contains(m.Name)))));
		string? originalVerdict = originalKnown && original.Count > 0 ? SrpBatcherCheck.Evaluate(original, test.MaterialProperties) ?? string.Empty : null;
		string? recompiledVerdict = recompiledKnown && recompiled.Count > 0 ? SrpBatcherCheck.Evaluate(recompiled, test.MaterialProperties) ?? string.Empty : null;
		return new SubShaderResult(test.Result.ShaderName, subShader, perMaterial, perDraw, usesPerMaterial, originalVerdict, recompiledVerdict);
	}

	private static void WriteJson(string path, List<SubShaderResult> subShaders)
	{
		using FileStream stream = File.Create(path);
		JsonWriterOptions options = new();
		options.Indented = true;
		using Utf8JsonWriter writer = new(stream, options);
		writer.WriteStartArray();
		foreach (SubShaderResult result in subShaders)
		{
			writer.WriteStartObject();
			writer.WriteString("shader", result.Shader);
			writer.WriteNumber("subShader", result.SubShader);
			WriteDeclarations(writer, "unityPerMaterial", result.PerMaterial);
			WriteDeclarations(writer, "unityPerDraw", result.PerDraw);
			writer.WriteBoolean("readsMaterialProperties", result.UsesPerMaterial);
			WriteVerdict(writer, "original", result.Original);
			WriteVerdict(writer, "recompiled", result.Recompiled);
			writer.WriteEndObject();
		}
		writer.WriteEndArray();
	}

	private static void WriteDeclarations(Utf8JsonWriter writer, string name, DeclarationComparison comparison)
	{
		writer.WriteStartObject(name);
		writer.WriteNumber("passes", comparison.Passes);
		writer.WriteNumber("declaringPasses", comparison.DeclaringPasses);
		writer.WriteNumber("distinctDeclarations", comparison.DistinctDeclarations);
		writer.WriteEndObject();
	}

	private static void WriteVerdict(Utf8JsonWriter writer, string name, string? verdict)
	{
		if (verdict is null)
		{
			writer.WriteNull(name);
		}
		else
		{
			writer.WriteString(name, verdict.Length == 0 ? "compatible" : verdict);
		}
	}
}
