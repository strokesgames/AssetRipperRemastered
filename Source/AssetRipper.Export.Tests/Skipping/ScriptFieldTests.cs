using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.Unity7;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using PrimitiveType = AssetRipper.SerializationLogic.PrimitiveType;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// Data of a MonoBehaviour that cannot be read is reported, whether it is that of Unity or that of the script.
/// </summary>
internal class ScriptFieldTests
{
	/// <summary>
	/// The data ends in the middle of the fields that every MonoBehaviour has. It used to be exported without its name and script.
	/// </summary>
	[Test]
	public async Task MonoBehaviourThatIsCutOffIsNotExported()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateFile(AddMonoBehaviours, null, objects =>
		{
			ObjectInfo info = objects[0];
			info.ObjectData = info.ObjectData[..^8];
			objects[0] = info;
		}));
		GameData gameData = Load(fileSystem);
		VirtualFileSystem output = new();

		new ExportHandler(new FullConfiguration()).Export(gameData, "output", output);

		string[] files = output.Directory.GetFiles("/output", "*.asset", SearchOption.AllDirectories);
		using (Assert.Multiple())
		{
			await Assert.That(gameData.GameBundle.FetchAssets().OfType<UnreadableObject>()).Count().IsEqualTo(1);
			await Assert.That(string.Join(' ', files.Where(path => path.Contains("MonoBehaviour", StringComparison.Ordinal)).Select(path => Path.GetFileName(path)))).IsEqualTo("Second.asset");
			await Assert.That(string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => item.ToString())))
				.IsEqualTo("MonoBehaviour (path ID 1) in 'level0' could not be read: The data does not have the form that this type of asset has. It is not exported, and references to it are missing.");
		}
	}

	/// <summary>
	/// The file says that there is a number after the name, but there is none.
	/// </summary>
	[Test]
	public async Task FieldsThatTheFileDescribesWronglyAreReportedAfterLoading()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateFile(AddMonoBehaviours, null, null, new Dictionary<ClassIDType, TypeTreeNode[]>
		{
			[ClassIDType.MonoBehaviour] = [new("MonoBehaviour", "Base", 0, false), new("int", "m_Name", 1, false), new("int", "data", 1, false)],
		}));

		GameData gameData = Load(fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(gameData.GameBundle.FetchAssets().OfType<IMonoBehaviour>().Count(asset => asset.Collection.Name == "level0" && asset.Structure is null)).IsEqualTo(2);
			await Assert.That(string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => item.ToString())))
				.IsEqualTo("A missing script has fields that could not be read: The data of MonoBehaviour 'First' (path ID 1) in 'level0' does not have the form of the script."
				+ " This asset, and others with the same problem, are exported without the values of the script's fields.");
		}
	}

	/// <summary>
	/// The fields are read while the game is exported. Three assets with two scripts have no data for them.
	/// </summary>
	[Test]
	public async Task FieldsThatDoNotFitTheDataAreReportedOncePerScriptAndInEveryExport()
	{
		GameData gameData = CreateGame(["First", "First", "Second"], []);

		string firstExport = Export(gameData);
		string secondExport = Export(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(firstExport).IsEqualTo("The script fields of 3 assets could not be read: The data does not have the form of the 2 scripts. These assets are exported without the values of the fields.");
			await Assert.That(secondExport).IsEqualTo(firstExport).Because("the assets have no fields in the second export either");
			await Assert.That(string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => item.Name))).IsEqualTo("Script 'Game.First'|Script 'Game.Second'");
		}
	}

	[Test]
	public async Task FieldsThatFitTheDataAreNotReported()
	{
		GameData gameData = CreateGame(["First", "Second"], [1, 0, 0, 0]);

		string export = Export(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(export).IsEqualTo("");
			await Assert.That(SkipReport.ForLoading(gameData.GameBundle).Count).IsEqualTo(0);
			await Assert.That(gameData.GameBundle.FetchAssets().OfType<IMonoBehaviour>().All(asset => asset.Structure is SerializableStructure)).IsTrue();
		}
	}

	private static GameData Load(VirtualFileSystem fileSystem)
	{
		return new ExportHandler(new FullConfiguration()).LoadAndProcess([CoreClrTestPlayer.Root], fileSystem);
	}

	/// <returns>What the report of the export says.</returns>
	private static string Export(GameData gameData)
	{
		new ExportHandler(new FullConfiguration()).Export(gameData, "output", new VirtualFileSystem());
		return string.Join('|', SkipReport.ForExport(gameData.GameBundle).GetItems().Select(item => item.ToString()));
	}

	private static void AddMonoBehaviours(ProcessedAssetCollection collection)
	{
		collection.CreateMonoBehaviour().Name = "First";
		collection.CreateMonoBehaviour().Name = "Second";
	}

	/// <summary>
	/// Creates a game whose scripts have one number each.
	/// </summary>
	/// <param name="scripts">The name of the script of each asset.</param>
	/// <param name="data">The data that every asset has for the fields of its script.</param>
	private static GameData CreateGame(string[] scripts, byte[] data)
	{
		AssemblyDefinition assembly = new("Assembly-CSharp", new Version(0, 0, 0, 0));
		ModuleDefinition module = new("Assembly-CSharp.dll", KnownCorLibs.MsCorLib_v4_0_0_0);
		assembly.Modules.Add(module);
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		Dictionary<string, IMonoScript> scriptAssets = [];
		foreach (string name in scripts.Distinct())
		{
			module.TopLevelTypes.Add(new TypeDefinition("Game", name, TypeAttributes.Public | TypeAttributes.Class));
			IMonoScript script = collection.CreateMonoScript();
			script.Name = name;
			script.ClassName_R = name;
			script.Namespace = "Game";
			script.AssemblyName = "Assembly-CSharp";
			scriptAssets.Add(name, script);
		}
		BaseManager manager = new NumberScriptManager();
		manager.Add(assembly);
		foreach (string name in scripts)
		{
			IMonoBehaviour asset = collection.CreateMonoBehaviour();
			asset.Name = $"{name} asset";
			asset.ScriptP = scriptAssets[name];
			asset.Structure = new UnloadedStructure(asset, manager, new ReadOnlyArraySegment<byte>(data), false);
		}
		return new GameData((GameBundle)collection.Bundle, collection.Version, manager, null);
	}

	/// <summary>
	/// The assemblies of a Mono game in which every script has one number.
	/// </summary>
	private sealed class NumberScriptManager() : BaseManager(_ => { }), IAssemblyManager, ITypeResolver
	{
		public override ScriptingBackend ScriptingBackend => ScriptingBackend.Mono;

		bool ITypeResolver.TryGetSerializableType(ScriptIdentifier scriptID, UnityVersion version, [NotNullWhen(true)] out SerializableType? scriptType, [NotNullWhen(false)] out string? failureReason)
		{
			scriptType = new NumberScript(scriptID.Name);
			failureReason = null;
			return true;
		}
	}

	private sealed class NumberScript : SerializableType
	{
		public NumberScript(string name) : base("Game", PrimitiveType.Complex, name)
		{
			Fields = [new(new Number(), 0, "number", false)];
			MaxDepth = 1;
		}
	}

	private sealed class Number : SerializableType
	{
		public Number() : base(null, PrimitiveType.Int, "int")
		{
			MaxDepth = 0;
		}
	}
}
