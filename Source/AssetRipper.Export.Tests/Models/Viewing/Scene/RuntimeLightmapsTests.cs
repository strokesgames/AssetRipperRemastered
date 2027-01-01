using AssetRipper.Assets;
using AssetRipper.Assets.Cloning;
using AssetRipper.Assets.Generics;
using AssetRipper.Assets.Metadata;
using AssetRipper.Assets.Traversal;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_147;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using System.Text;
using PrimitiveType = AssetRipper.SerializationLogic.PrimitiveType;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// Light maps that a script puts into the scene when the game runs, for example one for the day and one for the night.
/// </summary>
internal class RuntimeLightmapsTests
{
	private const string Folder = "times/Village";

	[Test]
	public async Task TheLightMapOfTheDayIsUsedWhenAScriptNamesItsFolder()
	{
		LightmapGame game = new();
		game.AddResource("times/village/night", 64);
		ITexture2D noon = game.AddResource("times/village/noon", 32);
		game.AddResource("times/harbor/noon", 64);
		game.AddScript(1234, "Village", Folder);

		await Assert.That(game.Find()).IsSameReferenceAs(noon);
	}

	/// <summary>
	/// The fields are read as soon as somebody looks at the script or an export needs it.
	/// </summary>
	[Test]
	public async Task AScriptThatWasReadAlreadySaysTheSame()
	{
		LightmapGame game = new();
		ITexture2D day = game.AddResource("times/village/day", 64);
		SerializableStructure structure = CreateFields(game, Folder);
		game.AddScript().Structure = structure;

		await Assert.That(game.Find()).IsSameReferenceAs(day);
	}

	/// <summary>
	/// A folder in the resources has small letters, and the script has it as somebody typed it.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TheNameOfTheFolderCanHaveAnyLetters(bool wasRead)
	{
		const string OtherFolder = "Zeiten/D\u00d6RFLEIN/\u6751";
		LightmapGame game = new();
		ITexture2D noon = game.AddResource("zeiten/d\u00f6rflein/\u6751/noon", 64);
		if (wasRead)
		{
			SerializableStructure structure = CreateFields(game, OtherFolder);
			game.AddScript().Structure = structure;
		}
		else
		{
			game.AddScript(OtherFolder);
		}

		await Assert.That(game.Find()).IsSameReferenceAs(noon);
	}

	/// <summary>
	/// A scene that looks the same at all times has a script with the folder, too, but the script prefers its own light map.
	/// </summary>
	[Test]
	[Arguments(false, TextureUsageMode.BakedLightmapFullHDR, false)]
	[Arguments(true, TextureUsageMode.BakedLightmapFullHDR, false)]
	[Arguments(false, TextureUsageMode.Default, true)]
	[Arguments(true, TextureUsageMode.Default, true)]
	public async Task AScriptWithItsOwnLightMapDoesNotUseTheFolder(bool wasRead, TextureUsageMode usage, bool isReplaced)
	{
		LightmapGame game = new();
		ITexture2D noon = game.AddResource("times/village/noon", 64);
		ITexture2D own = game.CreateLightmap("Own", 64);
		own.LightmapFormat_C28E = usage;
		if (wasRead)
		{
			SerializableStructure structure = CreateFields(game, Folder);
			((IPPtr_Object)structure["single"].AsAsset).SetAsset(game.Models.Collection, own);
			game.AddScript().Structure = structure;
		}
		else
		{
			game.AddScript(own, Folder);
		}

		await Assert.That(game.Find()).IsSameReferenceAs(isReplaced ? noon : null);
	}

	[Test]
	public async Task WithoutAScriptTheSceneKeepsItsLightMap()
	{
		LightmapGame game = new();
		game.AddResource("times/village/noon", 64);
		game.AddScript(1234, "Village", "times/village/noon", "times", "times/villages");

		await Assert.That(game.Find()).IsNull();
	}

