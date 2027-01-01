using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using System.Diagnostics;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Exports shaders as ShaderLab with HLSL decompiled from their compiled programs. A shader that cannot be decompiled
/// is exported as the dummy shader of <see cref="DummyShaderTextExporter"/>.
/// </summary>
/// <remarks>
/// A shader asset that holds its source text is written as that text, as <see cref="SimpleShaderExporter"/> does.
/// Every shader gets an entry in <see cref="Report"/>. Shaders that decompile only partially are still exported
/// decompiled; the report says what is missing.
/// </remarks>
public sealed class DecompiledShaderExporter : ShaderExporterBase
{
	/// <summary>
	/// The end of the file name of a reconstructed graph, after the shader's file name without its extension.
	/// </summary>
	public const string ShaderGraphFileSuffix = " (Reconstructed).shadergraph";

	private readonly Func<IShader, ShaderDecompilationResult> decompile;
	private readonly bool reconstructShaderGraphs;
	private readonly IShaderGraphReconstructor? shaderGraphReconstructor;

	/// <summary>
	/// Creates an exporter that uses <see cref="ShaderDecompilation"/>.
	/// </summary>
	/// <param name="report">The report that receives an entry per shader.</param>
	/// <param name="reconstructShaderGraphs">Whether Shader Graph reconstruction is on.</param>
	/// <param name="shaderGraphReconstructor">The Shader Graph reconstructor, or null when none is installed.</param>
	public DecompiledShaderExporter(ShaderRecoveryReport report, bool reconstructShaderGraphs, IShaderGraphReconstructor? shaderGraphReconstructor)
		: this(report, reconstructShaderGraphs, shaderGraphReconstructor, static shader => ShaderDecompilation.Decompile(shader))
	{
	}

	/// <summary>
	/// Creates an exporter with its own decompiler function.
	/// </summary>
	/// <param name="report">The report that receives an entry per shader.</param>
	/// <param name="reconstructShaderGraphs">Whether Shader Graph reconstruction is on.</param>
	/// <param name="shaderGraphReconstructor">The Shader Graph reconstructor, or null when none is installed.</param>
	/// <param name="decompile">Decompiles one shader. It may throw; the shader then falls back to the dummy shader.</param>
	public DecompiledShaderExporter(ShaderRecoveryReport report, bool reconstructShaderGraphs, IShaderGraphReconstructor? shaderGraphReconstructor, Func<IShader, ShaderDecompilationResult> decompile)
	{
		Report = report;
		this.reconstructShaderGraphs = reconstructShaderGraphs;
		this.shaderGraphReconstructor = shaderGraphReconstructor;
		this.decompile = decompile;
	}

	/// <summary>
	/// The report of the shaders exported so far.
	/// </summary>
	public ShaderRecoveryReport Report { get; }

