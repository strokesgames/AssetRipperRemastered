using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Checksum;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.AnimatorControllers;
using AssetRipper.Processing.AudioMixers;
using AssetRipper.Processing.Configuration;
using AssetRipper.Processing.Editor;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_206;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_241;
using AssetRipper.SourceGenerated.Classes.ClassID_243;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_90;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.BlendTreeConstant;
using AssetRipper.SourceGenerated.Subclasses.BlendTreeNodeConstant;
using AssetRipper.SourceGenerated.Subclasses.GUID;
using AssetRipper.SourceGenerated.Subclasses.SelectorStateConstant;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;
using AssetRipper.SourceGenerated.Subclasses.StateConstant;
using AssetRipper.SourceGenerated.Subclasses.StateMachineConstant;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// An asset that a processor cannot handle does not end the processing, and is not used half processed.
/// </summary>
internal class ProcessingTests
{
	[Test]
	public async Task ProcessorThatThrowsIsReportedAndTheLoadGoesOn()
	{
		GameData gameData = CreateGame(out _);

		ContainedProcessor.Run(new ScriptedProcessor(_ => throw new InvalidOperationException("Simulated failure.")), gameData);

		await Assert.That(GetSkipped(gameData)).IsEqualTo("Processing step 'ScriptedProcessor' ended early: Simulated failure. The rest of the game is exported without this step.");
	}

	[Test]
	public async Task CancellationAndFullMemoryEndTheLoad()
	{
		GameData gameData = CreateGame(out _);

		using (Assert.Multiple())
		{
			await Assert.That(() => ContainedProcessor.Run(new ScriptedProcessor(_ => throw new OperationCanceledException()), gameData)).Throws<OperationCanceledException>();
			await Assert.That(() => ContainedProcessor.Run(new ScriptedProcessor(_ => throw new OutOfMemoryException()), gameData)).Throws<OutOfMemoryException>();
			await Assert.That(GetSkipped(gameData)).IsEqualTo("");
		}
	}

#if DEBUG
	/// <summary>
	/// A failed assertion is a bug in the program, and has to fail the test in which it happens.
	/// </summary>
	[Test]
	public async Task FailedAssertionIsNotSkipped()
	{
		GameData gameData = CreateGame(out _);

		await Assert.That(() => ContainedProcessor.Run(new ScriptedProcessor(_ => Debug.Assert(false, "Simulated bug.")), gameData)).Throws<Exception>();

		await Assert.That(GetSkipped(gameData)).IsEqualTo("");
	}
#endif

