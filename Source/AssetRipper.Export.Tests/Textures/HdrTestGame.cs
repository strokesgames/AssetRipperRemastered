using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// A small in-memory game whose textures are 4x4 blocks of one color, stored in the formats a player build uses.
/// </summary>
internal sealed class HdrTestGame
{
	public const int BlockSize = 4;

	/// <summary>
	/// A 10-bit BC6H channel that is about 4.
	/// </summary>
	public const int Bright = 561;

	/// <summary>
	/// A 10-bit BC6H channel that is about 0.5.
	/// </summary>
	public const int Dark = 462;

	private readonly ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.Parse("2022.3.62f3"));

	public FullConfiguration Settings { get; } = new();

	public HdrTestGame()
	{
		// See FontTestGame.Export for the reason not to use PNG.
		Settings.ExportSettings.ImageExportFormat = ImageExportFormat.Tga;
		Settings.ExportRootPath = "/output";
	}

	/// <summary>
	/// Add a texture that is one block high, or a block below another for each element of <paramref name="blocks"/>, from the bottom to the top.
	/// </summary>
	public ITexture2D AddTexture(string name, TextureFormat format, params byte[][] blocks)
	{
		ITexture2D texture = collection.CreateTexture2D();
		SetImage(texture, name, format, BlockSize * blocks.Length, 1, blocks);
		return texture;
	}

	/// <summary>
	/// Add a cubemap with a block for each of the six faces.
	/// </summary>
	public ICubemap AddCubemap(string name, TextureFormat format, params byte[][] faces)
	{
		ICubemap cubemap = collection.CreateCubemap();
		SetImage(cubemap, name, format, BlockSize, faces.Length, faces);
		return cubemap;
	}

	/// <summary>
	/// Add a texture array with a block for each element.
	/// </summary>
	public ITexture2DArray AddTextureArray(string name, GraphicsFormat format, params byte[][] layers)
	{
		ITexture2DArray array = collection.CreateTexture2DArray();
		array.Name = name;
		array.Width = BlockSize;
		array.Height = BlockSize;
		array.Depth = layers.Length;
		array.Format = (int)format;
		array.MipCount = 1;
		array.ImageData = layers.SelectMany(layer => layer).ToArray();
		array.DataSize = (uint)array.ImageData.Length;
		return array;
	}

	/// <summary>
	/// Make a texture a baked lightmap of a scene.
	/// </summary>
	public void SetLightmap(ITexture2D texture, TextureUsageMode encoding)
	{
		ILightingDataAsset lightingData = collection.CreateLightingDataAsset();
		lightingData.Name = "LightingData";
		texture.LightmapFormat_C28E = encoding;
		texture.MainAsset = lightingData;
	}

	/// <summary>
	/// Make a cubemap the baked reflection of a scene.
	/// </summary>
	public void SetBakedReflection(ICubemap cubemap)
	{
		collection.CreateLightingDataAsset().BakedReflectionProbeCubemapsP.Add(cubemap);
	}

	/// <summary>
	/// Add PlayerSettings with the color space of the game. Without this call, the game has no PlayerSettings.
	/// </summary>
	public void SetColorSpace(ColorSpace colorSpace)
	{
		SetColorSpace(collection, colorSpace);
	}

	/// <summary>
	/// Add PlayerSettings with the color space of the game to any collection.
	/// </summary>
	public static void SetColorSpace(ProcessedAssetCollection collection, ColorSpace colorSpace)
	{
		TypeTree tree = new();
		tree.Nodes.Add(new("PlayerSettings", "Base", 0, false));
		tree.Nodes.Add(new("int", "m_ActiveColorSpace", 1, false));
		if (!TypeTreeNodeStruct.TryMakeFromTypeTree(tree, out TypeTreeNodeStruct root))
		{
			throw new InvalidOperationException("The type tree of PlayerSettings is not valid.");
		}
		TypeTreeObject playerSettings = collection.CreateAsset(129, (assetInfo) => TypeTreeObject.Create(assetInfo, root, ITypeResolver.Null));
		playerSettings.ReleaseFields["m_ActiveColorSpace"].AsInt32 = (int)colorSpace;
	}

	public ExportedProject ExportProject()
	{
		VirtualFileSystem fileSystem = new();
		new ExportHandler(Settings).Export(Process(), Settings.ExportRootPath, fileSystem);
		return new ExportedProject(fileSystem);
	}

	public ExportedProject ExportPrimaryContent()
	{
		VirtualFileSystem fileSystem = new();
		GameData gameData = Process();
		PrimaryContentExporter.CreateDefault(gameData, Settings).Export(gameData.GameBundle, Settings, fileSystem);
		return new ExportedProject(fileSystem);
	}

	private GameData Process()
	{
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
		new MainAssetProcessor().Process(gameData);
		new SpriteProcessor().Process(gameData);
		return gameData;
	}

	private static void SetImage(ITexture2D texture, string name, TextureFormat format, int height, int imageCount, byte[][] blocks)
	{
		texture.Name = name;
		texture.Width_C28 = BlockSize;
		texture.Height_C28 = height;
		texture.Format_C28E = format;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = imageCount;
		texture.Dimension_C28 = imageCount == 1 ? 2 : 4;
		texture.ImageData_C28 = blocks.SelectMany(block => block).ToArray();
		texture.CompleteImageSize_C28_UInt32 = (uint)(texture.ImageData_C28.Length / imageCount);
	}

	/// <summary>
	/// A BC6H block of one color.
	/// </summary>
	/// <remarks>
	/// Block mode 3 has two colors with 10 bits per channel. With 0 for all pixel indices, every pixel is the first color.
	/// </remarks>
	public static byte[] CreateBc6h(int red, int green, int blue)
	{
		byte[] block = new byte[16];
		BinaryPrimitives.WriteUInt64LittleEndian(block, 3ul | ((ulong)red << 5) | ((ulong)green << 15) | ((ulong)blue << 25));
		return block;
	}

	/// <summary>
	/// The value that the BC6H specification gives a 10-bit color channel.
	/// </summary>
	public static float DecodeBc6h(int channel)
	{
		int unquantized = channel switch
		{
			0 => 0,
			1023 => 0xFFFF,
			_ => ((channel << 16) + 0x8000) >> 10,
		};
		return (float)BitConverter.UInt16BitsToHalf((ushort)(unquantized * 31 >> 6));
	}

	/// <summary>
	/// An ASTC block of one color, stored as halves.
	/// </summary>
	public static byte[] CreateAstcHdr(float red, float green, float blue, float alpha)
	{
		byte[] block = new byte[16];
		block.AsSpan(0, 8).Fill(0xFF);
		block[0] = 0xFC;
		WriteHalves(block.AsSpan(8), red, green, blue, alpha);
		return block;
	}

	/// <summary>
	/// A 4x4 block of the same halves.
	/// </summary>
	public static byte[] CreateHalves(params float[] channels)
	{
		byte[] block = new byte[BlockSize * BlockSize * channels.Length * 2];
		for (int i = 0; i < block.Length; i += channels.Length * 2)
		{
			WriteHalves(block.AsSpan(i), channels);
		}
		return block;
	}

	/// <summary>
	/// A 4x4 block of the same floats.
	/// </summary>
	public static byte[] CreateFloats(params float[] channels)
	{
		byte[] block = new byte[BlockSize * BlockSize * channels.Length * 4];
		for (int i = 0; i < block.Length; i += 4)
		{
			BinaryPrimitives.WriteSingleLittleEndian(block.AsSpan(i), channels[i / 4 % channels.Length]);
		}
		return block;
	}

	/// <summary>
	/// A 4x4 block of the same RGB9e5 color, whose channels are multiples of 1/256 times the scale 2 to the power of <paramref name="exponent"/>.
	/// </summary>
	public static byte[] CreateRgb9e5(uint red, uint green, uint blue, int exponent)
	{
		byte[] block = new byte[BlockSize * BlockSize * 4];
		for (int i = 0; i < block.Length; i += 4)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(i), red | (green << 9) | (blue << 18) | ((uint)(exponent + 16) << 27));
		}
		return block;
	}

	private static void WriteHalves(Span<byte> destination, params ReadOnlySpan<float> channels)
	{
		for (int i = 0; i < channels.Length; i++)
		{
			BinaryPrimitives.WriteHalfLittleEndian(destination[(i * 2)..], (Half)channels[i]);
		}
	}
}
