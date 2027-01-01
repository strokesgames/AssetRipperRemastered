using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// A small game in memory with one scene and one collection for prefabs, scripts and other assets.
/// </summary>
internal sealed class ViewerTestGame
{
	public ViewerTestGame(string sceneName = "Level")
	{
		Assets = AssetCreator.CreateCollection(UnityVersion.V_2022);
		GameBundle bundle = (GameBundle)Assets.Bundle;
		SceneAssets = bundle.AddNewProcessedCollection("level0", UnityVersion.V_2022);
		Scene = SceneDefinition.FromName(sceneName);
		Scene.AddCollection(SceneAssets);
		GameData = new GameData(bundle, UnityVersion.V_2022, new BaseManager(static _ => { }), null);
	}

	public GameData GameData { get; }

	/// <summary>
	/// What the viewer keeps about this game.
	/// </summary>
	public ViewerGame Viewer => ViewerGame.Get(GameData);

	/// <summary>
	/// The collection for everything that is not in the scene.
	/// </summary>
	public ProcessedAssetCollection Assets { get; }

	/// <summary>
	/// The collection of the scene.
	/// </summary>
	public ProcessedAssetCollection SceneAssets { get; }

	public SceneDefinition Scene { get; }

	/// <summary>
	/// Adds an object with a Transform to the scene.
	/// </summary>
	public ITransform AddToScene(string name, ITransform? parent = null) => AddObject(SceneAssets, name, parent);

	/// <summary>
	/// Adds an object with a Transform that is not in the scene.
	/// </summary>
	public ITransform AddPrefab(string name, ITransform? parent = null) => AddObject(Assets, name, parent);

	/// <summary>
	/// Adds a component that was made with one of the Create methods of <see cref="AssetCreator"/>.
	/// </summary>
	public static T AddComponent<T>(ITransform transform, ClassIDType classID, T component) where T : IComponent
	{
		IGameObject gameObject = transform.GameObject_C4P!;
		component.GameObject_C2P = gameObject;
		gameObject.AddComponent(classID, component);
		return component;
	}

	/// <summary>
	/// Makes a scene for the viewer that has what a test needs, in place of a real one. It is open, so requests can use its token.
	/// </summary>
	public async Task<ViewerScene> OpenAsync(IReadOnlyList<GeometrySource> meshes, IReadOnlyList<IReadOnlyList<int>> chunks, IReadOnlyList<ViewerTexture> textures)
	{
		ViewerScene scene = await Viewer.GetSceneAsync(Scene);
		return await Viewer.GetSceneAsync(new object(), () => new ViewerScene()
		{
			Name = scene.Name,
			Token = ViewerScene.CreateToken(),
			Objects = scene.Objects,
			Parents = scene.Parents,
			Meshes = meshes,
			Textures = textures,
			Chunks = chunks,
			Description = scene.Description,
			Drawable = scene.Drawable,
			LowerDetails = scene.LowerDetails,
		});
	}

	private static ITransform AddObject(ProcessedAssetCollection collection, string name, ITransform? parent)
	{
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = name;
		gameObject.SetIsActive(true);
		ITransform transform = collection.CreateTransform();
		transform.InitializeDefault();
		transform.LocalScale_C4.CopyValues(Vector3.One);
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		if (parent is not null)
		{
			transform.Father_C4P = parent;
			parent.Children_C4P.Add(transform);
		}
		return transform;
	}
}
