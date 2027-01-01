using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// The export of a small game in a folder on the disk, which is deleted at the end.
/// </summary>
internal sealed class ExportedGame : IDisposable
{
	public const string DoorFile = "Assets/Scripts/Assembly-CSharp/Game/Door.cs";
	public const string GateFile = "Assets/Scripts/Assembly-CSharp/Game/Gate.cs";
	public const string AttributeFile = "Assets/Scripts/Assembly-CSharp/Properties/AssemblyInfo.cs";

	private const string Source = """
		using System;
		using UnityEngine;

		namespace Game
		{
			public class Door : MonoBehaviour
			{
				private int speed = 3;

				public int Speed { get { return speed * 2; } }

				public void Open() { speed++; }

				public void Close() { speed--; }

				public int Count(int more) { return more + 7; }

				public Func<int, int> Add(int more) { return x => x + more; }
			}

			public class Gate
			{
				public int Width() { return 40; }

				public int Height() { return 50; }

				public int Depth(int start) { return Twice(start); static int Twice(int x) { return x > 9 ? x : Twice(x + x); } }
			}
		}
		""";

	/// <summary>
	/// Compiling and exporting takes some seconds, and no test changes the game.
	/// </summary>
	private static readonly Lazy<Task<SmallGame>> Game = new(() => SmallGame.Export(Source));

	private ExportedGame(SmallGame game, string folder)
	{
		Loaded = game;
		Folder = folder;
	}

	public SmallGame Loaded { get; }

	/// <summary>
	/// The folder that was given to the export.
	/// </summary>
	public string Folder { get; }

	public string ProjectPath => Path.Combine(Folder, "ExportedProject");

	/// <summary>
	/// The version of the editor. The game is made with 2022.3.62f3.
	/// </summary>
	public string EditorVersion { get; set; } = "2022.3.62f3";

	public string RepairFolder => Path.Combine(Folder, "AuxiliaryFiles", "ProjectRepair");

	/// <summary>
	/// Everything in the project, to see if it changed.
	/// </summary>
	public Dictionary<string, string> Content => Directory
		.EnumerateFiles(ProjectPath, "*", SearchOption.AllDirectories)
		.ToDictionary(file => Path.GetRelativePath(ProjectPath, file).Replace('\\', '/'), file => Convert.ToHexString(File.ReadAllBytes(file)), StringComparer.Ordinal);

	public static async Task<ExportedGame> Create()
	{
		return await Create(await Game.Value);
	}

	/// <summary>
	/// Puts the export of another game into a folder.
	/// </summary>
	public static async Task<ExportedGame> Create(SmallGame game)
	{
		ExportedGame result = new(game, Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"ProjectRepair_{Guid.NewGuid():N}"));
		foreach (string file in game.Files.Directory.EnumerateFiles(SmallGame.ProjectPath, "*", SearchOption.AllDirectories))
		{
			// The class library of the tests brings another small assembly along, which is not needed.
			if (file.StartsWith($"{SmallGame.ProjectPath}/Assets/Scripts/System.", StringComparison.Ordinal))
			{
				continue;
			}
			string path = Path.Combine(result.ProjectPath, file[(SmallGame.ProjectPath.Length + 1)..]);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			await File.WriteAllBytesAsync(path, game.Files.File.ReadAllBytes(file));
		}
		return result;
	}

	public string Read(string file) => File.ReadAllText(Path.Combine(ProjectPath, file));

	public void Write(string file, string text) => File.WriteAllText(Path.Combine(ProjectPath, file), text);

	/// <summary>
	/// Repairs the project with parts that do what the test says.
	/// </summary>
	public ProjectRepairResult Repair(FakeCompiler compiler, IReadOnlyList<IScriptRepair> repairs, FakeCheck? check = null, IUnityProof? unity = null, ExportControl? control = null)
	{
		return Repair((files, game) =>
		{
			compiler.Open(files, game);
			return compiler;
		}, repairs, check ?? new FakeCheck(), unity, control);
	}

	/// <summary>
	/// Repairs the project with another compiler.
	/// </summary>
	public ProjectRepairResult Repair(Func<ProjectFiles, string, IScriptCompiler> createCompiler, IReadOnlyList<IScriptRepair> repairs, ILogicCheck check, IUnityProof? unity = null, ExportControl? control = null)
	{
		UnityEditorInstallation editor = new(EditorVersion, Path.Combine(Folder, "Editor"), "Unity", Path.Combine(Folder, "Editor", "Data"));
		ProjectRepairParts parts = new(
			(version, path) => new UnityEditorChoice(editor, false, null, [editor]),
			(_, files, game) => createCompiler.Invoke(files, game),
			repairs,
			(_, _, _, _) => check,
			(_, _, _) => unity ?? new FakeUnity());
		ProjectRepairer repairer = new(Loaded.Data, Loaded.Settings) { Parts = parts };
		return repairer.Repair(new ProjectRepairOptions(Folder, null, unity is FakeUnity), control);
	}

	public void Dispose()
	{
		if (Directory.Exists(Folder))
		{
			Directory.Delete(Folder, true);
		}
	}
}
