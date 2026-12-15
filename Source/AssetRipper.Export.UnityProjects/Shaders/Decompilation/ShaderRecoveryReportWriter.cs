using AssetRipper.ShaderDecompiler.Results;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Writes a <see cref="ShaderRecoveryReport"/> as JSON and as a short Markdown summary.
/// </summary>
public static class ShaderRecoveryReportWriter
{
	private const int MaxMarkdownRows = 1000;
	private const int MaxCommonReasons = 25;

	/// <summary>
	/// Writes the JSON report: settings, totals, platforms, the most common reasons and every shader with its passes.
	/// </summary>
	/// <param name="stream">The destination.</param>
	/// <param name="report">The report.</param>
	/// <param name="projectRoot">The exported project folder; shader paths are written relative to it.</param>
	public static void WriteJson(Stream stream, ShaderRecoveryReport report, string projectRoot)
	{
		IReadOnlyList<ShaderRecoveryEntry> entries = report.GetEntries();
		Totals totals = Totals.Compute(entries);
		JsonWriterOptions options = new();
		options.Indented = true;
		using Utf8JsonWriter json = new(stream, options);
		json.WriteStartObject();
		json.WriteString("unityVersion", report.UnityVersion.ToString());
		json.WriteString("shaderExportMode", report.ShaderExportMode.ToString());
		json.WriteBoolean("beta", true);
		json.WriteBoolean("shaderGraphReconstruction", report.ShaderGraphReconstruction);
		if (report.ShaderGraphReconstructor is { } reconstructor)
		{
			json.WriteString("shaderGraphReconstructor", reconstructor);
		}
		else
		{
			json.WriteNull("shaderGraphReconstructor");
		}

		json.WriteStartObject("totals");
		json.WriteNumber("shaders", entries.Count);
		json.WriteNumber("decompiled", totals.Decompiled);
		json.WriteNumber("nothingToDecompile", totals.NothingToDecompile);
		json.WriteNumber("dummyFallback", totals.DummyFallback);
		json.WriteNumber("source", totals.Source);
		json.WriteNumber("ok", totals.Ok);
		json.WriteNumber("partial", totals.Partial);
		json.WriteNumber("failed", totals.Failed);
		json.WriteNumber("skipped", totals.Skipped);
		json.WriteNumber("passes", totals.Passes);
		json.WriteNumber("variantsFound", totals.VariantsFound);
		json.WriteNumber("variantsEmitted", totals.VariantsEmitted);
		json.WriteNumber("variantsPartial", totals.VariantsPartial);
		json.WriteNumber("variantsFailed", totals.VariantsFailed);
		json.WriteNumber("shaderGraphCandidates", totals.ShaderGraphCandidates);
		json.WriteNumber("shaderGraphsWritten", totals.ShaderGraphsWritten);
		json.WriteNumber("decompilationMs", (long)totals.DecompilationTime.TotalMilliseconds);
		json.WriteEndObject();
		IReadOnlyList<ShaderRecoveryEntry> computeShaders = report.GetComputeShaderEntries();
		ComputeShaderTotals.Compute(computeShaders).WriteJson(json);

		json.WriteStartArray("platforms");
		foreach (PlatformTotals platform in PlatformTotals.Compute(entries))
		{
			json.WriteStartObject();
			json.WriteString("platform", platform.Platform);
			json.WriteNumber("shaders", platform.Shaders);
			json.WriteNumber("decompiled", platform.Decompiled);
			json.WriteNumber("nothingToDecompile", platform.NothingToDecompile);
			json.WriteNumber("dummyFallback", platform.DummyFallback);
			json.WriteEndObject();
		}
		json.WriteEndArray();

		json.WriteStartArray("commonReasons");
		foreach (ReasonCount reason in GetCommonReasons(entries).Take(MaxCommonReasons))
		{
			json.WriteStartObject();
			json.WriteString("reason", reason.Reason);
			json.WriteNumber("shaders", reason.Count);
			json.WriteEndObject();
		}
		json.WriteEndArray();

		json.WriteStartArray("shaders");
		foreach (ShaderRecoveryEntry entry in entries)
		{
			WriteEntry(json, entry, projectRoot);
		}
		json.WriteEndArray();
		json.WriteStartArray("computeShaders");
		foreach (ShaderRecoveryEntry entry in computeShaders)
		{
			WriteEntry(json, entry, projectRoot);
		}
		json.WriteEndArray();
		json.WriteEndObject();
	}

