using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Repairs the scripts of a real game and measures time and memory: once with a compiler that finds made-up errors, and once with everything
/// that the program has.
/// </summary>
internal class RealGameValidation
{
	private const string InputVariable = "ASSETRIPPER_REPAIR_INPUT";
	private const string OutputVariable = "ASSETRIPPER_REPAIR_OUTPUT";
	private const string EditorVariable = "ASSETRIPPER_REPAIR_EDITOR";
	private const string ModeVariable = "ASSETRIPPER_REPAIR_MODE";
	private const string Requirements = $"Needs a game in {InputVariable} and a folder that is empty or missing in {OutputVariable}.";
	private const string EditorRequirements = $"Needs the folder of a Unity editor in {EditorVariable}.";
	private const string Marker = "\t\treturn false;";
	private const string EmptyBody = "\t\tthrow null;";

	private readonly Stopwatch time = Stopwatch.StartNew();

	/// <summary>
	/// The first repair empties one method in every script that has a certain line. The second one finds no errors, so the project has to be
	/// byte for byte as the export wrote it.
	/// </summary>
	[Test]
	[Explicit]
	public async Task TheScriptsOfARealGameAreRepairedAndComeBack()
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
		settings.SetProjectSettings(game.ProjectVersion);
		WriteStep(output!, "loaded and processed");

		string project = Path.Combine(output!, RepairRun.ProjectFolder);
		string game1 = Path.Combine(output!, "Game");
		int scripts = ExportScripts(game, settings, project);
		Dictionary<string, string> exported = ReadProject(project);
		WriteStep(output!, $"{scripts} scripts exported");

		GameLibraries.Write(game.AssemblyManager, game1, null);
		using GameLibraries libraries = new(game1);
		StubTokens stubs = new(game.AssemblyManager, libraries, StubTokens.CreateRule(game.AssemblyManager, settings));
		string[] assemblies = [.. Directory.EnumerateDirectories(Path.Combine(project, "Assets", "Scripts")).Select(path => Path.GetFileName(path))];
		int stubCount = assemblies.Sum(assembly => stubs.Get(assembly).Count);
		int methods = assemblies.Sum(assembly => libraries.Find(assembly)!.Metadata.MethodDefinitions.Count);
		WriteStep(output!, $"{stubCount} of {methods} methods in {assemblies.Length} assemblies have no code");

