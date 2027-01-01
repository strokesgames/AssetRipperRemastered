using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Tests what the repair takes from the loaded game: <see cref="GameLibraries"/>, <see cref="StubTokens"/> and <see cref="SavedMembers"/>.
/// </summary>
internal class LoadedGameTests
{
	private const string Source = """
		using System;
		using UnityEngine;

		namespace Game
		{
			public class Door : MonoBehaviour
			{
				public int Saved;
				[SerializeField] private int alsoSaved;
				private int hidden;
				public static int Shared;
				[NonSerialized] public int Skipped;
				public Lock Inner;
				public int Speed { get; set; }
				public event Action Opened;
				public void Open() { hidden++; alsoSaved++; }
				public int Add(int a) { return a + 1; }
				public abstract class Part { public abstract void Move(); }
				[Serializable] public class Lock { public int Code; public System.Collections.Generic.Dictionary<int, int> Map; }
			}
		}
		""";

	[Test]
	public async Task StubsAreFoundAgainInTheWrittenAssembly()
	{
		SmallGame game = await SmallGame.Export(Source);
		using TemporaryFolder folder = new();
		GameLibraries.Write(game.Data.AssemblyManager, folder.Path, null);
		using GameLibraries libraries = new(folder.Path);

		StubTokens stubs = new(game.Data.AssemblyManager, libraries, method => method.Name == "Open");
		StubTokens all = new(game.Data.AssemblyManager, libraries, _ => true);

		int token = stubs.Get("Assembly-CSharp").Single();
		using (Assert.Multiple())
		{
			await Assert.That(stubs.GetName("Assembly-CSharp", token)).IsEqualTo("System.Void Game.Door::Open()");
			await Assert.That(libraries.Find("Assembly-CSharp")!.Metadata.GetString(libraries.Find("Assembly-CSharp")!.Metadata.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(token & 0xFFFFFF)).Name)).IsEqualTo("Open");
			await Assert.That(all.Get("Assembly-CSharp").Select(method => all.GetName("Assembly-CSharp", method))).DoesNotContain("System.Void Game.Door+Part::Move()").And.Contains("System.Int32 Game.Door::Add(System.Int32)");
			await Assert.That(stubs.Get("Missing")).IsEmpty();
			await Assert.That(libraries.Names).Contains("Assembly-CSharp").And.Contains("UnityEngine");
		}
	}

	[Test]
	public async Task TheSettingsDecideWhatIsAStub()
	{
		SmallGame game = await SmallGame.Export(Source);
		IAssemblyManager manager = game.Data.AssemblyManager;
		TypeDefinition door = manager.GetAssemblies().First(a => a.Name == "Assembly-CSharp").Modules.SelectMany(m => m.GetAllTypes()).First(t => t.Name == "Door");
		MethodDefinition add = door.Methods.First(m => m.Name == "Add");
		MethodDefinition getter = door.Methods.First(m => m.Name == "get_Speed");
		MethodDefinition opened = door.Methods.First(m => m.Name == "add_Opened");

		FullConfiguration level1 = new();
		level1.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level1;
		FullConfiguration shells = new();
		shells.ExportSettings.JustMakeItCompile = true;

		using (Assert.Multiple())
		{
			await Assert.That(IsStub(new FullConfiguration(), add)).IsFalse().Because("a Mono game has all its code");
			await Assert.That(IsStub(level1, add)).IsTrue();
			await Assert.That(IsStub(shells, add)).IsTrue();
			await Assert.That(IsStub(shells, getter)).IsFalse();
			await Assert.That(IsStub(shells, opened)).IsFalse();
		}

		bool IsStub(FullConfiguration settings, MethodDefinition method) => StubTokens.CreateRule(manager, settings).Invoke(method);
	}

	[Test]
	[Arguments("../Escaped")]
	[Arguments("C:Escaped")]
	[Arguments(@"Folder\Escaped")]
	public async Task AnAssemblyCannotBeWrittenIntoAnotherFolder(string name)
	{
		SmallGame game = await SmallGame.Export(Source);
		using TemporaryFolder folder = new();
		AssemblyDefinition[] assemblies = [.. game.Data.AssemblyManager.GetAssemblies()];
		assemblies.Single(assembly => assembly.Name == "Assembly-CSharp").Name = name;
		string inner = Path.Combine(folder.Path, "Game");

		GameLibraries.Write(game.Data.AssemblyManager, inner, null);

		await Assert.That(Directory.EnumerateFileSystemEntries(folder.Path).Select(path => Path.GetFileName(path))).IsEquivalentTo(["Game"]);
		await Assert.That(Directory.EnumerateFiles(inner, "*.dll").Count()).IsEqualTo(assemblies.Length - 1);
	}

	[Test]
	public async Task FieldsThatUnitySavesAreKnown()
	{
		SmallGame game = await SmallGame.Export(Source);
		// A game has its class library with it. This one was compiled with the .NET of this computer.
		RuntimeContext context = game.Data.AssemblyManager.RuntimeContext!;
		foreach (string library in (string[])["System.Private.CoreLib", "System.Runtime"])
		{
			// When .NET is installed in its usual folder, the export has found them there already.
			if (context.GetLoadedAssemblies().All(assembly => assembly.Name != library))
			{
				string path = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, $"{library}.dll");
				context.AddAssembly(AssemblyDefinition.FromFile(path, createRuntimeContext: false));
			}
		}
		SavedMembers saved = new(game.Data);
		using TemporaryFolder folder = new();
		GameLibraries.Write(game.Data.AssemblyManager, folder.Path, null);
		using GameLibraries libraries = new(folder.Path);
		DecompilerTypeSystem types = new(libraries.Find("Assembly-CSharp")!, new UniversalAssemblyResolver(Path.Combine(folder.Path, "Assembly-CSharp.dll"), false, null, streamOptions: PEStreamOptions.PrefetchEntireImage));
		ITypeDefinition door = types.FindType(new FullTypeName("Game.Door")).GetDefinition()!;
		ITypeDefinition inner = types.FindType(new FullTypeName("Game.Door+Lock")).GetDefinition()!;

		using (Assert.Multiple())
		{
			await Assert.That(door.Fields.Where(saved.IsSaved).Select(field => field.Name)).IsEquivalentTo(["Saved", "alsoSaved", "Inner"]);
			await Assert.That(inner.Fields.Where(saved.IsSaved).Select(field => field.Name)).IsEquivalentTo(["Code"]);
			await Assert.That(door.Methods.Any(saved.IsCalledByAssets)).IsFalse();
		}
	}

	[Test]
	public async Task MethodsThatScenesAndAnimationsCallAreKnown()
	{
		SmallGame game = await SmallGame.Export("""
			using UnityEngine;

			namespace Game
			{
				public class Door : Base { public void Open() { } public void Swing() { } }
				public class Base : MonoBehaviour { public void Close() { } public void Never() { } }
				public class Other { public void Open() { } }
			}
			""");
		ProcessedAssetCollection collection = game.Data.AddNewProcessedCollection("Added");
		collection.CreateAnimationClip().Events_C74.AddNew().FunctionName = "Swing";
		IMonoBehaviour door = game.Data.GameBundle.FetchAssets().OfType<IMonoBehaviour>().First();
		collection.CreateMonoBehaviour().Structure = CreateEvent(collection, door, "Open");
		collection.CreateMonoBehaviour().Structure = CreateEvent(collection, door, "Close");
		SavedMembers saved = new(game.Data);
		using TemporaryFolder folder = new();
		GameLibraries.Write(game.Data.AssemblyManager, folder.Path, null);
		using GameLibraries libraries = new(folder.Path);
		DecompilerTypeSystem types = new(libraries.Find("Assembly-CSharp")!, new UniversalAssemblyResolver(Path.Combine(folder.Path, "Assembly-CSharp.dll"), false, null, streamOptions: PEStreamOptions.PrefetchEntireImage));

		IEnumerable<string> called = types.MainModule.TypeDefinitions.SelectMany(type => type.Methods).Where(saved.IsCalledByAssets).Select(method => method.FullName);
		await Assert.That(called).IsEquivalentTo(["Game.Door.Open", "Game.Door.Swing", "Game.Base.Close"]);
	}

	/// <summary>
	/// The data of a component with an event that calls a method of another component.
	/// </summary>
	private static SerializableStructure CreateEvent(AssetCollection collection, IMonoBehaviour target, string method)
	{
		SomeType call = new("PersistentCall", 1, new(SerializablePointerType.Shared, 0, "m_Target", false), new(new SomeType("string", 0, PrimitiveType.String), 0, "m_MethodName", true));
		SomeType calls = new("PersistentCallGroup", 2, new SerializableType.Field(call, 1, "m_Calls", false));
		SomeType unityEvent = new("UnityEvent", 3, new SerializableType.Field(calls, 0, "m_PersistentCalls", false));
		SomeType owner = new("Panel", 4, new SerializableType.Field(unityEvent, 0, "onClick", false));

		SerializableStructure data = (SerializableStructure)call.CreateInstance(3, collection.Version);
		((IPPtr_Object)data["m_Target"].AsAsset).SetAsset(collection, target);
		data["m_MethodName"].AsString = (Utf8String)method;
		SerializableStructure result = (SerializableStructure)owner.CreateInstance(0, collection.Version);
		((SerializableStructure)((SerializableStructure)result["onClick"].AsAsset)["m_PersistentCalls"].AsAsset)["m_Calls"].AsAssetArray = [data];
		return result;
	}

	private sealed class SomeType : SerializableType
	{
		public SomeType(string name, int depth, params Field[] fields) : base("Example", PrimitiveType.Complex, name)
		{
			Fields = fields;
			MaxDepth = depth;
		}

		public SomeType(string name, int depth, PrimitiveType type) : base(null, type, name)
		{
			MaxDepth = depth;
		}
	}

	private sealed class TemporaryFolder : IDisposable
	{
		public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AssetRipperTests", $"{nameof(LoadedGameTests)}_{Guid.NewGuid():N}");

		public void Dispose()
		{
			if (Directory.Exists(Path))
			{
				Directory.Delete(Path, true);
			}
		}
	}
}