	[Test]
	public async Task WhatIsNotClearKeepsTheLightMapOfTheScene()
	{
		LightmapGame twoFolders = new();
		twoFolders.AddResource("times/village/noon", 64);
		twoFolders.AddResource("times/harbor/noon", 64);
		twoFolders.AddScript(Folder, "times/harbor");
		LightmapGame unknownNames = new();
		unknownNames.AddResource("times/village/1", 64);
		unknownNames.AddResource("times/village/2", 64);
		unknownNames.AddScript(Folder);
		LightmapGame unused = new();
		unused.AddResource("times/village/noon", 64);
		unused.AddScript(Folder);

		using (Assert.Multiple())
		{
			await Assert.That(twoFolders.Find()).IsNull();
			await Assert.That(unknownNames.Find()).IsNull();
			await Assert.That(RuntimeLightmaps.Replace([null, unused.Baked], unused.Assets)).IsEquivalentTo(new[] { null, unused.Baked }).Because("nothing uses it");
		}
	}

	[Test]
	public async Task OtherPicturesInTheFolderAreNoLight()
	{
		LightmapGame game = new();
		game.AddResource("times/village/noon", 64).LightmapFormat_C28E = TextureUsageMode.Default;
		game.AddScript(Folder);

		await Assert.That(game.Find()).IsNull();
	}

	/// <summary>
	/// The script has one light map for each time, so it can only be for the one that the scene really uses.
	/// </summary>
	[Test]
	[Arguments(0, 1, true)]
	[Arguments(1, 9, true)]
	[Arguments(5, 5, false)]
	[Arguments(2, 8, false)]
	public async Task OnlyTheMainLightMapOfTheSceneIsReplaced(int first, int second, bool isReplaced)
	{
		LightmapGame game = new();
		ITexture2D noon = game.AddResource("times/village/noon", 128);
		game.AddScript(Folder);
		ITexture2D small = game.CreateLightmap("Small", 32);
		game.AddRenderers(1, first);
		game.AddRenderers(2, second);
		game.AddRenderers(ushort.MaxValue, 20);

		IReadOnlyList<ITexture2D?> result = RuntimeLightmaps.Replace([null, small, game.Baked], game.Assets);

		await Assert.That(result.SequenceEqual([null, small, isReplaced ? noon : game.Baked])).IsTrue();
	}

	[Test]
	[Arguments(false, "noon")]
	[Arguments(true, "Baked")]
	public async Task TheViewerShowsItUnlessAScriptCannotBeRead(bool hasDamagedScript, string expected)
	{
		LightmapGame game = new();
		game.AddResource("times/village/noon", 64);
		game.AddScript(Folder);
		game.Models.AddLightmaps(game.Baked);
		game.AddRenderers(0, 1);
		if (hasDamagedScript)
		{
			game.AddScript().Structure = new DamagedStructure();
		}

		SceneDescription description = SceneDescription.Build(game.Models, game.Models.CreateObject("Root"));

		int texture = description.Header.GetProperty("lightmaps")[0].GetInt32();
		await Assert.That(description.Header.GetProperty("textures")[texture].GetProperty("name").GetString()).IsEqualTo(expected);
	}

	/// <summary>
	/// The fields of a script that was read: a text and a reference to nothing.
	/// </summary>
	private static SerializableStructure CreateFields(LightmapGame game, string folder)
	{
		SerializableStructure structure = (SerializableStructure)new TextType().CreateInstance(0, game.Models.Collection.Version);
		structure["folder"].AsString = folder;
		return structure;
	}

	private sealed class LightmapGame
	{
		private readonly IResourceManager resources;

		public LightmapGame()
		{
			resources = Models.Collection.CreateAsset((int)ClassIDType.ResourceManager, ResourceManager.Create);
			Baked = CreateLightmap("Baked", 64);
		}

		public ModelTestGame Models { get; } = new();