	/// <inheritdoc/>
	public override bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem)
	{
		IShader shader = (IShader)asset;
		ShaderRecoveryEntry entry = new(GetName(shader), fileSystem.Path.GetFullPath(path));
		bool exported;
		if (HasSourceText(shader))
		{
			fileSystem.File.WriteAllBytes(path, shader.Script!.Data);
			entry.Status = DecompilationStatus.Skipped;
			entry.Output = ShaderExportOutput.Source;
			entry.AddReason("The shader asset holds its source, which is exported as it is.");
			exported = true;
		}
		else
		{
			ShaderDecompilationResult? result = TryDecompile(shader, container.ExportVersion, entry);
			if (result is not null && IsUsable(result, entry))
			{
				WriteText(path, result.Text, fileSystem);
				entry.Output = ShaderExportOutput.Decompiled;
				exported = true;
			}
			else
			{
				entry.Status = DecompilationStatus.Failed;
				entry.Output = ShaderExportOutput.DummyFallback;
				exported = DummyShaderTextExporter.ExportShader(shader, path, fileSystem);
			}
			if (reconstructShaderGraphs)
			{
				ReconstructShaderGraph(shader, result, path, fileSystem, entry);
			}
		}
		Report.Add(entry);
		return exported;
	}

	/// <summary>
	/// Whether the shader asset holds its source text. The same test as <see cref="SimpleShaderExporter"/>.
	/// </summary>
	public static bool HasSourceText(IShader shader)
	{
		if (!shader.Has_Script())
		{
			return false;
		}
		string text = shader.Script.String;
		return !string.IsNullOrEmpty(text)
			&& !text.Contains("Program", StringComparison.Ordinal)
			&& !text.Contains("SubProgram", StringComparison.Ordinal);
	}

	private static string GetName(IShader shader)
	{
		return shader.Has_ParsedForm() && shader.ParsedForm.Name.Data.Length > 0
			? shader.ParsedForm.Name.String
			: shader.Name.String;
	}

	private static SkipStep Decompiling { get; } = new("could not be decompiled", "A dummy shader is exported.");

	private ShaderDecompilationResult? TryDecompile(IShader shader, UnityVersion exportVersion, ShaderRecoveryEntry entry)
	{
		// HLSLPROGRAM blocks, which the decompiler writes, were added to ShaderLab in Unity 5.6.
		if (exportVersion.LessThan(5, 6))
		{
			entry.AddReason($"Decompiled shaders use HLSLPROGRAM blocks, which need Unity 5.6 or later; the project is for {exportVersion}.");
			return null;
		}
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			ShaderDecompilationResult result = decompile(shader);
			entry.Fill(result);
			return result;
		}
		catch (Exception ex)
		{
			// The decompiler contains its own failures; anything that escapes it must still not stop the export.
			entry.AddReason($"The decompiler failed: {ex.GetType().Name}: {ex.Message}");
			SkipReport.ForExport(shader).Add(shader, Decompiling, ex);
			return null;
		}
		finally
		{
			entry.DecompilationTime = stopwatch.Elapsed;
		}
	}

	private static bool IsUsable(ShaderDecompilationResult result, ShaderRecoveryEntry entry)
	{
		if (result.Status == DecompilationStatus.Failed)
		{
			if (entry.Reasons.Count == 0)
			{
				// The specific reasons are on the passes; name the most common one so the shader's row says why.
				ReasonCounter counter = new();
				foreach (ReasonCount reason in entry.Passes.SelectMany(p => p.Reasons))
				{
					counter.Add(reason.Reason, reason.Count);
				}
				List<ReasonCount> reasons = counter.ToList();
				entry.AddReason(reasons.Count > 0 ? $"No pass could be decompiled. Most common reason: {reasons[0].Reason}" : "No pass could be decompiled.");
			}
			return false;
		}
		if (string.IsNullOrWhiteSpace(result.Text))
		{
			entry.AddReason("The decompiler wrote no ShaderLab.");
			return false;
		}
		if (result.Passes.Count == 0)
		{
			// The decompiler calls a shader without passes complete; the report must not count it as decompiled programs.
			entry.Status = DecompilationStatus.Skipped;
			entry.AddReason("The shader has no passes, so there were no programs to decompile.");
		}
		return true;
	}

	private static void WriteText(string path, string text, FileSystem fileSystem)
	{
		using Stream stream = fileSystem.File.Create(path);
		using InvariantStreamWriter writer = new(stream);
		writer.Write(text);
	}

	/// <summary>
	/// Runs the Shader Graph step for one shader and records it in <paramref name="entry"/>.
	/// </summary>
	/// <remarks>
	/// The step is optional, so it contains its own failures: whatever throws in it (detection, reconstruction or the graph
	/// file write) is reported as a failed graph and logged, and the export goes on with the shader already written.
	/// </remarks>
	private void ReconstructShaderGraph(IShader shader, ShaderDecompilationResult? result, string path, FileSystem fileSystem, ShaderRecoveryEntry entry)
	{
		ShaderGraphRecoveryEntry graph = new();
		// Shader Graph names its shader after the file, so a distinct file name keeps the graph's shader from taking the name
		// of the decompiled shader that materials reference.
		string graphPath = $"{Path.ChangeExtension(path, null)}{ShaderGraphFileSuffix}";
		bool writing = false;
		try
		{
			if (Reconstruct(shader, result, graphPath, fileSystem, entry, graph, ref writing))
			{
				entry.ShaderGraph = graph;
			}
		}
		catch (Exception ex)
		{
			graph.Outcome = ShaderGraphOutcome.Failed;
			graph.FilePath = string.Empty;
			// The failure is the most important reason, so it goes before what the reconstructor said.
			graph.Reasons.Insert(0, $"The Shader Graph step failed: {ex.GetType().Name}: {ex.Message}");
			if (writing)
			{
				DeletePartialFile(graphPath, fileSystem);
			}
			entry.ShaderGraph = graph;
			Logger.Error(LogCategory.Export, $"The Shader Graph of '{entry.Name}' could not be reconstructed: {ex}");
		}
	}

	/// <summary>
	/// Detects, reconstructs and writes the graph of one shader.
	/// </summary>
	/// <param name="shader">The shader.</param>
	/// <param name="result">The decompilation, or null when the shader was not decompiled.</param>
	/// <param name="graphPath">Where the graph is written.</param>
	/// <param name="fileSystem">The file system.</param>
	/// <param name="entry">The shader's report entry.</param>
	/// <param name="graph">Receives the outcome.</param>
	/// <param name="writing">Set while the graph file is being written, so that a failed write can be cleaned up.</param>
	/// <returns>Whether the shader belongs in the report's Shader Graph list.</returns>
	private bool Reconstruct(IShader shader, ShaderDecompilationResult? result, string graphPath, FileSystem fileSystem, ShaderRecoveryEntry entry, ShaderGraphRecoveryEntry graph, ref bool writing)
	{
		ShaderGraphOrigin? origin = ShaderGraphOrigin.Detect(shader);
		graph.Evidence = origin?.Evidence ?? string.Empty;
		graph.TargetId = origin?.TargetId ?? string.Empty;

		if (shaderGraphReconstructor is null)
		{
			if (origin is null)
			{
				return false;
			}
			graph.Outcome = ShaderGraphOutcome.Unavailable;
			graph.Reasons.Add("This build has no Shader Graph reconstructor.");
			return true;
		}
		if (result is null && origin is null)
		{
			// Most shaders are not Shader Graphs; a shader that was not decompiled and has no evidence has nothing to report.
			return false;
		}

		ShaderGraphReconstructionResult reconstruction;
		try
		{
			// The reconstructor accepts a decompilation in any state, so a shader that was not decompiled gets a failed one.
			reconstruction = shaderGraphReconstructor.Reconstruct(shader, result ?? CreateFailedResult(entry), origin);
		}
		catch (Exception ex)
		{
			graph.Outcome = ShaderGraphOutcome.Failed;
			graph.Reasons.Add($"The reconstructor failed: {ex.GetType().Name}: {ex.Message}");
			Logger.Error(LogCategory.Export, $"The Shader Graph of '{entry.Name}' could not be reconstructed: {ex}");
			return true;
		}
		graph.Reasons.AddRange(reconstruction.Reasons);

		switch (reconstruction.Status)
		{
			case DecompilationStatus.Ok or DecompilationStatus.Partial when reconstruction.GraphText.Length > 0:
				writing = true;
				WriteText(graphPath, reconstruction.GraphText, fileSystem);
				writing = false;
				graph.FilePath = graphPath;
				graph.Outcome = reconstruction.Status == DecompilationStatus.Ok ? ShaderGraphOutcome.Reconstructed : ShaderGraphOutcome.Partial;
				return true;
			case DecompilationStatus.Skipped:
				graph.Outcome = ShaderGraphOutcome.Skipped;
				// Most shaders are not Shader Graphs; listing them all would only bury the real results.
				return origin is not null;
			default:
				graph.Outcome = ShaderGraphOutcome.Failed;
				if (reconstruction.Reasons.Count == 0)
				{
					graph.Reasons.Add(reconstruction.Status == DecompilationStatus.Failed ? "The reconstructor produced no graph." : "The reconstructor returned an empty graph.");
				}
				return true;
		}
	}

	/// <summary>
	/// The decompilation the reconstructor gets for a shader that was not decompiled.
	/// </summary>
	private static ShaderDecompilationResult CreateFailedResult(ShaderRecoveryEntry entry)
	{
		ShaderDecompilationResult failed = new(entry.Name);
		failed.Status = DecompilationStatus.Failed;
		failed.Reasons.AddRange(entry.Reasons);
		return failed;
	}

	/// <summary>
	/// Removes a file whose write failed, so that no truncated graph is left in the project.
	/// </summary>
	private static void DeletePartialFile(string path, FileSystem fileSystem)
	{
		try
		{
			if (fileSystem.File.Exists(path))
			{
				fileSystem.File.Delete(path);
			}
		}
		catch (Exception ex)
		{
			Logger.Error(LogCategory.Export, $"The partly written file '{path}' could not be removed: {ex.Message}");
		}
	}
}
