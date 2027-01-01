using AsmResolver.DotNet;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.ProjectRepair;

/// <summary>
/// A loaded game whose only code is some C# that a test compiles, together with its export.
/// </summary>
internal sealed class SmallGame
{
	public const string ProjectPath = "/output/ExportedProject";

	private SmallGame(GameData data, FullConfiguration settings, VirtualFileSystem files)
	{
		Data = data;
		Settings = settings;
		Files = files;
	}

	public GameData Data { get; }
	public FullConfiguration Settings { get; }
	public VirtualFileSystem Files { get; }

	/// <summary>
	/// The scripts of the export, relative to the project.
	/// </summary>
	public IEnumerable<string> Scripts => Files.Directory
		.EnumerateFiles(ProjectPath, "*.cs", SearchOption.AllDirectories)
		.Select(file => file[(ProjectPath.Length + 1)..])
		.Order(StringComparer.Ordinal);

	public string ReadText(string relativePath) => Files.File.ReadAllText($"{ProjectPath}/{relativePath}");

	/// <summary>
	/// Compiles the code to <c>Assembly-CSharp</c>, loads the result and exports it as source.
	/// </summary>
	/// <param name="source">The code. It needs a behaviour <c>Game.Door</c>.</param>
	/// <param name="change">Changes the settings before the game is processed, or null.</param>
	/// <param name="edit">Changes the compiled assembly, for code that a linker or an obfuscator made and that C# does not allow, or null.</param>
	public static async Task<SmallGame> Export(string source, Action<FullConfiguration>? change = null, Action<ModuleDefinition>? edit = null)
	{
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string engine = typeof(UnityEngine.Object).Assembly.Location;
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"SmallGame_{Guid.NewGuid():N}");
		MonoManager manager = new(_ => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		try
		{
			List<string> errors = await SourceCompiler.Compile(source, [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), engine], folder, "Assembly-CSharp");
			await Assert.That(errors).IsEmpty();
			manager.Load(engine, LocalFileSystem.Instance);
			// The manager keeps the stream, so it stays open.
			MemoryStream library = new(await File.ReadAllBytesAsync(Path.Combine(folder, "Assembly-CSharp.dll")));
			if (edit is not null)
			{
				ModuleDefinition module = ModuleDefinition.FromBytes(library.ToArray());
				edit.Invoke(module);
				library = new MemoryStream();
				module.Write(library);
				library.Position = 0;
			}
			manager.Read(library, "Assembly-CSharp.dll");
		}
		finally
		{
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, true);
			}
		}

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(new UnityVersion(2022, 3, 62, UnityVersionType.Final, 3));
		IMonoScript script = collection.CreateMonoScript();
		script.Namespace = "Game";
		script.ClassName_R = "Door";
		script.AssemblyName = "Assembly-CSharp";
		IMonoBehaviour behaviour = collection.CreateMonoBehaviour();
		behaviour.ScriptP = script;
		behaviour.Name = "Door";

		FullConfiguration settings = new();
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Decompiled;
		change?.Invoke(settings);
		GameData data = new((GameBundle)collection.Bundle, collection.Version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(data);
		VirtualFileSystem files = new();
		handler.Export(data, "/output", files);
		return new SmallGame(data, settings, files);
	}
}