	private static void WriteEntry(Utf8JsonWriter json, ShaderRecoveryEntry entry, string projectRoot)
	{
		json.WriteStartObject();
		json.WriteString("name", entry.Name);
		json.WriteString("path", GetProjectPath(entry.FilePath, projectRoot));
		json.WriteString("platform", entry.Platform);
		json.WriteStartArray("availablePlatforms");
		foreach (string platform in entry.AvailablePlatforms)
		{
			json.WriteStringValue(platform);
		}
		json.WriteEndArray();
		json.WriteString("status", entry.Status.ToString());
		json.WriteString("output", entry.Output.ToString());
		json.WriteNumber("passes", entry.Passes.Count);
		json.WriteNumber("variantsFound", entry.VariantsFound);
		json.WriteNumber("variantsEmitted", entry.VariantsEmitted);
		json.WriteNumber("variantsPartial", entry.Passes.Sum(p => p.VariantsPartial));
		json.WriteNumber("variantsFailed", entry.Passes.Sum(p => p.VariantsFailed));
		json.WriteNumber("decompilationMs", (long)entry.DecompilationTime.TotalMilliseconds);
		json.WriteStartArray("reasons");
		foreach (string reason in entry.Reasons)
		{
			json.WriteStringValue(reason);
		}
		json.WriteEndArray();

		json.WriteStartArray("passDetails");
		foreach (ShaderRecoveryPass pass in entry.Passes)
		{
			json.WriteStartObject();
			json.WriteNumber("subShader", pass.SubShader);
			json.WriteNumber("index", pass.Index);
			json.WriteString("kind", pass.Kind);
			json.WriteString("name", pass.Name);
			json.WriteString("status", pass.Status.ToString());
			json.WriteNumber("variantsFound", pass.VariantsFound);
			json.WriteNumber("variantsEmitted", pass.VariantsEmitted);
			json.WriteNumber("variantsPartial", pass.VariantsPartial);
			json.WriteNumber("variantsFailed", pass.VariantsFailed);
			json.WriteStartArray("unsupportedStages");
			foreach (string stage in pass.UnsupportedStages)
			{
				json.WriteStringValue(stage);
			}
			json.WriteEndArray();
			json.WriteStartArray("reasons");
			foreach (ReasonCount reason in pass.Reasons)
			{
				json.WriteStartObject();
				json.WriteString("reason", reason.Reason);
				json.WriteNumber("count", reason.Count);
				json.WriteEndObject();
			}
			json.WriteEndArray();
			json.WriteEndObject();
		}
		json.WriteEndArray();

		if (entry.ShaderGraph is { } graph)
		{
			json.WriteStartObject("shaderGraph");
			json.WriteString("outcome", graph.Outcome.ToString());
			json.WriteString("evidence", graph.Evidence);
			json.WriteString("targetId", graph.TargetId);
			json.WriteString("path", graph.FilePath.Length > 0 ? GetProjectPath(graph.FilePath, projectRoot) : string.Empty);
			json.WriteStartArray("reasons");
			foreach (string reason in graph.Reasons)
			{
				json.WriteStringValue(reason);
			}
			json.WriteEndArray();
			json.WriteEndObject();
		}
		json.WriteEndObject();
	}

