using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Processing;
using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Wires shader decompilation into a project export and keeps its report until the post-exporters run.
/// </summary>
/// <remarks>
/// Shaders are decompiled when <see cref="ExportSettings.ShaderExportMode"/> is <see cref="ShaderExportMode.Decompile"/>, which
/// the free edition otherwise exports as dummy shaders. Compute shaders are then decompiled to <c>.compute</c> files too, see
/// <see cref="DecompiledComputeShaderExporter"/>. With any other format, nothing is changed and no report is written, so the
/// export is the same as upstream's.
/// </remarks>
public static class ShaderRecoveryExport
{
	private static readonly ConditionalWeakTable<GameData, ShaderRecoveryReport> Reports = new();

	/// <summary>
	/// Whether shaders are decompiled with these settings.
	/// </summary>
	public static bool IsEnabled(FullConfiguration settings)
	{
		return settings.ExportSettings.ShaderExportMode == ShaderExportMode.Decompile;
	}

	/// <summary>
	/// Adds the decompiling shader exporter to <paramref name="projectExporter"/> when the settings ask for it, and
	/// replaces the report kept for <paramref name="gameData"/> by a new one, or removes it.
	/// </summary>
	/// <returns>The exporter, or null when shaders are not decompiled.</returns>
	public static DecompiledShaderExporter? Attach(ProjectExporter projectExporter, GameData gameData, FullConfiguration settings)
	{
		// A loaded game can be exported more than once; a report must never outlive its export.
		Reports.Remove(gameData);
		ExportSettings export = settings.ExportSettings;
		if (!IsEnabled(settings))
		{
			if (export.EnableShaderGraphReconstruction)
			{
				Logger.Warning(LogCategory.Export, $"Shader Graph Reconstruction (Beta) needs the Decompilation (Beta) shader export format, but it is {export.ShaderExportMode}, so it is not used.");
			}
			return null;
		}

		IShaderGraphReconstructor? reconstructor = export.EnableShaderGraphReconstruction ? ShaderGraphReconstructorRegistry.Reconstructor : null;
		ShaderRecoveryReport report = new(gameData.ProjectVersion, export.ShaderExportMode, export.EnableShaderGraphReconstruction, reconstructor?.Name);
		DecompiledShaderExporter exporter = new(report, export.EnableShaderGraphReconstruction, reconstructor);
		projectExporter.OverrideExporter<IShader>(exporter);
		projectExporter.OverrideExporter<IComputeShader>(new DecompiledComputeShaderExporter(report));
		Reports.AddOrUpdate(gameData, report);
		Logger.Info(LogCategory.Export, export.EnableShaderGraphReconstruction
			? $"Shaders are decompiled (beta); Shader Graph reconstructor: {reconstructor?.Name ?? "none in this build"}"
			: "Shaders are decompiled (beta)");
		return exporter;
	}

	/// <summary>
	/// The report of the last export of <paramref name="gameData"/>, if that export decompiled shaders.
	/// </summary>
	public static bool TryGetReport(GameData gameData, [NotNullWhen(true)] out ShaderRecoveryReport? report)
	{
		return Reports.TryGetValue(gameData, out report);
	}
}
