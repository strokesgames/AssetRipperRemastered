using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ProjectRepair;

/// <summary>
/// Exports a game at content level 3 with all scripts as source and opens every script file again.
/// </summary>
/// <remarks>
/// A file with another text would never be repaired, because the repair takes it for a file that somebody changed.
/// </remarks>
internal class ScriptFileValidation
{
	private const string InputVariable = "ASSETRIPPER_REPAIR_INPUT";
	private const string OutputVariable = "ASSETRIPPER_REPAIR_OUTPUT";
	private const string Requirements = $"Needs a game in {InputVariable} and a folder that is empty or missing in {OutputVariable}.";

	[Test]
	[Explicit]
	public async Task EveryScriptFileOpensAgainWithTheSameText()
	{
		string? input = Environment.GetEnvironmentVariable(InputVariable);
		string? output = Environment.GetEnvironmentVariable(OutputVariable);
		Skip.Unless(!string.IsNullOrEmpty(input), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(output), Requirements);

		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level3;
		settings.ImportSettings.StreamingAssetsMode = StreamingAssetsMode.Ignore;
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Decompiled;
		ExportHandler handler = new(settings);
		GameData game = handler.LoadAndProcess([input!], LocalFileSystem.Instance);
		handler.Export(game, output!, LocalFileSystem.Instance);

		long start = Stopwatch.GetTimestamp();
		ScriptExporter exporter = ExportHandler.CreateScriptExporter(game, settings);
		string project = settings.ProjectRootPath;
		ConcurrentBag<string> problems = [];
		int files = 0;
		foreach (AssemblyDefinition assembly in game.AssemblyManager.GetAssemblies().Where(assembly => exporter.GetExportType(assembly.Name!) is AssemblyExportType.Decompile))
		{
			foreach (string folder in (string[])[Path.Combine(project, "Assets", "Scripts", assembly.Name!), Path.Combine(project, "Assets", "Plugins", assembly.Name!)])
			{
				string info = Path.Combine(folder, "Properties", "AssemblyInfo.cs");
				string[] scripts = Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Where(file => file != info)] : [];
				ParallelOptions options = new();
				options.MaxDegreeOfParallelism = 4;
				Parallel.ForEach(scripts, options, script =>
				{
					string relativePath = Path.GetRelativePath(project, script).Replace('\\', '/');
					string? text = exporter.Decompiler.OpenFile(assembly, Path.GetRelativePath(folder, script), relativePath)?.Text;
					if (text != File.ReadAllText(script))
					{
						problems.Add($"{relativePath}: {(text is null ? "not opened" : "another text")}");
					}
				});
				files += scripts.Length;
			}
		}
		TestContext.Current?.Output.WriteLine($"{files} files in {Stopwatch.GetElapsedTime(start).TotalSeconds:F0} s, {problems.Count} problems, {Environment.WorkingSet / (1 << 20)} MB");

		using (Assert.Multiple())
		{
			await Assert.That(files).IsGreaterThan(0);
			await Assert.That(string.Join('\n', problems.Order(StringComparer.Ordinal))).IsEmpty();
		}
	}
}