	/// <summary>
	/// Creates the Markdown report: settings, totals, platforms, the most common reasons and a table of the shaders.
	/// </summary>
	/// <param name="report">The report.</param>
	/// <param name="projectRoot">The exported project folder; shader paths are written relative to it.</param>
	public static string CreateMarkdown(ShaderRecoveryReport report, string projectRoot)
	{
		IReadOnlyList<ShaderRecoveryEntry> entries = report.GetEntries();
		Totals totals = Totals.Compute(entries);
		StringBuilder md = new();
		md.Append("# Shader recovery report (beta)\n\n");
		md.Append("Shader Decompilation is a beta feature. Decompiled shaders are rebuilt from the compiled programs: they compile, but can still render differently from the original. Shaders that could not be decompiled were exported as dummy shaders, as without this option.\n\n");
		md.Append(CultureInfo.InvariantCulture, $"- Unity version: {report.UnityVersion}\n");
		md.Append(CultureInfo.InvariantCulture, $"- Shader export format: {report.ShaderExportMode}\n");
		md.Append(CultureInfo.InvariantCulture, $"- Shader Graph Reconstruction: {(report.ShaderGraphReconstruction ? $"on (reconstructor: {report.ShaderGraphReconstructor ?? "none in this build"})" : "off")}\n\n");

		md.Append("| Measure | Count |\n|---|---|\n");
		md.Append(CultureInfo.InvariantCulture, $"| Shaders | {entries.Count} |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Decompiled | {totals.Decompiled} (complete {totals.Ok}, partial {totals.Partial}) |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Nothing to decompile (no passes, written without sub-shaders) | {totals.NothingToDecompile} |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Dummy shader fallbacks | {totals.DummyFallback} |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Exported from source text | {totals.Source} |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Passes | {totals.Passes} |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Variants written / found | {totals.VariantsEmitted} / {totals.VariantsFound} |\n");
		md.Append(CultureInfo.InvariantCulture, $"| Variants partial / failed | {totals.VariantsPartial} / {totals.VariantsFailed} |\n");
		if (report.ShaderGraphReconstruction)
		{
			md.Append(CultureInfo.InvariantCulture, $"| Shader Graph candidates / graphs written | {totals.ShaderGraphCandidates} / {totals.ShaderGraphsWritten} |\n");
		}
		md.Append(CultureInfo.InvariantCulture, $"| Decompilation time | {totals.DecompilationTime.TotalSeconds:0.0} s |\n\n");

		md.Append("## Platforms\n\n| Platform | Shaders | Decompiled | Nothing to decompile | Dummy fallback |\n|---|---|---|---|---|\n");
		foreach (PlatformTotals platform in PlatformTotals.Compute(entries))
		{
			md.Append(CultureInfo.InvariantCulture, $"| {Cell(platform.Platform)} | {platform.Shaders} | {platform.Decompiled} | {platform.NothingToDecompile} | {platform.DummyFallback} |\n");
		}
		md.Append('\n');

		List<ReasonCount> reasons = GetCommonReasons(entries);
		if (reasons.Count > 0)
		{
			md.Append("## Most common reasons\n\n| Reason | Shaders |\n|---|---|\n");
			foreach (ReasonCount reason in reasons.Take(MaxCommonReasons))
			{
				md.Append(CultureInfo.InvariantCulture, $"| {Cell(reason.Reason)} | {reason.Count} |\n");
			}
			md.Append('\n');
		}

		md.Append("## Shaders\n\n| Shader | Path | Platform | Passes | Variants written / found | Status | Output | Reason |\n|---|---|---|---|---|---|---|---|\n");
		foreach (ShaderRecoveryEntry entry in entries.Take(MaxMarkdownRows))
		{
			string reason = GetFirstReason(entry);
			md.Append(CultureInfo.InvariantCulture, $"| {Cell(entry.Name)} | {Cell(GetProjectPath(entry.FilePath, projectRoot))} | {Cell(entry.Platform)} | {entry.Passes.Count} | {entry.VariantsEmitted} / {entry.VariantsFound} | {entry.Status} | {entry.Output} | {Cell(reason)} |\n");
		}
		if (entries.Count > MaxMarkdownRows)
		{
			md.Append(CultureInfo.InvariantCulture, $"| ... {entries.Count - MaxMarkdownRows} more in the JSON report | | | | | | | |\n");
		}
		md.Append('\n');

		AppendComputeShaders(md, report.GetComputeShaderEntries(), projectRoot);

		List<ShaderRecoveryEntry> graphs = entries.Where(e => e.ShaderGraph is not null).ToList();
		if (report.ShaderGraphReconstruction && graphs.Count > 0)
		{
			md.Append("## Shader Graphs\n\n| Shader | Evidence | Outcome | Graph | Reason |\n|---|---|---|---|---|\n");
			foreach (ShaderRecoveryEntry entry in graphs.Take(MaxMarkdownRows))
			{
				ShaderGraphRecoveryEntry graph = entry.ShaderGraph!;
				string path = graph.FilePath.Length > 0 ? GetProjectPath(graph.FilePath, projectRoot) : string.Empty;
				md.Append(CultureInfo.InvariantCulture, $"| {Cell(entry.Name)} | {Cell(graph.Evidence)} | {graph.Outcome} | {Cell(path)} | {Cell(graph.Reasons.FirstOrDefault() ?? string.Empty)} |\n");
			}
			md.Append('\n');
		}
		return md.ToString();
	}

