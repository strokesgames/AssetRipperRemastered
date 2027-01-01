using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.GUID;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using System.Drawing;
using System.Runtime.InteropServices;
using BuildTarget = AssetRipper.IO.Files.BuildTarget;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// A small in-memory game with sprite atlases, stored the way a player build stores them.
/// </summary>
internal sealed class AtlasTestGame
{
	/// <summary>
	/// An atlas has no list of its sprites, but a copy of their data.
	/// </summary>
	public static UnityVersion InstanceDataVersion { get; } = UnityVersion.Parse("6000.6.0f1");

	/// <summary>
	/// The last version whose atlases list their sprites.
	/// </summary>
	public static UnityVersion SpriteListVersion { get; } = UnityVersion.Parse("6000.5.3f1");

	/// <summary>
	/// The index buffer of a quad.
	/// </summary>
	private static readonly byte[] QuadIndices = [0, 0, 1, 0, 2, 0, 2, 0, 3, 0, 0, 0];

	/// <summary>
	/// The corners of the packed part of the sprite, relative to its pivot.
	/// </summary>
	private static readonly float[] QuadCorners = [-0.12f, -0.34f, 0, -0.12f, -0.14f, 0, 0.48f, -0.14f, 0, 0.48f, -0.34f, 0];

	private const int VertexChannelCount = 14;

	private uint nextKey = 1;

	public AtlasTestGame(UnityVersion version)
	{
		Collection = new GameBundle().AddNewProcessedCollection("sharedassets0.assets", version);
		Collection.SetLayout(version, BuildTarget.StandaloneWin64Player, TransferInstructionFlags.SerializeGameRelease);
	}

	public ProcessedAssetCollection Collection { get; }

	public GameData Data => new((GameBundle)Collection.Bundle, Collection.Version, new BaseManager((s) => { }), null);

	public IEnumerable<ISprite> Sprites => Collection.Bundle.FetchAssets().OfType<ISprite>();

	/// <summary>
	/// Adds the texture of an atlas.
	/// </summary>
	public ITexture2D AddTexture(string name, int width, int height)
	{
		ITexture2D texture = Collection.CreateTexture2D();
		texture.Name = name;
		texture.Width_C28 = width;
		texture.Height_C28 = height;
		texture.Format_C28E = TextureFormat.Alpha8;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = 1;
		texture.Dimension_C28 = 2;
		texture.ImageData_C28 = new byte[width * height];
		texture.CompleteImageSize_C28_UInt32 = (uint)(width * height);
		return texture;
	}

	public ISpriteAtlas AddAtlas(string name, bool isVariant = false)
	{
		ISpriteAtlas atlas = Collection.CreateSpriteAtlas();
		atlas.Name = name;
		atlas.Tag = name;
		atlas.IsVariant = isVariant;
		return atlas;
	}

	/// <summary>
	/// A new key that names a sprite in the render data map of its atlases.
	/// </summary>
	public AssetPair<GUID, long> CreateKey()
	{
		AssetPair<GUID, long> key = new();
		key.Key.SetValues(nextKey++, 2, 3, 4);
		key.Value = 21300000;
		return key;
	}

	/// <summary>
	/// Adds a sprite of 40 by 20 pixels that is in the build itself, packed in an atlas or without a texture.
	/// </summary>
	public ISprite AddSprite(string name, AssetPair<GUID, long> key, ISpriteAtlas? atlas)
	{
		ISprite sprite = Collection.CreateSprite();
		sprite.Name = name;
		sprite.Rect.CopyValues(new RectangleF(0, 0, 40, 20));
		sprite.Pivot!.SetValues(0.25f, 1);
		sprite.Border!.SetValues(4, 5, 6, 7);
		sprite.PixelsToUnits = 50;
		sprite.RenderDataKey!.Key.CopyValues(key.Key);
		sprite.RenderDataKey.Value = key.Value;
		sprite.SpriteAtlasP = atlas;
		return sprite;
	}

