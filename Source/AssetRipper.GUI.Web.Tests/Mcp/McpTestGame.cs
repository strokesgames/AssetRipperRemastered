using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// A small in-memory game for the MCP tool tests: one scene with a GameObject hierarchy, a scripted Door, and a text asset.
/// </summary>
internal sealed class McpTestGame
{
	private McpTestGame(GameData gameData, ProcessedAssetCollection collection, SceneDefinition scene, IGameObject root, IGameObject child, IGameObject door, IMonoBehaviour doorBehaviour, IMonoScript doorScript, ITextAsset notes)
	{
		GameData = gameData;
		Collection = collection;
		Scene = scene;
		Root = root;
		Child = child;
		Door = door;
		DoorBehaviour = doorBehaviour;
		DoorScript = doorScript;
		Notes = notes;
	}

	public GameData GameData { get; }
	public ProcessedAssetCollection Collection { get; }
	public SceneDefinition Scene { get; }
	public IGameObject Root { get; }
	public IGameObject Child { get; }
	public IGameObject Door { get; }
	public IMonoBehaviour DoorBehaviour { get; }
	public IMonoScript DoorScript { get; }
	public ITextAsset Notes { get; }

	/// <summary>
	/// Builds the game: Root with one Child, and Door with a Game.Door MonoBehaviour, in the scene Main.
	/// </summary>
	public static McpTestGame Create(int extraGameObjects = 0)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		SceneDefinition scene = SceneDefinition.FromName("Main");
		scene.AddCollection(collection);

		IGameObject root = CreateGameObject(collection, "Root", null);
		IGameObject child = CreateGameObject(collection, "Child", root.GetTransform());
		IGameObject door = CreateGameObject(collection, "Door", null);
		List<IGameObject> gameObjects = [root, child, door];
		for (int i = 0; i < extraGameObjects; i++)
		{
			gameObjects.Add(CreateGameObject(collection, $"Extra{i:D3}", root.GetTransform()));
		}

		IMonoScript doorScript = collection.CreateMonoScript();
		doorScript.ClassName_R = "Door";
		doorScript.Namespace = "Game";
		doorScript.AssemblyName = "Assembly-CSharp";
		IMonoBehaviour doorBehaviour = collection.CreateMonoBehaviour();
		doorBehaviour.ScriptP = doorScript;
		doorBehaviour.GameObject_C2P = door;
		door.AddComponent(ClassIDType.MonoBehaviour, doorBehaviour);

		ITextAsset notes = collection.CreateTextAsset();
		notes.Name = "Notes";
		notes.Script_C49 = "Line one\nLine two";

		SceneHierarchyObject hierarchy = collection.CreateAsset(-1, assetInfo => new SceneHierarchyObject(assetInfo, scene));
		hierarchy.GameObjects.AddRange(gameObjects);
		hierarchy.Components.Add(doorBehaviour);
		hierarchy.SetMainAsset();

		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
		return new McpTestGame(gameData, collection, scene, root, child, door, doorBehaviour, doorScript, notes);
	}

	/// <summary>
	/// Adds a MonoScript of Assembly-CSharp that nothing uses.
	/// </summary>
	public IMonoScript AddScript(string @namespace, string className)
	{
		IMonoScript script = Collection.CreateMonoScript();
		script.ClassName_R = className;
		script.Namespace = @namespace;
		script.AssemblyName = "Assembly-CSharp";
		return script;
	}

	private static IGameObject CreateGameObject(ProcessedAssetCollection collection, string name, ITransform? parent)
	{
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = name;
		ITransform transform = collection.CreateTransform();
		// An identity rotation and unit scale, so exports that build scenes from the hierarchy accept it.
		transform.InitializeDefault();
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		if (parent is not null)
		{
			transform.Father_C4P = parent;
			parent.Children_C4P.Add(transform);
		}
		return gameObject;
	}
}
