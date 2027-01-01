using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Configuration;
using AssetRipper.Processing.Prefabs;
using AssetRipper.Processing.Scenes;
using AssetRipper.Processing.ScriptableObject;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_1001;
using AssetRipper.SourceGenerated.Classes.ClassID_108;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_141;
using AssetRipper.SourceGenerated.Classes.ClassID_142;
using AssetRipper.SourceGenerated.Classes.ClassID_147;
using AssetRipper.SourceGenerated.Classes.ClassID_156;
using AssetRipper.SourceGenerated.Classes.ClassID_157;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Classes.ClassID_65;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// One scene, bundle, prefab or group that a processor cannot handle is left out, and the ones after it are still processed.
/// </summary>
internal class ProcessorLoopTests
{
	private readonly GameBundle gameBundle = new();

	[Test]
	public async Task SceneWithoutLightingDataDoesNotKeepTheNextOneFromGettingIt()
	{
		ILightmapSettings damaged = CreateLitScene("Damaged", out ProcessedAssetCollection damagedFile);
		FailingAsset.Replace(damagedFile.CreateLight(), nameof(ILight.BakingOutput));
		ILightmapSettings intact = CreateLitScene("Intact", out _);

		Process(new LightingDataProcessor());

		ILightingDataAsset[] lightingData = gameBundle.FetchAssets().OfType<ILightingDataAsset>().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(lightingData).Count().IsEqualTo(1).Because("the one of the damaged scene is not complete");
			await Assert.That(intact.LightingDataAssetP).IsEqualTo(lightingData.Single());
			await Assert.That(damaged.LightingDataAssetP).IsNull();
			await Assert.That(GetSkipped()).IsEqualTo("Scene 'Assets/Scenes/Damaged' could not be given its lighting data: Simulated failure. The scene is exported without baked lighting.");
		}
	}

	[Test]
	public async Task TerrainWithoutTexturesDoesNotKeepTheNextOneFromGettingThem()
	{
		ProcessedAssetCollection file = AddFile("level0");
		ITerrainData damaged = file.CreateTerrainData();
		damaged.Name = "Damaged";
		FailingAsset.Replace(damaged, nameof(ITerrainData.SplatDatabase));
		ITerrainData intact = file.CreateTerrainData();

		Process(new MainAssetProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(intact.MainAsset).IsEqualTo(intact);
			await Assert.That(GetSkipped()).StartsWith("TerrainData 'Damaged' (path ID 1) in 'level0' could not be connected with its textures and materials: Simulated failure.");
		}
	}

	[Test]
	public async Task ListOfPathsThatCannotBeReadDoesNotKeepTheNextOneFromBeingRead()
	{
		ProcessedAssetCollection file = AddFile("globalgamemanagers");
		FailingAsset.Replace(file.CreateResourceManager(), nameof(IResourceManager.Container));
		ITextAsset text = file.CreateTextAsset();
		text.Name = "text";
		AccessPairBase<Utf8String, IPPtr_Object> entry = file.CreateResourceManager().Container.AddNew();
		entry.Key = "folder/text";
		entry.Value.SetAsset(file, text);

		Process(new OriginalPathProcessor(BundledAssetsExportMode.DirectExport));

		using (Assert.Multiple())
		{
			await Assert.That(text.OriginalPath?.Replace('\\', '/')).IsEqualTo("Assets/Resources/folder/text");
			await Assert.That(GetSkipped()).StartsWith("ResourceManager (path ID 1) in 'globalgamemanagers' does not list the paths of its assets correctly: Simulated failure.");
		}
	}

	/// <summary>
	/// The number in the name of the first file is too large for an index.
	/// </summary>
	[Test]
	public async Task SceneWithoutAPathIsNamedAfterItsFileAndTheNextOneHasItsPath()
	{
		AddFile("level99999999999").CreateRenderSettings();
		AddFile("level0").CreateRenderSettings();
		AddFile("globalgamemanagers").CreateBuildSettings().Scenes.Add("Assets/Menus/First.unity");

		Process(new SceneDefinitionProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(GetScenePaths()).IsEqualTo("Assets/Menus/First|Assets/Scenes/level99999999999");
			await Assert.That(GetSkipped()).StartsWith("File 'level99999999999' could not be matched with its project path");
		}
	}

	/// <summary>
	/// The first bundle lists a scene in a file that it does not have.
	/// </summary>
	[Test]
	public async Task BundleWithAWrongSceneListDoesNotKeepTheNextOneFromNamingItsScene()
	{
		AddSceneBundle("first", "Assets/Menus/First.unity", "missing");
		AddSceneBundle("second", "Assets/Menus/Second.unity", "second");

		Process(new SceneDefinitionProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(GetScenePaths()).IsEqualTo("Assets/Menus/Second|Assets/Scenes/first");
			await Assert.That(GetSkipped()).StartsWith("AssetBundle").And.Contains("does not list its scenes correctly");
		}
	}

	/// <summary>
	/// Whether a MonoBehaviour is a group is asked for every one in the game.
	/// </summary>
	[Test]
	public async Task MonoBehaviourThatCannotBeExaminedDoesNotKeepGroupsFromBeingFound()
	{
		ProcessedAssetCollection file = AddFile("sharedassets0.assets");
		FailingAsset.Replace(file.CreateMonoBehaviour(), nameof(IUnityObjectBase.MainAsset));
		IMonoBehaviour intact = CreateGroupRoot(file, "Intact", "UnityEngine.Timeline", "TimelineAsset");

		Process(new ScriptableObjectProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(gameBundle.FetchAssets().OfType<ScriptableObjectGroup>().Select(group => group.Root)).IsEquivalentTo([intact]);
			await Assert.That(GetSkipped()).StartsWith("MonoBehaviour (path ID 1) in 'sharedassets0.assets' could not be searched for its parts: Simulated failure.");
		}
	}

	[Test]
	[Arguments("UnityEngine.Timeline", "TimelineAsset")]
	[Arguments("UnityEngine.Rendering.PostProcessing", "PostProcessProfile")]
	public async Task GroupWithoutReadablePartsIsASingleAssetAndTheNextOneIsStillAGroup(string scriptNamespace, string scriptName)
	{
		ProcessedAssetCollection file = AddFile("sharedassets0.assets");
		IMonoBehaviour damaged = FailingAsset.Replace(CreateGroupRoot(file, "Damaged", scriptNamespace, scriptName), nameof(IMonoBehaviour.Structure));
		IMonoBehaviour intact = CreateGroupRoot(file, "Intact", scriptNamespace, scriptName);

		Process(new ScriptableObjectProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(gameBundle.FetchAssets().OfType<ScriptableObjectGroup>().Select(group => group.Root)).IsEquivalentTo([intact]);
			await Assert.That(damaged.MainAsset).IsNull();
			await Assert.That(GetSkipped()).StartsWith("MonoBehaviour 'Damaged' (path ID 2) in 'sharedassets0.assets' could not be searched for its parts: Simulated failure.");
		}
	}

	/// <summary>
	/// Every object of the scene would be a file of its own if they stayed in the game.
	/// </summary>
	[Test]
	public async Task SceneThatCannotBePutTogetherIsTakenOutWithItsObjects()
	{
		AssetCollection damagedFile = AddSceneBundle("damaged", "Assets/Damaged.unity", "damaged", file => CreateObject(file, "Child", CreateObject(file, "Parent", null)));
		FailingAsset.Replace(damagedFile.OfType<IAssetBundle>().Single(), nameof(IAssetBundle.AssetBundleName_R));
		AssetCollection intactFile = AddSceneBundle("intact", "Assets/Intact.unity", "intact", file => CreateObject(file, "Object", null));
		SceneDefinition.FromPath("Assets/Damaged").AddCollection(damagedFile);
		SceneDefinition.FromPath("Assets/Intact").AddCollection(intactFile);

		Process(new PrefabProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(damagedFile.All(asset => asset is SkippedObject)).IsTrue();
			await Assert.That(string.Join(' ', gameBundle.FetchAssets().OfType<IGameObject>().Select(gameObject => gameObject.Name.String))).IsEqualTo("Object");
			await Assert.That(gameBundle.FetchAssets().OfType<PrefabHierarchyObject>()).IsEmpty();
			await Assert.That(string.Join(' ', gameBundle.FetchAssets().OfType<SceneHierarchyObject>().Select(scene => scene.Scene.Name))).IsEqualTo("Intact");
			await Assert.That(GetSkipped()).IsEqualTo("Scene 'Assets/Damaged' could not be put together: Simulated failure. The objects in it are not exported, and references to them are missing.");
		}
	}

	/// <summary>
	/// The hierarchy of the prefab was created already when the component throws, so it has to be taken out as well.
	/// </summary>
	/// <param name="hasPrefabInstance">Whether the game has a prefab asset for the damaged object, which only old Unity versions keep.</param>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task PrefabThatCannotBePutTogetherIsTakenOutWithItsObjects(bool hasPrefabInstance)
	{
		ProcessedAssetCollection file = AddFile("sharedassets0.assets");
		IGameObject root = CreateObject(file, "Damaged", null);
		IGameObject child = CreateObject(file, "Child", root);
		IBoxCollider collider = file.CreateBoxCollider();
		((IComponent)collider).GameObject_C2P = child;
		child.AddComponent(ClassIDType.BoxCollider, collider);
		FailingAsset.Replace(collider, nameof(IUnityObjectBase.MainAsset));
		if (hasPrefabInstance)
		{
			IPrefabInstance prefab = file.CreatePrefabInstance();
			prefab.RootGameObjectP = root;
		}
		CreateObject(file, "Intact", null);

		Process(new PrefabProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', gameBundle.FetchAssets().OfType<PrefabHierarchyObject>().Select(prefab => prefab.Name.String))).IsEqualTo("Intact");
			await Assert.That(string.Join(' ', gameBundle.FetchAssets().OfType<IGameObject>().Select(gameObject => gameObject.Name.String))).IsEqualTo("Intact");
			await Assert.That(string.Join(' ', gameBundle.FetchAssets().OfType<ITransform>().Select(transform => transform.GameObject_C4P!.Name.String))).IsEqualTo("Intact");
			await Assert.That(file.Assets[collider.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(SkipReport.ForLoading(gameBundle).Count).IsEqualTo(1);
			await Assert.That(GetSkipped()).Contains("could not be put together: Simulated failure.");
		}
	}

	/// <summary>
	/// The sprite fails after it was given to the texture, which must not list it any more.
	/// </summary>
	[Test]
	public async Task SpriteThatCannotBeConnectedIsTakenOutAndTheTextureHasTheOthers()
	{
		ProcessedAssetCollection file = AddFile("sharedassets0.assets");
		ITexture2D texture = file.CreateTexture2D();
		texture.Name = "Sheet";
		ISprite damaged = CreateSprite(file, "Damaged", texture);
		FailingAsset.Replace(damaged, nameof(ISprite.Rect));
		ISprite intact = CreateSprite(file, "Intact", texture);

		Process(new SpriteProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(file.Assets[damaged.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(gameBundle.FetchAssets().OfType<SpriteInformationObject>().Single().Sprites.Keys).IsEquivalentTo([intact]);
			await Assert.That(GetSkipped()).StartsWith("Sprite 'Damaged' (path ID 2) in 'sharedassets0.assets' could not be connected with its texture: Simulated failure.");
		}
	}

	private void Process(IAssetProcessor processor)
	{
		processor.Process(new GameData(gameBundle, UnityVersion.V_2022, new BaseManager(_ => { }), null));
	}

	private string GetSkipped()
	{
		return string.Join('|', SkipReport.ForLoading(gameBundle).GetItems().Select(item => item.ToString()));
	}

	private string GetScenePaths()
	{
		return string.Join('|', gameBundle.Scenes.Select(scene => scene.Path).Order(StringComparer.Ordinal));
	}

	private ProcessedAssetCollection AddFile(string name) => gameBundle.AddNewProcessedCollection(name, UnityVersion.V_2022);

	/// <summary>
	/// Adds a scene with the settings that every scene has.
	/// </summary>
	private ILightmapSettings CreateLitScene(string name, out ProcessedAssetCollection file)
	{
		file = AddFile(name);
		SceneDefinition.FromName(name).AddCollection(file);
		file.CreateRenderSettings();
		return file.CreateLightmapSettings();
	}

	/// <summary>
	/// Adds an asset bundle with one file, which contains a scene.
	/// </summary>
	/// <param name="name">The name of the bundle and its file.</param>
	/// <param name="scenePath">The path of the scene that the bundle lists.</param>
	/// <param name="sceneFile">The file that the bundle lists for the scene.</param>
	/// <param name="addObjects">Creates the objects of the scene, or null.</param>
	private AssetCollection AddSceneBundle(string name, string scenePath, string sceneFile, Action<ProcessedAssetCollection>? addObjects = null)
	{
		byte[] contents = SyntheticBundle.CreateCompressed(1000, -1, (name, SyntheticGame.CreateFile(file =>
		{
			file.CreateRenderSettings();
			IAssetBundle assetBundle = file.CreateAssetBundle();
			assetBundle.AssetBundleName_R = name;
			assetBundle.IsStreamedSceneAssetBundle = true;
			assetBundle.SceneHashes!.Add(scenePath, sceneFile);
			addObjects?.Invoke(file);
		})));
		FileContainer container = (FileContainer)SchemeReader.ReadFile(contents, name, name);
		container.ReadContentsRecursively();
		SerializedBundle bundle = SerializedBundle.FromFileContainer(container, new GameAssetFactory(new BaseManager(_ => { })));
		gameBundle.AddBundle(bundle);
		return bundle.Collections.Single();
	}

	private static IMonoBehaviour CreateGroupRoot(ProcessedAssetCollection file, string name, string scriptNamespace, string scriptName)
	{
		IMonoScript script = file.CreateMonoScript();
		script.Namespace = scriptNamespace;
		script.ClassName_R = scriptName;
		IMonoBehaviour root = file.CreateMonoBehaviour();
		root.Name = name;
		root.ScriptP = script;
		return root;
	}

	private static IGameObject CreateObject(ProcessedAssetCollection file, string name, IGameObject? parent)
	{
		IGameObject gameObject = file.CreateGameObject();
		gameObject.Name = name;
		ITransform transform = file.CreateTransform();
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

	private static ISprite CreateSprite(ProcessedAssetCollection file, string name, ITexture2D texture)
	{
		ISprite sprite = file.CreateSprite();
		sprite.Name = name;
		sprite.RD.Texture.SetAsset(file, texture);
		return sprite;
	}
}
