using AssetRipper.Export.Tests.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.Scripts;

namespace AssetRipper.Export.Tests.ProjectRepair.Sources;

/// <summary>
/// Tests <see cref="ScriptSources"/> and <see cref="ScriptFileTypes"/> on the export of a small game.
/// </summary>
[NotInParallel(nameof(ExportedGame))]
internal class ScriptSourcesTests
{
	[Test]
	public async Task OnlyWhatTheExportWroteIsOpened()
	{
		using ExportedGame game = await ExportedGame.Create();
		game.Write(ExportedGame.GateFile, game.Read(ExportedGame.GateFile).Replace("40", "41"));
		game.Write("Assets/Scripts/Assembly-CSharp/Game/Mine.cs", "class Mine { }");
		game.Write("Assets/Mine.cs", "class Mine { }");
		ScriptSources sources = CreateSources(game);

		using (Assert.Multiple())
		{
			await Assert.That(Open(ExportedGame.DoorFile)).IsEqualTo(ScriptFileState.Exported);
			await Assert.That(Open(ExportedGame.GateFile)).IsEqualTo(ScriptFileState.Changed);
			await Assert.That(Open(ExportedGame.AttributeFile)).IsEqualTo(ScriptFileState.AssemblyAttributes);
			await Assert.That(Open("Assets/Scripts/Assembly-CSharp/Game/Mine.cs")).IsEqualTo(ScriptFileState.Unknown);
			await Assert.That(Open("Assets/Mine.cs")).IsEqualTo(ScriptFileState.Unknown);
			await Assert.That(sources.Open("Assembly-CSharp", ExportedGame.DoorFile)).IsSameReferenceAs(sources.Open("Assembly-CSharp", ExportedGame.DoorFile));
			await Assert.That(sources.Open("Assembly-CSharp", ExportedGame.DoorFile).Methods.Count).IsEqualTo(8).Because("the class for the lambda expression belongs to the file: Speed, Open, Close, Count, Add, the constructor and two of the class");
			await Assert.That(sources.Open("Assembly-CSharp", ExportedGame.GateFile).Script).IsNull();
		}

		ScriptFileState Open(string path) => sources.Open("Assembly-CSharp", path).State;
	}

	[Test]
	public async Task AProjectFitsWhenOneFileDoes()
	{
		using ExportedGame game = await ExportedGame.Create();
		ScriptProject project = new("", [new ScriptAssembly("Assembly-CSharp", null, [ExportedGame.AttributeFile, ExportedGame.DoorFile, ExportedGame.GateFile], [], [], false)], [], new HashSet<string>(), false, []);

		game.Write(ExportedGame.GateFile, "// changed");
		bool one = CreateSources(game).FitToProject(project, null);
		game.Write(ExportedGame.DoorFile, "// changed");
		bool none = CreateSources(game).FitToProject(project, null);

		await Assert.That((one, none)).IsEqualTo((true, false));
	}

	[Test]
	public async Task ATextThatTheProjectHasIsNoNewVersion()
	{
		using ExportedGame game = await ExportedGame.Create();
		ProjectFiles files = CreateFiles(game);
		ScriptSources sources = new((_, _, _) => null, files);

		sources.Store(ExportedGame.DoorFile, "new");
		sources.Store(ExportedGame.GateFile, "new");
		sources.Store(ExportedGame.GateFile, game.Read(ExportedGame.GateFile));
		sources.Store("Assets/csc.rsp", "");

		await Assert.That(files.Changed).IsEquivalentTo([ExportedGame.DoorFile]);
	}

	[Test]
	[Arguments("Lib", "Assets/Scripts/Lib/Game/Door.cs", "Game/Door.cs")]
	[Arguments("Assembly-CSharp-firstpass", "Assets/Plugins/Assembly-CSharp-firstpass/Door.cs", "Door.cs")]
	[Arguments("Lib", "Assets/Scripts/Library/Door.cs", null)]
	[Arguments("Lib", "Assets/Lib/Door.cs", null)]
	public async Task ThePathInAnAssemblyIsBelowItsFolder(string assembly, string path, string? expected)
	{
		await Assert.That(ScriptFileTypes.GetPathInAssembly(assembly, path)).IsEqualTo(expected);
	}

	private static ProjectFiles CreateFiles(ExportedGame game) => new(game.ProjectPath, Path.Combine(game.RepairFolder, "Work"));

	private static ScriptSources CreateSources(ExportedGame game)
	{
		ScriptDecompiler decompiler = ExportHandler.CreateScriptExporter(game.Loaded.Data, game.Loaded.Settings).Decompiler;
		return new ScriptSources((assembly, file, path) => decompiler.OpenFile(game.Loaded.Data.AssemblyManager.GetAssemblies().First(a => a.Name == assembly), file, path), CreateFiles(game));
	}
}
