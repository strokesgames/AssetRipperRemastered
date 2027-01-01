using AssetRipper.Assets;
using AssetRipper.Import.Skipping;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Exports compute shaders as <c>.compute</c> source files decompiled from their compiled kernels.
/// </summary>
/// <remarks>
/// The compute shader is decompiled when its export collection is created. When nothing can be decompiled, no collection is
/// created, so the next exporter writes the compute shader as before (a YAML asset). Every compute shader gets an entry
/// in the report's compute shader list.
/// </remarks>
public sealed class DecompiledComputeShaderExporter : BinaryAssetExporter
{
	private readonly Func<IComputeShader, ShaderDecompilationResult> decompile;
	private readonly ConditionalWeakTable<IComputeShader, Decompiled> decompiled = new();

	/// <summary>
	/// The decompilation of a compute shader whose collection was created, kept until the shader is exported.
	/// </summary>
	private sealed record class Decompiled(ShaderDecompilationResult Result, TimeSpan Time);

	/// <summary>
	/// Creates an exporter that uses <see cref="ComputeShaderDecompilation"/>.
	/// </summary>
	/// <param name="report">The report that receives an entry per compute shader.</param>
	public DecompiledComputeShaderExporter(ShaderRecoveryReport report)
		: this(report, static shader => ComputeShaderDecompilation.Decompile(shader))
	{
	}

	/// <summary>
	/// Creates an exporter with its own decompiler function.
	/// </summary>
	/// <param name="report">The report that receives an entry per compute shader.</param>
	/// <param name="decompile">Decompiles one compute shader. It may throw; the compute shader is then exported as before.</param>
	public DecompiledComputeShaderExporter(ShaderRecoveryReport report, Func<IComputeShader, ShaderDecompilationResult> decompile)
	{
		Report = report;
		this.decompile = decompile;
	}

	/// <summary>
	/// The report of the compute shaders seen so far.
	/// </summary>
	public ShaderRecoveryReport Report { get; }

	/// <inheritdoc/>
	public override bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
	{
		exportCollection = null;
		if (asset is not IComputeShader shader)
		{
			return false;
		}
		// The path is only known when the asset is exported; a compute shader exported as before has none in the report.
		ShaderRecoveryEntry entry = new(shader.Name.String, string.Empty);
		ShaderDecompilationResult? result = TryDecompile(shader, entry);
		if (result is null || !IsUsable(result, entry))
		{
			entry.Status = DecompilationStatus.Failed;
			entry.Output = ShaderExportOutput.AssetFallback;
			// No .compute file is written, so none of the decompiled kernel variants count as written.
			for (int i = 0; i < entry.Passes.Count; i++)
			{
				entry.Passes[i] = entry.Passes[i] with { VariantsEmitted = 0, VariantsPartial = 0, VariantsFailed = 0 };
			}
			Report.AddComputeShader(entry);
			return false;
		}
		decompiled.AddOrUpdate(shader, new Decompiled(result, entry.DecompilationTime));
		exportCollection = new ComputeShaderExportCollection(this, shader);
		return true;
	}

	/// <inheritdoc/>
	public override bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem)
	{
		IComputeShader shader = (IComputeShader)asset;
		if (!decompiled.TryGetValue(shader, out Decompiled? source))
		{
			return false;
		}
		using (Stream stream = fileSystem.File.Create(path))
		{
			using InvariantStreamWriter writer = new(stream);
			writer.Write(source.Result.Text);
		}
		ShaderRecoveryEntry entry = new(shader.Name.String, fileSystem.Path.GetFullPath(path));
		entry.Fill(source.Result);
		entry.DecompilationTime = source.Time;
		entry.Output = ShaderExportOutput.Decompiled;
		Report.AddComputeShader(entry);
		decompiled.Remove(shader);
		return true;
	}

	private static SkipStep Decompiling { get; } = new("could not be decompiled", "It is exported without its source code.");

	private ShaderDecompilationResult? TryDecompile(IComputeShader shader, ShaderRecoveryEntry entry)
	{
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
				ReasonCounter counter = new();
				foreach (ReasonCount reason in entry.Passes.SelectMany(p => p.Reasons))
				{
					counter.Add(reason.Reason, reason.Count);
				}
				List<ReasonCount> reasons = counter.ToList();
				entry.AddReason(reasons.Count > 0 ? $"No kernel could be decompiled. Most common reason: {reasons[0].Reason}" : "No kernel could be decompiled.");
			}
			return false;
		}
		if (string.IsNullOrWhiteSpace(result.Text))
		{
			entry.AddReason("The decompiler wrote no source.");
			return false;
		}
		return true;
	}
}
