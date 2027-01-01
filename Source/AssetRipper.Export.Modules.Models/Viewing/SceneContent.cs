namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Everything that <see cref="SceneDescriptionWriter"/> puts into the description of a scene.
/// </summary>
/// <param name="Name">The name for people.</param>
/// <param name="IsPrefab">Whether it is a prefab, and not a scene.</param>
/// <param name="Token">See <see cref="ViewerScene.Token"/>.</param>
/// <param name="IsLinear">Whether the game calculates light in the linear color space.</param>
/// <param name="Pipeline">The name of the render pipeline in the format.</param>
/// <param name="Walk">The objects.</param>
/// <param name="Groups">The renderers.</param>
/// <param name="Chunks">The order of the meshes.</param>
/// <param name="Materials">The materials and textures.</param>
/// <param name="Lightmaps">The number of the texture for each light map, or -1.</param>
/// <param name="Lights">The lights that are on.</param>
/// <param name="Cameras">The cameras that are on.</param>
/// <param name="Environment">The ambient light and the fog.</param>
/// <param name="Missing">What the game shows and the viewer does not.</param>
internal sealed record class SceneContent(
	string Name,
	bool IsPrefab,
	string Token,
	bool IsLinear,
	string Pipeline,
	SceneWalk Walk,
	RendererGroups Groups,
	IReadOnlyList<MeshChunk> Chunks,
	SceneMaterials Materials,
	IReadOnlyList<int> Lightmaps,
	IReadOnlyList<SceneLight> Lights,
	IReadOnlyList<SceneCamera> Cameras,
	SceneEnvironment Environment,
	IReadOnlyList<MissingPart> Missing);