		ScriptDecompiler decompiler = ExportHandler.CreateScriptExporter(game, settings).Decompiler;
		Dictionary<string, AssemblyDefinition> definitions = game.AssemblyManager.GetAssemblies().ToDictionary(a => a.Name!.ToString(), StringComparer.Ordinal);
		ScriptSources sources = new((assembly, file, path) => decompiler.OpenFile(definitions[assembly], file, path), new ProjectFiles(project, Path.Combine(output!, "Work")));
		sources.OpenAll(exported.Keys.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)).Select(path => (path.Split('/')[2], path)), null);
		ILookup<ScriptFileState, string> states = sources.Opened.ToLookup(file => file.State, file => file.Path);
		WriteStep(output!, $"opened again: {string.Join(", ", states.Select(state => $"{state.Count()} {state.Key}"))}");

		FakeCompiler compiler = new FakeCompiler().WithError(Marker, "CS1", "", text => !text.Contains(EmptyBody));
		ProjectRepairResult result = Repair(game, settings, output!, compiler, FakeRepair.EmptyBody());
		Dictionary<string, string> repaired = ReadProject(project);
		WriteStep(output!, $"repaired: {result.Message}");
		TestContext.Current?.Output.WriteLine(result.Logic.ToString());
		Repair(game, settings, output!, new FakeCompiler(), FakeRepair.EmptyBody());
		WriteStep(output!, "repaired again without errors");

		using (Assert.Multiple())
		{
			await Assert.That(string.Join('\n', states[ScriptFileState.Changed].Concat(states[ScriptFileState.Unknown]))).IsEmpty();
			await Assert.That(states[ScriptFileState.Exported].Count()).IsGreaterThan(0);
			await Assert.That(states[ScriptFileState.AssemblyAttributes].Count()).IsLessThanOrEqualTo(assemblies.Length);
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(result.ErrorsBefore).IsGreaterThan(0);
			await Assert.That(result.Logic.Emptied + result.Changes.Count(change => change.Logic is not null)).IsEqualTo(result.ErrorsBefore);
			await Assert.That(repaired.Count(file => exported[file.Key] != file.Value)).IsEqualTo(result.ErrorsBefore);
			await Assert.That(ReadProject(project).Where(file => exported[file.Key] != file.Value).Select(file => file.Key)).IsEmpty();
		}
	}

	/// <summary>
	/// Exports the whole game and repairs it with the compiler of an editor. The second repair has to come to the same result.
	/// </summary>
	/// <remarks>
	/// The export and its report stay in the folder. The mode is <see cref="ScriptExportMode.Hybrid"/> or, without the variable,
	/// <see cref="ScriptExportMode.Decompiled"/>.
	/// </remarks>
	[Test]
	[Explicit]
	public async Task TheExportOfARealGameIsRepairedWithAnEditor()
	{
		string? input = Environment.GetEnvironmentVariable(InputVariable);
		string? output = Environment.GetEnvironmentVariable(OutputVariable);
		string? editor = Environment.GetEnvironmentVariable(EditorVariable);
		Skip.Unless(!string.IsNullOrEmpty(input), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(output), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(editor), EditorRequirements);

		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level3;
		settings.ImportSettings.StreamingAssetsMode = StreamingAssetsMode.Ignore;
		settings.ExportSettings.ScriptExportMode = Enum.TryParse(Environment.GetEnvironmentVariable(ModeVariable), out ScriptExportMode mode) ? mode : ScriptExportMode.Decompiled;
		ExportHandler handler = new(settings);
		GameData game = handler.LoadAndProcess([input!], LocalFileSystem.Instance);
		WriteStep(output!, "loaded and processed");
		handler.Export(game, output!, LocalFileSystem.Instance);
		WriteStep(output!, "exported");

		ProjectRepairResult first = handler.RepairProject(game, new ProjectRepairOptions(output!, editor, false));
		Dictionary<string, string> repaired = ReadScripts(output!);
		WriteStep(output!, $"{first.Outcome} after {first.Rounds} rounds: {first.Message}");
		TestContext.Current?.Output.WriteLine($"{first.Logic}\n{string.Join('\n', first.Changes.GroupBy(change => (change.Repair, change.Code)).OrderByDescending(changes => changes.Count()).Select(changes => $"{changes.Count(),6} {changes.Key}"))}\n{string.Join('\n', first.Errors.Take(50))}\n{string.Join('\n', first.Notes)}");
		ProjectRepairResult second = handler.RepairProject(game, new ProjectRepairOptions(output!, editor, false));
		WriteStep(output!, $"repaired again: {second.Message}");

		using (Assert.Multiple())
		{
			await Assert.That(first.Outcome).IsNotEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(second.Outcome).IsEqualTo(first.Outcome);
			await Assert.That((second.ErrorsBefore, second.ErrorsAfter, second.Changes.Count)).IsEqualTo((first.ErrorsBefore, first.ErrorsAfter, first.Changes.Count));
			await Assert.That(ReadScripts(output!).Where(file => repaired.GetValueOrDefault(file.Key) != file.Value).Select(file => file.Key)).IsEmpty();
		}
	}

	private static Dictionary<string, string> ReadScripts(string output)
	{
		string project = Path.Combine(output, RepairRun.ProjectFolder);
		return Directory.EnumerateFiles(Path.Combine(project, "Assets"), "*.cs", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(project, file).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
	}

	private static ProjectRepairResult Repair(GameData game, FullConfiguration settings, string output, FakeCompiler compiler, FakeRepair repair)
	{
		UnityEditorInstallation editor = new("", Path.Combine(output, "Editor"), "", Path.Combine(output, "Editor"));
		ProjectRepairParts parts = new(
			(_, _) => new UnityEditorChoice(editor, false, null, [editor]),
			(_, files, folder) =>
			{
				compiler.Open(files, folder);
				return compiler;
			},
			[repair],
			(_, _, _, _) => new FakeCheck(),
			(_, _, _) => new FakeUnity());
		return new ProjectRepairer(game, settings) { Parts = parts }.Repair(new ProjectRepairOptions(output, null, false));
	}

	/// <summary>
	/// Writes the scripts like an export does, without the assets, which take much longer.
	/// </summary>
	private static int ExportScripts(GameData game, FullConfiguration settings, string project)
	{
		ScriptExporter exporter = ExportHandler.CreateScriptExporter(game, settings);
		foreach (AssemblyDefinition assembly in game.AssemblyManager.GetAssemblies().Where(assembly => exporter.GetExportType(assembly.Name!) is AssemblyExportType.Decompile))
		{
			string folder = Path.Combine(project, "Assets", "Scripts", assembly.Name!);
			Directory.CreateDirectory(folder);
			exporter.Decompiler.DecompileWholeProject(assembly, folder, LocalFileSystem.Instance);
		}
		return Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories).Count();
	}

	private static Dictionary<string, string> ReadProject(string project)
	{
		return Directory.EnumerateFiles(project, "*", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(project, file).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
	}

	/// <summary>
	/// Writes a step with its time and memory. A run can be ended before the results of the test are shown, so they also go into a file beside the output.
	/// </summary>
	private void WriteStep(string output, string text)
	{
		string line = $"{time.Elapsed.TotalSeconds:F0} s, {Environment.WorkingSet >> 20} MB: {text}";
		TestContext.Current?.Output.WriteLine(line);
		File.AppendAllText($"{output}.steps.txt", $"{line}\n");
		time.Restart();
	}
}