	/// <summary>
	/// One line for the log: how many shaders were decompiled, how many had nothing to decompile and how many fell back.
	/// </summary>
	public static string CreateSummaryLine(ShaderRecoveryReport report)
	{
		IReadOnlyList<ShaderRecoveryEntry> entries = report.GetEntries();
		Totals totals = Totals.Compute(entries);
		string line = $"Shader recovery (beta): {entries.Count} shaders, {totals.Decompiled} decompiled ({totals.Partial} partial), {totals.NothingToDecompile} with nothing to decompile, {totals.DummyFallback} dummy fallbacks, {totals.Source} from source text";
		IReadOnlyList<ShaderRecoveryEntry> computeShaders = report.GetComputeShaderEntries();
		if (computeShaders.Count > 0)
		{
			ComputeShaderTotals compute = ComputeShaderTotals.Compute(computeShaders);
			line += $"; {computeShaders.Count} compute shaders, {compute.Decompiled} decompiled ({compute.Partial} partial), {compute.AssetFallback} exported as before";
		}
		return line;
	}

	/// <summary>
	/// Appends the compute shader section of the Markdown report, when the export had compute shaders.
	/// </summary>
	private static void AppendComputeShaders(StringBuilder md, IReadOnlyList<ShaderRecoveryEntry> computeShaders, string projectRoot)
	{
		if (computeShaders.Count == 0)
		{
			return;
		}
		ComputeShaderTotals totals = ComputeShaderTotals.Compute(computeShaders);
		md.Append("## Compute shaders\n\n");
		md.Append(CultureInfo.InvariantCulture, $"{computeShaders.Count} compute shaders: {totals.Decompiled} decompiled to .compute files (complete {totals.Ok}, partial {totals.Partial}), {totals.AssetFallback} exported as before because no kernel could be decompiled. Kernel variants written / found: {totals.VariantsEmitted} / {totals.VariantsFound}.\n\n");
		md.Append("| Compute shader | Path | Platform | Kernels | Variants written / found | Status | Output | Reason |\n|---|---|---|---|---|---|---|---|\n");
		foreach (ShaderRecoveryEntry entry in computeShaders.Take(MaxMarkdownRows))
		{
			string path = entry.FilePath.Length > 0 ? GetProjectPath(entry.FilePath, projectRoot) : string.Empty;
			md.Append(CultureInfo.InvariantCulture, $"| {Cell(entry.Name)} | {Cell(path)} | {Cell(entry.Platform)} | {entry.Passes.Count} | {entry.VariantsEmitted} / {entry.VariantsFound} | {entry.Status} | {entry.Output} | {Cell(GetFirstReason(entry))} |\n");
		}
		if (computeShaders.Count > MaxMarkdownRows)
		{
			md.Append(CultureInfo.InvariantCulture, $"| ... {computeShaders.Count - MaxMarkdownRows} more in the JSON report | | | | | | | |\n");
		}
		md.Append('\n');
	}

