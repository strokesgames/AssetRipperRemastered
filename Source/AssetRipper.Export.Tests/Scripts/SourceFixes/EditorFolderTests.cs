using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ProjectRepair;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that no script of the game lands in a folder <c>Editor</c>, whose scripts Unity compiles for the editor (CS0234).
/// </summary>
internal class EditorFolderTests
{
	private const string Scripts = "Assembly-CSharp";
	private const string Library = "Game.Tools";
	private const string Source = """
		namespace Game.Avatars.Editor { public class Item : UnityEngine.MonoBehaviour { public int Weight; } }
		namespace Game { public class Shelf { public Game.Avatars.Editor.Item First; } }
		""";

	[Test]
	public async Task NamespaceCalledEditorStaysInTheAssemblyOfTheGame()
	{
		FaultyGame game = await FaultyGame.Create(loaded => AddScript(loaded, "Game.Avatars.Editor", "Item"), (Scripts, Source));

		ExportedGame export = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(export.Errors).IsEmpty();
			// One file, so the script of the component was found beside its metadata, and no empty one was written into another folder.
			await Assert.That(export.Scripts.Keys.Where(path => path.EndsWith("/Item.cs", StringComparison.Ordinal))).IsEquivalentTo([$"/output/ExportedProject/Assets/Scripts/{Scripts}/Game/Avatars/Editor_/Item.cs"]);
			await Assert.That(export.Metadata).Contains($"/output/ExportedProject/Assets/Scripts/{Scripts}/Game/Avatars/Editor_/Item.cs.meta");
		}
	}

	[Test]
	public async Task ScriptBelowAFolderEditorIsMissingInTheAssemblyOfTheGame()
	{
		// The folders of a library are not changed, so its scripts show what Unity does when it has no assembly definition.
		FaultyGame game = await FaultyGame.Create(_ => { }, (Library, Source));

		ExportedGame export = await game.Export(withoutDefinition: Library);

		await Assert.That(export.ErrorCodes).Contains("CS0234");
	}

	[Test]
	public async Task LibraryWithADefinitionKeepsItsFolders()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, (Library, Source), (Scripts, "public class Player { public Game.Shelf Bag; }"));

		ExportedGame export = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(export.Errors).IsEmpty();
			await Assert.That(export.Scripts.Keys).Contains($"/output/ExportedProject/Assets/Scripts/{Library}/Game/Avatars/Editor/Item.cs");
		}
	}

	[Test]
	public async Task ScriptInARenamedFolderOpensAgain()
	{
		const string Script = "Game/Avatars/Editor_/Item.cs";
		SmallGame game = await SmallGame.Export($"{Source}\nnamespace Game {{ public class Door : UnityEngine.MonoBehaviour {{ }} }}");
		ScriptExporter exporter = ExportHandler.CreateScriptExporter(game.Data, game.Settings);
		AssemblyDefinition assembly = game.Data.AssemblyManager.GetAssemblies().Single(a => a.Name == Scripts);

		OpenedScript? script = exporter.Decompiler.OpenFile(assembly, Script, $"Assets/Scripts/{Scripts}/{Script}");

		await Assert.That(script?.Text).IsEqualTo(game.ReadText($"Assets/Scripts/{Scripts}/{Script}"));
	}

	[Test]
	public async Task FoldersAboveTheScriptsKeepTheirNames()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, (Scripts, "namespace Editor { public class Item { } }"));
		LoadedGame loaded = game.Load();
		ScriptExporter exporter = ExportHandler.CreateScriptExporter(loaded.Data, loaded.Settings);
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(EditorFolderTests)}_{Guid.NewGuid():N}", "Editor");
		try
		{
			Directory.CreateDirectory(folder);

			exporter.Decompiler.DecompileWholeProject(loaded.Modules[Scripts].Assembly!, folder, LocalFileSystem.Instance);

			using (Assert.Multiple())
			{
				await Assert.That(exporter.Decompiler.Errors).IsEmpty();
				await Assert.That(File.Exists(Path.Combine(folder, "Editor_", "Item.cs"))).IsTrue();
				await Assert.That(Directory.Exists(Path.Combine(folder, "Editor"))).IsFalse();
			}
		}
		finally
		{
			Directory.Delete(Path.GetDirectoryName(folder)!, true);
		}
	}

	[Test]
	[Arguments(Scripts, "Game/Editor/Item.cs", "Game/Editor_/Item.cs")]
	[Arguments(Scripts, "editor/EDITOR/Item.cs", "editor_/EDITOR_/Item.cs")]
	[Arguments("Assembly-CSharp-firstpass", "Editor", "Editor_")]
	[Arguments("Assembly - CSharp", "Editor", "Editor_")]
	[Arguments(Scripts, "Editor_/Item.cs", "Editor__/Item.cs")]
	[Arguments(Scripts, "Game/Editor.cs", "Game/Editor.cs")]
	[Arguments(Scripts, "Game/EditorTools/LevelEditor/Item.cs", "Game/EditorTools/LevelEditor/Item.cs")]
	[Arguments("Assembly-CSharp-Editor", "Game/Editor/Item.cs", "Game/Editor/Item.cs")]
	[Arguments(Library, "Game/Editor/Item.cs", "Game/Editor/Item.cs")]
	public async Task OnlyFoldersWithTheNameChange(string assembly, string path, string expected)
	{
		await Assert.That(EditorFolderNames.Replace(assembly, path)).IsEqualTo(expected);
	}

	private static void AddScript(LoadedGame game, string @namespace, string name)
	{
		IMonoScript script = game.Collection.CreateMonoScript();
		script.Namespace = @namespace;
		script.ClassName_R = name;
		script.AssemblyName = Scripts;
	}
}
