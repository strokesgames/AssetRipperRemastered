using AssetRipper.Assets;
using AssetRipper.Import.Logging;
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
			Logger.Error(LogCategory.Export, $"Shader '{entry.Name}' could not be decompiled, so a dummy shader is exported: {ex}");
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

	private void ReconstructShaderGraph(IShader shader, ShaderDecompilationResult? result, string path, FileSystem fileSystem, ShaderRecoveryEntry entry)
	{
		ShaderGraphOrigin? origin = ShaderGraphOrigin.Detect(shader);
		ShaderGraphRecoveryEntry graph = new();
		graph.Evidence = origin?.Evidence ?? string.Empty;
		graph.TargetId = origin?.TargetId ?? string.Empty;

		if (shaderGraphReconstructor is null)
		{
			if (origin is not null)
			{
				graph.Outcome = ShaderGraphOutcome.Unavailable;
				graph.Reasons.Add("This build has no Shader Graph reconstructor.");
				entry.ShaderGraph = graph;
			}
			return;
		}
		entry.ShaderGraph = graph;
		if (result is null)
		{
			graph.Outcome = ShaderGraphOutcome.Failed;
			graph.Reasons.Add("The shader was not decompiled.");
			return;
		}

		ShaderGraphReconstructionResult reconstruction;
		try
		{
			reconstruction = shaderGraphReconstructor.Reconstruct(shader, result, origin);
		}
		catch (Exception ex)
		{
			graph.Outcome = ShaderGraphOutcome.Failed;
			graph.Reasons.Add($"The reconstructor failed: {ex.GetType().Name}: {ex.Message}");
			Logger.Error(LogCategory.Export, $"The Shader Graph of '{entry.Name}' could not be reconstructed: {ex}");
			return;
		}
		graph.Reasons.AddRange(reconstruction.Reasons);

		switch (reconstruction.Status)
		{
			case DecompilationStatus.Ok or DecompilationStatus.Partial when reconstruction.GraphText.Length > 0:
				{
					// Shader Graph names its shader after the file, so a distinct file name keeps the graph's shader from
					// taking the name of the decompiled shader that materials reference.
					string graphPath = $"{Path.ChangeExtension(path, null)}{ShaderGraphFileSuffix}";
					WriteText(graphPath, reconstruction.GraphText, fileSystem);
					graph.FilePath = graphPath;
					graph.Outcome = reconstruction.Status == DecompilationStatus.Ok ? ShaderGraphOutcome.Reconstructed : ShaderGraphOutcome.Partial;
				}
				break;
			case DecompilationStatus.Skipped:
				graph.Outcome = ShaderGraphOutcome.Skipped;
				if (origin is null)
				{
					// Most shaders are not Shader Graphs; listing them all would only bury the real results.
					entry.ShaderGraph = null;
				}
				break;
			default:
				graph.Outcome = ShaderGraphOutcome.Failed;
				if (reconstruction.Reasons.Count == 0)
				{
					graph.Reasons.Add(reconstruction.Status == DecompilationStatus.Failed ? "The reconstructor produced no graph." : "The reconstructor returned an empty graph.");
				}
				break;
		}
	}
}
