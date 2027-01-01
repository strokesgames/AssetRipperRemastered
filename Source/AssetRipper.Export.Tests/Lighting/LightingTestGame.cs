using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Endian;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_104;
using AssetRipper.SourceGenerated.Classes.ClassID_157;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_258;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// A game with one scene, Assets/Scenes/Level.unity. The scene has no lighting data, because no player build contains any.
/// </summary>
internal sealed class LightingTestGame
{
	public const string BuiltInLightingData = "m_LightingDataAsset: {fileID: 20201, guid: 0000000000000000f000000000000000, type: 0}";
	private const string ScenePath = "/output/ExportedProject/Assets/Scenes/Level";

	public LightingTestGame(UnityVersion version)
	{
		SharedAssets = new GameFileCollection(Bundle, "sharedassets0.assets", version);
		Level = new GameFileCollection(Bundle, "level0", version);
		RenderSettings = Level.Add<IRenderSettings>(ClassIDType.RenderSettings);
		LightmapSettings = Level.Add<ILightmapSettings>(ClassIDType.LightmapSettings);
		Scene = SceneDefinition.FromPath("Assets/Scenes/Level");
		Scene.AddCollection(Level);
	}

	public GameBundle Bundle { get; } = new();
	public GameFileCollection SharedAssets { get; }
	public GameFileCollection Level { get; }
	public SceneDefinition Scene { get; }
	public IRenderSettings RenderSettings { get; }
	public ILightmapSettings LightmapSettings { get; }

	public ICubemap AddCubemap(string name, int size)
	{
		ICubemap cubemap = SharedAssets.Add<ICubemap>(ClassIDType.Cubemap);
		cubemap.Name = name;
		cubemap.Width = size;
		cubemap.Height = size;
		return cubemap;
	}

	/// <summary>
	/// Adds what a scene gets from the lighting data that Unity 6 gives to every scene that was never baked.
	/// </summary>
	public void UseDefaultLighting()
	{
		RenderSettings.GeneratedSkyboxReflectionP = AddCubemap("Default-Skybox-Cubemap", 128);
	}

	/// <summary>
	/// Adds what every bake leaves behind, even in a scene without any static object.
	/// </summary>
	public void UseBakedLighting()
	{
		RenderSettings.GeneratedSkyboxReflectionP = AddCubemap("ReflectionProbe-0", 128);
		AddLightProbes();
	}

	public void AddLightProbes()
	{
		LightmapSettings.LightProbesP = SharedAssets.Add<ILightProbes>(ClassIDType.LightProbes_258);
	}

	/// <summary>
	/// Makes a pointer to an asset of the third file that the scene depends on. This game does not have that file.
	/// </summary>
	public static void PointToAnUnloadedFile(IUnityAssetBase pointer)
	{
		EndianSpanReader reader = new([3, 0, 0, 0, 42, 0, 0, 0, 0, 0, 0, 0], EndianType.LittleEndian);
		pointer.ReadRelease(ref reader);
	}

	public ITexture2D AddLightmap()
	{
		ITexture2D lightmap = SharedAssets.Add<ITexture2D>(ClassIDType.Texture2D);
		lightmap.Name = "Lightmap-0_comp_light";
		LightmapSettings.Lightmaps.AddNew().Lightmap.SetAsset(Level, lightmap);
		return lightmap;
	}

	public IMeshRenderer AddRenderer(string name, ushort lightmapIndex)
	{
		IMeshRenderer renderer = AddComponent<IMeshRenderer>(name, ClassIDType.MeshRenderer);
		renderer.LightmapIndex_UInt16 = lightmapIndex;
		return renderer;
	}

	public T AddComponent<T>(string name, ClassIDType classID) where T : IComponent
	{
		IGameObject gameObject = Level.Add<IGameObject>(ClassIDType.GameObject);
		gameObject.Name = name;
		ITransform transform = Level.Add<ITransform>(ClassIDType.Transform);
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		T component = Level.Add<T>(classID);
		component.GameObject_C2P = gameObject;
		gameObject.AddComponent(classID, component);
		return component;
	}

	/// <summary>
	/// Generates the lighting data of the scene.
	/// </summary>
	public ILightingDataAsset CreateLightingData()
	{
		new LightingDataProcessor().Process(CreateGameData());
		return LightmapSettings.LightingDataAssetP ?? throw new NullReferenceException(nameof(LightmapSettings.LightingDataAssetP));
	}

	/// <summary>
	/// Processes and exports the game.
	/// </summary>
	/// <returns>The text of the scene and of its lighting data, which is null if the scene has none of its own.</returns>
	public (string Scene, string? LightingData, string? LightingDataMeta) Export()
	{
		GameData gameData = CreateGameData();
		new LightingDataProcessor().Process(gameData);
		new PrefabProcessor().Process(gameData);
		VirtualFileSystem fileSystem = new();
		new ExportHandler(new()).Export(gameData, "output", fileSystem);
		return (Read($"{ScenePath}.unity")!, Read($"{ScenePath}/LightingData.asset"), Read($"{ScenePath}/LightingData.asset.meta"));

		string? Read(string path) => fileSystem.File.Exists(path) ? fileSystem.File.ReadAllText(path) : null;
	}

	private GameData CreateGameData()
	{
		return new GameData(Bundle, Level.Version, new BaseManager((s) => { }), null);
	}
}