	/// <summary>
	/// Adds the entry of a sprite of 40 by 20 pixels to an atlas. The atlas has the 30 by 10 pixels right above the lower left
	/// corner of the sprite, 4 and 3 pixels away from it.
	/// </summary>
	public ISpriteAtlasData Pack(ISpriteAtlas atlas, AssetPair<GUID, long> key, string name, ITexture2D texture, float x, float y)
	{
		(AssetPair<GUID, long> entryKey, ISpriteAtlasData data) = atlas.RenderDataMap.AddNew();
		entryKey.Key.CopyValues(key.Key);
		entryKey.Value = key.Value;
		data.Texture.SetAsset(Collection, texture);
		data.TextureRect.CopyValues(new RectangleF(x, y, 30, 10));
		data.TextureRectOffset.SetValues(4, 3);
		data.UvTransform.SetValues(50, x, 50, y);
		data.DownscaleMultiplier = 1;
		data.SettingsRaw = 1 | (uint)SpritePackingRotation.Rotate180 << 2;
		if (data._002AspriteInstanceData is { } instance)
		{
			instance.SpriteName = name;
			instance.Rect.CopyValues(new RectangleF(0, 0, 40, 20));
			instance.Pivot.SetValues(0.25f, 1);
			instance.Border.SetValues(4, 5, 6, 7);
			instance.PixelsToUnits = 50;
			instance.IndexBuffer = QuadIndices;
			instance.VertexData.VertexCount = 4;
			instance.VertexData.Data = MemoryMarshal.AsBytes<float>(QuadCorners).ToArray();
			for (int i = 0; i < VertexChannelCount; i++)
			{
				// Only the positions, three floats per vertex.
				instance.VertexData.Channels.AddNew().Dimension = (byte)(i == 0 ? 3 : 0);
			}
			SubMesh_2017_3 subMesh = instance.SubMeshes.AddNew();
			subMesh.IndexCount = 6;
			subMesh.VertexCount = 4;
			instance.PhysicsShape.AddNew().AddNew().SetValues(0.5f, 0.25f);
			instance.SpriteBones.AddNew().Length = 8;
			instance.Bindpose.AddNew().E00 = 9;
			instance.BlendShapes.FullWeights.Add(75);
		}
		return data;
	}

	/// <summary>
	/// Runs the processors that prepare sprites for the export.
	/// </summary>
	public void Process(SpriteExportMode mode = SpriteExportMode.Yaml)
	{
		GameData data = Data;
		new PackedSpriteProcessor().Process(data);
		new SharedSpriteProcessor(mode is not SpriteExportMode.Yaml).Process(data);
		new SpriteProcessor().Process(data);
	}

	/// <summary>
	/// Processes and exports the game, with images as TGA files because the first use of the PNG encoder is not thread-safe.
	/// </summary>
	public ExportedProject Export(SpriteExportMode mode)
	{
		new MainAssetProcessor().Process(Data);
		Process(mode);
		return Export(new ExportHandler(CreateSettings(mode)));
	}

	/// <summary>
	/// Like <see cref="Export(SpriteExportMode)"/>, but with every step that the program runs.
	/// </summary>
	public ExportedProject ExportWithEveryStep(SpriteExportMode mode)
	{
		ExportHandler handler = new(CreateSettings(mode));
		handler.Process(Data);
		return Export(handler);
	}

	private ExportedProject Export(ExportHandler handler)
	{
		VirtualFileSystem fileSystem = new();
		handler.Export(Data, "/output", fileSystem);
		return new ExportedProject(fileSystem);
	}

	private static FullConfiguration CreateSettings(SpriteExportMode mode)
	{
		FullConfiguration settings = new();
		settings.ExportSettings.ImageExportFormat = ImageExportFormat.Tga;
		settings.ExportSettings.SpriteExportMode = mode;
		return settings;
	}
}