		/// <summary>
		/// The light map that is in the scene.
		/// </summary>
		public ITexture2D Baked { get; }

		public IReadOnlyCollection<IUnityObjectBase> Assets => Models.Collection.ToArray();

		/// <summary>
		/// The light map in place of <see cref="Baked"/>, or null when it stays.
		/// </summary>
		public ITexture2D? Find()
		{
			AddRenderers(0, 1);
			ITexture2D? result = RuntimeLightmaps.Replace([Baked], Assets).Single();
			return ReferenceEquals(result, Baked) ? null : result;
		}

		/// <summary>
		/// Adds objects that are lit by a light map.
		/// </summary>
		public void AddRenderers(ushort lightmap, int count)
		{
			for (int i = 0; i < count; i++)
			{
				Models.Collection.CreateMeshRenderer().LightmapIndex_UInt16 = lightmap;
			}
		}

		public ITexture2D CreateLightmap(string name, int size)
		{
			ITexture2D texture = Models.Collection.CreateTexture2D();
			texture.Name = name;
			texture.Width_C28 = size;
			texture.Height_C28 = size;
			texture.LightmapFormat_C28E = TextureUsageMode.BakedLightmapRGBM;
			return texture;
		}

		public ITexture2D AddResource(string path, int size)
		{
			ITexture2D texture = CreateLightmap(path[(path.LastIndexOf('/') + 1)..], size);
			AccessPairBase<Utf8String, IPPtr_Object> pair = resources.Container.AddNew();
			pair.Key = path;
			pair.Value.SetAsset(resources.Collection, texture);
			return texture;
		}

		public IMonoBehaviour AddScript()
		{
			return Models.Collection.CreateMonoBehaviour();
		}

		public void AddScript(params string[] texts)
		{
			AddScript(0, texts);
		}

		/// <summary>
		/// Adds a script that nobody has read yet: a number, a text and a reference.
		/// </summary>
		public void AddScript(ITexture2D texture, string text)
		{
			AddScript(0, [text], Models.Collection.ForceCreatePPtr(texture));
		}

		/// <summary>
		/// Adds a script that nobody has read yet: a number and some texts.
		/// </summary>
		public void AddScript(int number, params string[] texts)
		{
			AddScript(number, texts, default);
		}

		private void AddScript(int number, string[] texts, PPtr<ITexture2D> reference)
		{
			using MemoryStream stream = new();
			using EndianWriter writer = new(stream, Models.Collection.EndianType);
			writer.Write(number);
			foreach (string text in texts)
			{
				byte[] bytes = Encoding.UTF8.GetBytes(text);
				writer.Write(bytes.Length);
				writer.Write(bytes);
				writer.Write(new byte[(4 - bytes.Length % 4) % 4]);
			}
			writer.Write(reference.FileID);
			writer.Write(reference.PathID);
			writer.Flush();
			IMonoBehaviour script = AddScript();
			script.Structure = new UnloadedStructure(script, new BaseManager(static _ => { }), stream.ToArray(), false);
		}
	}

	private sealed class DamagedStructure : UnityAssetBase
	{
		public override void WalkStandard(AssetWalker walker)
		{
			throw new InvalidDataException("The fields are damaged.");
		}

		public override void Reset()
		{
		}

		public override bool? AddToEqualityComparer(IUnityAssetBase other, AssetEqualityComparer comparer)
		{
			return ReferenceEquals(this, other);
		}
	}

	private sealed class TextType : SerializableType
	{
		public TextType() : base(null, PrimitiveType.Complex, "Times")
		{
			Fields = [new(new StringType(), 0, "folder", false), new(SerializablePointerType.Shared, 0, "single", false)];
			MaxDepth = 1;
		}
	}

	private sealed class StringType : SerializableType
	{
		public StringType() : base(null, PrimitiveType.String, "string")
		{
			MaxDepth = 0;
		}
	}
}
