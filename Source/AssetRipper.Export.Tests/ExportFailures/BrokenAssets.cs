using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_1001;
using AssetRipper.SourceGenerated.Classes.ClassID_320;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_78;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.ExportFailures;

/// <summary>
/// Builds a game with assets that cannot be exported, because they reference the tag manager.
/// </summary>
/// <remarks>
/// The tag manager is a file in ProjectSettings without a GUID, so writing a reference to it throws while the asset is exported.
/// </remarks>
internal sealed class BrokenAssets
{
	public BrokenAssets()
	{
		Collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		TagManager = Collection.CreateTagManager();
	}

	public ProcessedAssetCollection Collection { get; }

	private ITagManager TagManager { get; }

	private readonly List<IGameObject> brokenPrefabs = [];

	/// <summary>
	/// Adds an animation clip with a curve that animates an object reference.
	/// </summary>
	/// <param name="name">The name of the clip.</param>
	/// <param name="broken">Whether the curve references the tag manager, which makes the clip fail.</param>
	public IAnimationClip AddClip(string name, bool broken)
	{
		IAnimationClip clip = Collection.CreateAnimationClip();
		clip.Name = name;
		clip.PPtrCurves_C74!.AddNew().Curve.AddNew().Value.SetAsset(Collection, broken ? TagManager : null);
		return clip;
	}

	/// <summary>
	/// Adds a prefab that cannot be exported.
	/// </summary>
	public void AddPrefab(string name)
	{
		brokenPrefabs.Add(CreateGameObject(Collection, name, null));
	}

	/// <summary>
	/// Adds a prefab whose child has a playable director that is bound to the tag manager, so only this component cannot be exported.
	/// </summary>
	public void AddPrefabWithBrokenComponent(string name)
	{
		IGameObject root = CreateGameObject(Collection, name, null);
		AddDirector(Collection, CreateGameObject(Collection, "Child", root));
	}

	/// <summary>
	/// Adds a scene with one game object.
	/// </summary>
	/// <param name="path">The project path of the scene without its extension. Scenes of different asset bundles can have the same one.</param>
	/// <param name="objectName">The name of the game object.</param>
	/// <param name="broken">Whether the scene contains a prefab instance that refers to the tag manager, which makes the scene fail.</param>
	/// <param name="brokenComponent">Whether the game object has a playable director that is bound to the tag manager, so only this component fails.</param>
	public void AddScene(string path, string objectName, bool broken, bool brokenComponent = false)
	{
		ProcessedAssetCollection sceneCollection = ((GameBundle)Collection.Bundle).AddNewProcessedBundle(objectName).AddNewProcessedCollection(objectName, Collection.Version);
		IGameObject gameObject = CreateGameObject(sceneCollection, objectName, null);
		if (broken)
		{
			CreateBrokenPrefabInstance(sceneCollection);
		}
		if (brokenComponent)
		{
			AddDirector(sceneCollection, gameObject);
		}
		SceneDefinition.FromPath(path).AddCollection(sceneCollection);
	}

	public ITextAsset AddTextAsset(string name)
	{
		ITextAsset textAsset = Collection.CreateTextAsset();
		textAsset.Name = name;
		textAsset.Script_C49 = "content";
		return textAsset;
	}

	/// <summary>
	/// Creates the game, with the scenes and prefabs in the form in which they are exported.
	/// </summary>
	public GameData CreateGameData()
	{
		GameData gameData = new((GameBundle)Collection.Bundle, Collection.Version, new BaseManager((s) => { }), null);
		new PrefabProcessor().Process(gameData);
		foreach (IGameObject root in brokenPrefabs)
		{
			PrefabHierarchyObject hierarchy = (PrefabHierarchyObject)root.MainAsset!;
			hierarchy.PrefabInstances.Add(CreateBrokenPrefabInstance(Collection));
			hierarchy.SetMainAsset();
		}
		return gameData;
	}

	/// <summary>
	/// Creates a part of a scene or prefab that cannot be left out, and that cannot be exported either.
	/// </summary>
	private IPrefabInstance CreateBrokenPrefabInstance(ProcessedAssetCollection collection)
	{
		IPrefabInstance instance = collection.CreatePrefabInstance();
		instance.Modification.Modifications.AddNew().ObjectReference.SetAsset(collection, TagManager);
		return instance;
	}

	private static IGameObject CreateGameObject(ProcessedAssetCollection collection, string name, IGameObject? parent)
	{
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = name;
		ITransform transform = collection.CreateTransform();
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		if (parent is not null)
		{
			ITransform parentTransform = parent.GetTransform();
			transform.Father_C4P = parentTransform;
			parentTransform.Children_C4P.Add(transform);
		}
		return gameObject;
	}

	private void AddDirector(ProcessedAssetCollection collection, IGameObject gameObject)
	{
		IPlayableDirector director = collection.CreatePlayableDirector();
		director.GameObject_C8P = gameObject;
		director.SceneBindings_C320!.AddNew().Value.SetAsset(collection, TagManager);
		gameObject.AddComponent(ClassIDType.PlayableDirector, director);
	}
}
