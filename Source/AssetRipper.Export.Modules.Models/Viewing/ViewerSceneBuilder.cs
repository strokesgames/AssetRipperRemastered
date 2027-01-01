using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_4;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Turns a scene or prefab of the game into a <see cref="ViewerScene"/>.
/// </summary>
public static class ViewerSceneBuilder
{
	/// <summary>
	/// Builds the description of a scene. This reads no vertices and no pixels.
	/// </summary>
	/// <param name="name">The name for people.</param>
	/// <param name="isPrefab">Whether it is a prefab, and not a scene.</param>
	/// <param name="roots">The objects at the top.</param>
	/// <param name="assets">All assets of the scene, for its light. Empty for a prefab.</param>
	public static ViewerScene Build(string name, bool isPrefab, IEnumerable<ITransform> roots, IEnumerable<IUnityObjectBase> assets)
	{
		IReadOnlyCollection<IUnityObjectBase> sceneAssets = assets as IReadOnlyCollection<IUnityObjectBase> ?? assets.ToArray();
		string token = ViewerScene.CreateToken();
		SceneWalk walk = new(roots);
		bool isLinear = walk.Count == 0 || !GameColorSpace.IsGamma(walk.Objects[0]);
		SceneMaterials materials = new();
		IReadOnlyList<int> lightmaps = EnvironmentReader.ReadLightmaps(sceneAssets, materials);
		// A scene can have thousands of texts, and nobody should wait longer for its meshes because of them.
		SceneTextReader textReader = new(walk);
		Task lettersArePlaced = Task.Run(textReader.PlaceLetters);
		Drawable[] drawables = new DrawableFinder(walk, materials).Find().ToArray();
		lettersArePlaced.GetAwaiter().GetResult();
		SceneTexts texts = textReader.Finish(materials);
		RendererGroups groups = new(walk, drawables, lightmaps, texts.Drawables);
		IReadOnlyList<SceneCamera> cameras = EnvironmentReader.ReadCameras(walk);
		IReadOnlyList<MeshChunk> chunks = ChunkPlan.Create(groups.Meshes, groups.Groups, walk.Places, cameras.Count > 0 ? walk.Places[cameras[0].Object].World.Translation : null);
		string pipeline = SceneHeaderWriter.GetPipeline(groups.GetShownMaterials().Select(material => materials.Materials[material]).Where(static material => material.Text is null));
		LampReader lamps = new(
			walk,
			groups.GetLayers(),
			pipeline == SceneHeaderWriter.BuiltInPipeline,
			walk.Count > 0 && GameLightIntensity.IsLinear(walk.Objects[0]));
		SceneContent content = new(
			name,
			isPrefab,
			token,
			isLinear,
			pipeline,
			walk,
			groups,
			chunks,
			materials,
			lightmaps,
			lamps.Read(),
			cameras,
			EnvironmentReader.ReadEnvironment(sceneAssets, isLinear),
			MissingParts.Find(walk, groups, texts.Texts));

		return new ViewerScene()
		{
			Name = name,
			Token = token,
			Objects = walk.Objects,
			Parents = walk.Parents,
			Meshes = groups.Meshes,
			Textures = materials.Textures,
			Chunks = chunks.Select(static chunk => chunk.Meshes).ToArray(),
			Description = SceneDescriptionWriter.Write(content),
			Drawable = groups.Drawable,
			LowerDetails = groups.LowerDetails,
			Texts = texts.Texts,
		};
	}
}
