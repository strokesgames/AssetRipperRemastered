using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Processing;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Writes the shader recovery report to <c>AuxiliaryFiles/ShaderRecovery</c> when the export decompiled shaders.
/// </summary>
public sealed class ShaderRecoveryReportPostExporter : IPostExporter
{
	/// <summary>
	/// The folder of the report, below the auxiliary files folder.
	/// </summary>
	public const string FolderName = "ShaderRecovery";

	/// <summary>
	/// The file name of the JSON report.
	/// </summary>
	public const string JsonFileName = "ShaderRecoveryReport.json";

	/// <summary>
	/// The file name of the Markdown report.
	/// </summary>
	public const string MarkdownFileName = "ShaderRecoveryReport.md";

	/// <inheritdoc/>
	public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
	{
		if (!ShaderRecoveryExport.TryGetReport(gameData, out ShaderRecoveryReport? report))
		{
			return;
		}
		try
		{
			// The exporter records full paths, so the project folder must be full too for paths relative to it.
			string projectRoot = fileSystem.Path.GetFullPath(settings.ProjectRootPath);
			string directory = fileSystem.Path.Join(settings.AuxiliaryFilesPath, FolderName);
			fileSystem.Directory.Create(directory);
			using (Stream stream = fileSystem.File.Create(fileSystem.Path.Join(directory, JsonFileName)))
			{
				ShaderRecoveryReportWriter.WriteJson(stream, report, projectRoot);
			}
			fileSystem.File.WriteAllText(fileSystem.Path.Join(directory, MarkdownFileName), ShaderRecoveryReportWriter.CreateMarkdown(report, projectRoot));
			Logger.Info(LogCategory.Export, ShaderRecoveryReportWriter.CreateSummaryLine(report));
		}
		catch (Exception ex)
		{
			// The report is an optional extra; the exported project is complete without it.
			Logger.Error(LogCategory.Export, $"The shader recovery report could not be written: {ex}");
		}
	}
}
