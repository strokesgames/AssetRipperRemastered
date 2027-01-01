using AssetRipper.Import.Skipping;

namespace AssetRipper.Processing;

/// <summary>
/// The processing steps that are left out for the assets, scenes and scripts they cannot handle.
/// </summary>
internal static class SkipSteps
{
	private const string NotExported = "It is not exported, and references to it are missing.";

	/// <summary>
	/// The report about loading and processing the game.
	/// </summary>
	public static SkipReport GetSkipReport(this GameData gameData) => SkipReport.ForLoading(gameData.GameBundle);

	public static SkipStep ScenePath { get; } = new("could not be matched with its project path", "The scene is named after its file.");
	public static SkipStep BundledScenePaths { get; } = new("does not list its scenes correctly", "The scenes without a path are named after their files.");
	public static SkipStep OriginalPaths { get; } = new("does not list the paths of its assets correctly", "The assets without a path are sorted into folders by their type.");
	public static SkipStep MainAsset { get; } = new("could not be connected with its textures and materials", "They are exported as separate files.");
	public static SkipStep AnimatorController { get; } = new("could not be rebuilt", NotExported);
	public static SkipStep AudioMixerGroup { get; } = new("could not be connected with its audio mixer", "The volume and pitch of the group are not connected with the snapshots of the mixer.");
	public static SkipStep AudioMixer { get; } = new("could not be rebuilt", "The mixer, its groups and its snapshots are not exported, and references to them are missing.");
	public static SkipStep AnimationPaths { get; } = new("could not be searched for the paths of animated objects", "Animation clips may name these objects by a number.");
	public static SkipStep EditorFormat { get; } = new("could not be converted for the editor", NotExported);
	public static SkipStep EditorValues { get; } = new("could not be given all its editor settings", "The settings that a game does not store have default values.");
	public static SkipStep LightingData { get; } = new("could not be given its lighting data", "The scene is exported without baked lighting.");
	public static SkipStep MissingTransform { get; } = new("could not be given a transform", "The object may be missing in its scene or prefab.");
	public static SkipStep Hierarchy { get; } = new("could not be put together", "The objects in it are not exported, and references to them are missing.");
	public static SkipStep Sprite { get; } = new("could not be connected with its texture", NotExported);
	public static SkipStep SpriteTexture { get; } = new("could not be connected with its sprites", "The texture may be exported without some of them.");
	public static SkipStep StoredSprites { get; } = new("could not be given the sprites that it stores", "The sprites that only this atlas has may be missing.");
	public static SkipStep SharedSprites { get; } = new("could not be compared with the atlases that have the same sprites", "Sprites that it shares with them may only be exported with one atlas.");
	public static SkipStep SharedSprite { get; } = new("could not be copied for another atlas that has it", "The texture of that atlas is exported without it.");
	public static SkipStep ScriptableObjectParts { get; } = new("could not be searched for its parts", "The parts are exported as separate files.");
	public static SkipStep StaticMeshes { get; } = new("ended early", "Renderers that were not separated keep their combined meshes.");
	public static SkipStep SeparatedMesh { get; } = new("could not be separated from its combined mesh", "The objects that use it keep the combined mesh.");
	public static SkipStep Script { get; } = new("could not be repaired", "It is exported as it is, and may not compile.");
	public static SkipStep Processor { get; } = new("ended early", "The rest of the game is exported without this step.");
}