	/// <summary>
	/// The second layer of the broken controller has a state machine that does not exist, so its first state machine is created before the
	/// controller fails. In this Unity version, a state machine does not need a state.
	/// </summary>
	[Test]
	public async Task AnimatorControllerThatCannotBeRebuiltIsTakenOutWithItsParts()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection, AssetFormat.Release, new UnityVersion(4, 7, 2));
		IAnimatorController broken = AddController(collection, "Broken");
		broken.Controller.LayerArray.AddNew().Data.StateMachineIndex = 5;
		IAnimatorController intact = AddController(collection, "Intact");

		new AnimatorControllerProcessor().Process(gameData);

		List<IUnityObjectBase> generated = gameData.GameBundle.FetchAssets().Where(asset => asset.Collection != collection).ToList();
		using (Assert.Multiple())
		{
			await Assert.That(collection.TryGetAsset<IAnimatorController>(broken.PathID)).IsNull();
			await Assert.That(collection.Assets[broken.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(collection.TryGetAsset<IAnimatorController>(intact.PathID)).IsEqualTo(intact).Because(GetSkipped(gameData));
			await Assert.That(intact.AnimatorLayers).Count().IsEqualTo(1);
			await Assert.That(generated.OfType<SkippedObject>()).IsNotEmpty();
			await Assert.That(generated.Where(asset => asset is not SkippedObject).All(asset => asset.MainAsset == intact)).IsTrue();
			await Assert.That(GetSkipped(gameData)).StartsWith("AnimatorController 'Broken' (path ID 1)");
		}
	}

	/// <summary>
	/// The second node of the blend tree lists the first one as its child. Creating it used to end the program, because the stack was full.
	/// </summary>
	[Test]
	public async Task BlendTreeThatContainsItselfHasNoMotionThere()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection, AssetFormat.Release);
		IAnimatorController controller = AddBlendTree(collection, [1, 2], [0], []);

		new AnimatorControllerProcessor().Process(gameData);

		IBlendTree[] trees = gameData.GameBundle.FetchAssets().OfType<IBlendTree>().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(collection.TryGetAsset<IAnimatorController>(controller.PathID)).IsEqualTo(controller).Because(GetSkipped(gameData));
			await Assert.That(string.Join(' ', trees.Select(tree => tree.Childs.Count))).IsEqualTo("2 1");
			await Assert.That(trees[1].Childs[0].Motion.IsNull()).IsTrue();
			await Assert.That(GetSkipped(gameData)).StartsWith("AnimatorController 'Blend' (path ID 1)").And.Contains("has a blend tree that contains itself.");
		}
	}

	/// <summary>
	/// Two nodes share a child, and one lists itself, which is how some games mark a missing motion.
	/// </summary>
	[Test]
	public async Task BlendTreeWithoutACycleIsNotChanged()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection, AssetFormat.Release);
		AddBlendTree(collection, [1, 2, 0], [3], [3], []);

		new AnimatorControllerProcessor().Process(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', gameData.GameBundle.FetchAssets().OfType<IBlendTree>().Select(tree => tree.Childs.Count))).IsEqualTo("3 1 1");
			await Assert.That(GetSkipped(gameData)).IsEqualTo("");
		}
	}

	/// <summary>
	/// The exit of a state machine without states leads to the state machine that contains it, which is itself here.
	/// The search for the outermost one used to go on forever.
	/// </summary>
	[Test]
	public async Task StateMachineThatContainsItselfIsNotFollowedForever()
	{
		const uint StateMachineTransition = 30000;
		GameData gameData = CreateGame(out ProcessedAssetCollection collection, AssetFormat.Release);
		IAnimatorController controller = AddController(collection, "Loop");
		IStateConstant state = AddState(controller, out IStateMachineConstant stateMachine);
		SelectorStateConstant entry = stateMachine.SelectorStateConstantArray!.AddNew().Data;
		entry.FullPathID = 77;
		entry.IsEntry = true;
		SelectorStateConstant exit = stateMachine.SelectorStateConstantArray.AddNew().Data;
		exit.FullPathID = 77;
		exit.TransitionConstantArray.AddNew().Data.Destination = StateMachineTransition + 2;
		state.TransitionConstantArray.AddNew().Data.DestinationState = StateMachineTransition + 1;

		Task task = Task.Factory.StartNew(() => new AnimatorControllerProcessor().Process(gameData), TaskCreationOptions.LongRunning);
		await task.WaitAsync(TimeSpan.FromSeconds(60));

		using (Assert.Multiple())
		{
			await Assert.That(collection.Assets[controller.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(GetSkipped(gameData)).Contains("could not be rebuilt: A state machine contains itself.");
		}
	}

	/// <summary>
	/// The mixer lists a group that does not exist.
	/// </summary>
	[Test]
	public async Task AudioMixerThatCannotBeRebuiltIsTakenOutWithItsGroups()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection);
		IAudioMixerController mixer = collection.CreateAudioMixerController();
		mixer.Name = "Broken";
		mixer.MixerConstant_C240.GroupGUIDs.AddNew().CopyValues(UnityGuid.NewGuid());
		IAudioMixerGroupController group = collection.CreateAudioMixerGroupController();
		group.AudioMixer_C273P = mixer;
		group.GroupID_C273.CopyValues(UnityGuid.NewGuid());

		new AudioMixerProcessor().Process(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(collection.Assets[mixer.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(collection.Assets[group.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(GetSkipped(gameData)).StartsWith("AudioMixerController 'Broken' (path ID 1)");
		}
	}

	/// <summary>
	/// The streamed curves of the broken clip have no binding, so its conversion stops halfway.
	/// </summary>
	[Test]
	public async Task ClipThatCannotBeConvertedIsTakenOutAndTheOthersAreConverted()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection, AssetFormat.Release);
		IAnimationClip broken = collection.CreateAnimationClip();
		broken.Name = "Broken";
		broken.MuscleClip_C74!.Clip.Data.DenseClip.FrameCount = 1;
		broken.MuscleClip_C74.Clip.Data.DenseClip.CurveCount = 1;
		broken.MuscleClip_C74.Clip.Data.DenseClip.SampleRate = 60;
		broken.MuscleClip_C74.Clip.Data.DenseClip.SampleArray.Add(1);
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = "Intact";

		new EditorFormatProcessor(BundledAssetsExportMode.DirectExport).Process(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(collection.Assets[broken.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(gameObject.TagString.String).IsEqualTo("Untagged").Because("the assets after the clip are converted as well");
			await Assert.That(GetSkipped(gameData)).StartsWith("AnimationClip 'Broken' (path ID 1)");
		}
	}

	/// <summary>
	/// Without a transform of its own, the object of an animator used to end the editor format conversion of the whole game.
	/// </summary>
	[Test]
	public async Task AnimatorWithoutATransformDoesNotKeepOtherAssetsFromBeingConverted()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection, AssetFormat.Release);
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = "Object";
		IAnimator animator = collection.CreateAnimator();
		animator.HasTransformHierarchy = true;
		animator.GameObjectP = gameObject;
		gameObject.AddComponent(ClassIDType.Animator, animator);

		new EditorFormatProcessor(BundledAssetsExportMode.DirectExport).Process(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(gameObject.TagString.String).IsEqualTo("Untagged");
			await Assert.That(collection.Assets[animator.PathID]).IsEqualTo(animator).Because("only its paths are unknown");
			await Assert.That(SkipReport.ForLoading(gameData.GameBundle).Count).IsEqualTo(1);
		}
	}

	/// <summary>
	/// The sprite is in two atlases, which have their own textures. This used to end the load or the export.
	/// </summary>
	/// <remarks>
	/// <see cref="SharedSpriteProcessor"/> gives such a sprite an atlas, and <see cref="SpriteProcessor"/> has to come to the same decision without it.
	/// </remarks>
	[Test]
	[Arguments(false, false, false)]
	[Arguments(false, false, true)]
	[Arguments(true, false, false)]
	[Arguments(true, false, true)]
	[Arguments(false, true, false)]
	[Arguments(false, true, true)]
	[Arguments(true, true, false)]
	[Arguments(true, true, true)]
	public async Task SpriteInTwoAtlasesBelongsToTheSameOneInEveryOrder(bool reversed, bool firstIsVariant, bool withSharedSprites)
	{
		GameBundle gameBundle = new();
		string[] names = reversed ? ["b", "a"] : ["a", "b"];
		Dictionary<string, ProcessedAssetCollection> files = names.ToDictionary(name => name, name => gameBundle.AddNewProcessedCollection(name, UnityVersion.V_2022));
		ISprite sprite = files["a"].CreateSprite();
		sprite.Name = "Sprite";
		AddAtlas(files["a"], "First", sprite).IsVariant = firstIsVariant;
		AddAtlas(files["b"], "Second", sprite);
		GameData gameData = new(gameBundle, UnityVersion.V_2022, new BaseManager(_ => { }), null);

		if (withSharedSprites)
		{
			new SharedSpriteProcessor(false).Process(gameData);
		}
		new SpriteProcessor().Process(gameData);

		SpriteInformationObject[] textures = gameBundle.FetchAssets().OfType<SpriteInformationObject>().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(((SpriteInformationObject)sprite.MainAsset!).Texture.Name.String).IsEqualTo(firstIsVariant ? "Second texture" : "First texture")
				.Because("the original atlas comes before its variant, and then the first file");
			await Assert.That(textures.All(texture => texture.Sprites.ContainsKey(sprite))).IsTrue().Because("both are sprite textures");
			await Assert.That(GetSkipped(gameData)).IsEqualTo("").Because("intact games have such sprites too");
		}
	}

	/// <summary>
	/// Two atlases list the same place in the same texture. This used to end the load.
	/// </summary>
	[Test]
	public async Task SpriteInTwoAtlasesWithTheSameTextureIsInTheTextureOnce()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection);
		ISprite sprite = collection.CreateSprite();
		ISpriteAtlas first = AddAtlas(collection, "First", sprite);
		ISpriteAtlas second = AddAtlas(collection, "Second", sprite);
		second.RenderDataMap.GetPair(0).Value.Texture.SetAsset(collection, first.RenderDataMap.GetPair(0).Value.Texture.TryGetAsset(collection));

		new SpriteProcessor().Process(gameData);

		SpriteInformationObject texture = (SpriteInformationObject)sprite.MainAsset!;
		using (Assert.Multiple())
		{
			await Assert.That(texture.Texture.Name.String).IsEqualTo("First texture");
			await Assert.That(texture.Sprites.Single().Value).IsEqualTo(first);
			await Assert.That(GetSkipped(gameData)).IsEqualTo("");
		}
	}

	/// <summary>
	/// Each texture used to claim the atlas for itself, although an asset can be in one exported file only.
	/// </summary>
	[Test]
	public async Task AtlasWithTwoTexturesBelongsToTheLastOne()
	{
		GameData gameData = CreateGame(out ProcessedAssetCollection collection);
		ISpriteAtlas atlas = collection.CreateSpriteAtlas();
		foreach (string name in (string[])["First", "Second"])
		{
			ISprite sprite = collection.CreateSprite();
			sprite.Name = name;
			sprite.RenderDataKey!.Key.CopyValues(UnityGuid.NewGuid());
			AddTexture(collection, atlas, $"{name} texture", sprite);
		}

		new SpriteProcessor().Process(gameData);

		SpriteInformationObject[] textures = gameData.GameBundle.FetchAssets().OfType<SpriteInformationObject>().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', textures.SelectMany(texture => texture.Sprites.Keys).Select(sprite => sprite.Name.String))).IsEqualTo("First Second");
			await Assert.That(atlas.MainAsset).IsEqualTo(textures[1]);
			await Assert.That(textures.All(texture => texture.Texture.MainAsset == texture)).IsTrue();
			await Assert.That(GetSkipped(gameData)).IsEqualTo("");
		}
	}

	private static IAnimatorController AddController(ProcessedAssetCollection collection, string name)
	{
		IAnimatorController controller = collection.CreateAnimatorController();
		controller.Name = name;
		controller.TOS.Add(0, name);
		controller.Controller.StateMachineArray.AddNew();
		controller.Controller.LayerArray.AddNew();
		return controller;
	}

	/// <param name="collection">Receives the controller.</param>
	/// <param name="children">The indices of the children of each node in the blend tree. A node without children is an animation clip.</param>
	private static IAnimatorController AddBlendTree(ProcessedAssetCollection collection, params uint[][] children)
	{
		IAnimatorController controller = AddController(collection, "Blend");
		IStateConstant state = AddState(controller, out _);
		IBlendTreeConstant tree = state.BlendTreeConstantArray.AddNew().Data;
		foreach (uint[] indices in children)
		{
			IBlendTreeNodeConstant node = tree.NodeArray.AddNew().Data;
			node.ChildIndices.AddRange(indices);
			node.Blend1dData!.Data.ChildThresholdArray.AddRange(indices.Select(index => (float)index));
			node.BlendEventID = uint.MaxValue;
			node.BlendEventYID = uint.MaxValue;
			node.ClipID = uint.MaxValue;
			node.Duration = 1;
		}
		return controller;
	}

	/// <summary>
	/// Adds the state "Layer.State" to a controller that has no state yet.
	/// </summary>
	private static IStateConstant AddState(IAnimatorController controller, out IStateMachineConstant stateMachine)
	{
		controller.TOS.Add(1, "State");
		controller.TOS.Add(2, "Layer.State");
		stateMachine = controller.Controller.StateMachineArray[0].Data;
		SelectorStateConstant entry = stateMachine.SelectorStateConstantArray!.AddNew().Data;
		entry.FullPathID = Crc32Algorithm.HashUTF8("Layer");
		entry.IsEntry = true;
		IStateConstant state = stateMachine.StateConstantArray.AddNew().Data;
		state.NameID = 1;
		state.FullPathID = 2;
		return state;
	}

	private static ISpriteAtlas AddAtlas(ProcessedAssetCollection collection, string name, ISprite sprite)
	{
		ISpriteAtlas atlas = collection.CreateSpriteAtlas();
		atlas.Name = name;
		AddTexture(collection, atlas, $"{name} texture", sprite);
		return atlas;
	}

	/// <summary>
	/// Adds a sprite and the texture that contains it to an atlas.
	/// </summary>
	private static void AddTexture(ProcessedAssetCollection collection, ISpriteAtlas atlas, string name, ISprite sprite)
	{
		ITexture2D texture = collection.CreateTexture2D();
		texture.Name = name;
		atlas.PackedSpritesP.Add(sprite);
		AccessPairBase<AssetPair<GUID, long>, ISpriteAtlasData> renderData = atlas.RenderDataMap.AddNew();
		renderData.Key.Key.CopyValues(sprite.RenderDataKey!.Key);
		renderData.Key.Value = sprite.RenderDataKey.Value;
		renderData.Value.Texture.SetAsset(collection, texture);
	}

	private static GameData CreateGame(out ProcessedAssetCollection collection, AssetFormat format = AssetFormat.Editor, UnityVersion? version = null)
	{
		UnityVersion gameVersion = version ?? UnityVersion.V_2022;
		collection = AssetCreator.CreateCollection(gameVersion);
		if (format == AssetFormat.Release)
		{
			collection.SetLayout(gameVersion, IO.Files.BuildTarget.StandaloneWin64Player, IO.Files.SerializedFiles.TransferInstructionFlags.SerializeGameRelease);
		}
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
	}

	private static string GetSkipped(GameData gameData)
	{
		return string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => item.ToString()));
	}

	/// <summary>
	/// Whether the assets look like those of a game or like those of the editor.
	/// </summary>
	private enum AssetFormat
	{
		Editor,
		Release,
	}

	private sealed class ScriptedProcessor(Action<GameData> action) : IAssetProcessor
	{
		public void Process(GameData gameData) => action(gameData);
	}
}