	/// <summary>
	/// The path of an exported file relative to the project folder, with forward slashes.
	/// </summary>
	public static string GetProjectPath(string filePath, string projectRoot)
	{
		string normalizedPath = filePath.Replace('\\', '/');
		string normalizedRoot = projectRoot.Replace('\\', '/').TrimEnd('/');
		if (normalizedRoot.Length > 0 && normalizedPath.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase))
		{
			return normalizedPath[(normalizedRoot.Length + 1)..];
		}
		return normalizedPath;
	}

	/// <summary>
	/// The reasons of the shaders that are not completely decompiled, counted once per shader, most frequent first.
	/// </summary>
	public static List<ReasonCount> GetCommonReasons(IEnumerable<ShaderRecoveryEntry> entries)
	{
		ReasonCounter counter = new();
		foreach (ShaderRecoveryEntry entry in entries)
		{
			if (entry.Status is DecompilationStatus.Ok || entry.Output == ShaderExportOutput.Source)
			{
				continue;
			}
			HashSet<string> seen = new(StringComparer.Ordinal);
			foreach (string reason in entry.Reasons.Concat(entry.Passes.SelectMany(p => p.Reasons.Select(r => r.Reason))))
			{
				if (seen.Add(reason))
				{
					counter.Add(reason);
				}
			}
		}
		return counter.ToList();
	}

	private static string GetFirstReason(ShaderRecoveryEntry entry)
	{
		if (entry.Status == DecompilationStatus.Ok)
		{
			return string.Empty;
		}
		return entry.Reasons.FirstOrDefault()
			?? entry.Passes.SelectMany(p => p.Reasons).Select(r => r.Reason).FirstOrDefault()
			?? string.Empty;
	}

	private static string Cell(string text)
	{
		string single = text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\n', ' ').Replace("|", "\\|", StringComparison.Ordinal);
		return single.Length > 200 ? string.Concat(single.AsSpan(0, 197), "...") : single;
	}

	/// <summary>
	/// Whether the decompiled ShaderLab of <paramref name="entry"/> holds decompiled programs.
	/// </summary>
	/// <remarks>
	/// A shader without passes is written as ShaderLab without sub-shaders, for which Unity substitutes its error shader; it is
	/// counted on its own so that the decompiled count means shaders with real programs.
	/// </remarks>
	private static bool HasDecompiledPrograms(ShaderRecoveryEntry entry)
	{
		return entry.Output == ShaderExportOutput.Decompiled && entry.Status != DecompilationStatus.Skipped;
	}

	/// <summary>
	/// Whether <paramref name="entry"/> was written as decompiled ShaderLab although it had no programs to decompile.
	/// </summary>
	private static bool HadNothingToDecompile(ShaderRecoveryEntry entry)
	{
		return entry.Output == ShaderExportOutput.Decompiled && entry.Status == DecompilationStatus.Skipped;
	}

	/// <summary>
	/// The report-wide counts shared by the JSON report, the Markdown summary and the log line.
	/// </summary>
	private sealed record class Totals(
		int Decompiled,
		int NothingToDecompile,
		int DummyFallback,
		int Source,
		int Ok,
		int Partial,
		int Failed,
		int Skipped,
		int Passes,
		int VariantsFound,
		int VariantsEmitted,
		int VariantsPartial,
		int VariantsFailed,
		int ShaderGraphCandidates,
		int ShaderGraphsWritten,
		TimeSpan DecompilationTime)
	{
		public static Totals Compute(IReadOnlyList<ShaderRecoveryEntry> entries)
		{
			return new Totals(
				entries.Count(HasDecompiledPrograms),
				entries.Count(HadNothingToDecompile),
				entries.Count(e => e.Output == ShaderExportOutput.DummyFallback),
				entries.Count(e => e.Output == ShaderExportOutput.Source),
				entries.Count(e => e.Status == DecompilationStatus.Ok),
				entries.Count(e => e.Status == DecompilationStatus.Partial),
				entries.Count(e => e.Status == DecompilationStatus.Failed),
				entries.Count(e => e.Status == DecompilationStatus.Skipped),
				entries.Sum(e => e.Passes.Count),
				entries.Sum(e => e.VariantsFound),
				entries.Sum(e => e.VariantsEmitted),
				entries.Sum(e => e.Passes.Sum(p => p.VariantsPartial)),
				entries.Sum(e => e.Passes.Sum(p => p.VariantsFailed)),
				entries.Count(e => e.ShaderGraph is { Evidence.Length: > 0 }),
				entries.Count(e => e.ShaderGraph is { FilePath.Length: > 0 }),
				new TimeSpan(entries.Sum(e => e.DecompilationTime.Ticks)));
		}
	}

	/// <summary>
	/// The counts of the compute shaders of a report.
	/// </summary>
	private sealed record class ComputeShaderTotals(int ComputeShaders, int Decompiled, int AssetFallback, int Ok, int Partial, int Failed, int Kernels, int VariantsFound, int VariantsEmitted, int VariantsPartial, int VariantsFailed, TimeSpan DecompilationTime)
	{
		public static ComputeShaderTotals Compute(IReadOnlyList<ShaderRecoveryEntry> entries)
		{
			return new ComputeShaderTotals(
				entries.Count,
				entries.Count(e => e.Output == ShaderExportOutput.Decompiled),
				entries.Count(e => e.Output == ShaderExportOutput.AssetFallback),
				entries.Count(e => e.Status == DecompilationStatus.Ok),
				entries.Count(e => e.Status == DecompilationStatus.Partial),
				entries.Count(e => e.Status == DecompilationStatus.Failed),
				entries.Sum(e => e.Passes.Count),
				entries.Sum(e => e.VariantsFound),
				entries.Sum(e => e.VariantsEmitted),
				entries.Sum(e => e.Passes.Sum(p => p.VariantsPartial)),
				entries.Sum(e => e.Passes.Sum(p => p.VariantsFailed)),
				new TimeSpan(entries.Sum(e => e.DecompilationTime.Ticks)));
		}

		public void WriteJson(Utf8JsonWriter json)
		{
			json.WriteStartObject("computeShaderTotals");
			json.WriteNumber("computeShaders", ComputeShaders);
			json.WriteNumber("decompiled", Decompiled);
			json.WriteNumber("assetFallback", AssetFallback);
			json.WriteNumber("ok", Ok);
			json.WriteNumber("partial", Partial);
			json.WriteNumber("failed", Failed);
			json.WriteNumber("kernels", Kernels);
			json.WriteNumber("variantsFound", VariantsFound);
			json.WriteNumber("variantsEmitted", VariantsEmitted);
			json.WriteNumber("variantsPartial", VariantsPartial);
			json.WriteNumber("variantsFailed", VariantsFailed);
			json.WriteNumber("decompilationMs", (long)DecompilationTime.TotalMilliseconds);
			json.WriteEndObject();
		}
	}

	/// <summary>
	/// The counts for one shader platform. Shaders exported from source text are left out.
	/// </summary>
	private sealed record class PlatformTotals(string Platform, int Shaders, int Decompiled, int NothingToDecompile, int DummyFallback)
	{
		public static IEnumerable<PlatformTotals> Compute(IReadOnlyList<ShaderRecoveryEntry> entries)
		{
			return entries
				.Where(e => e.Output != ShaderExportOutput.Source)
				.GroupBy(e => e.Platform.Length > 0 ? e.Platform : "None", StringComparer.Ordinal)
				.OrderByDescending(g => g.Count())
				.ThenBy(g => g.Key, StringComparer.Ordinal)
				.Select(g => new PlatformTotals(
					g.Key,
					g.Count(),
					g.Count(HasDecompiledPrograms),
					g.Count(HadNothingToDecompile),
					g.Count(e => e.Output == ShaderExportOutput.DummyFallback)));
		}
	}
}
