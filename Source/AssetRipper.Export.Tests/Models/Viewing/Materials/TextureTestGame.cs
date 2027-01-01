using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

/// <summary>
/// Textures in memory or in a second file, and a reader for the sections that are made from them.
/// </summary>
internal sealed class TextureTestGame
{
	private const string ResourceName = "level0.resS";

	/// <summary>
	/// The bytes in front of the streamed data, so that a reader that forgets the offset finds something else.
	/// </summary>
	private const int ResourceStart = 48;

	public TextureTestGame(string version = "2022.3.62f3")
	{
		Collection = AssetCreator.CreateCollection(UnityVersion.Parse(version));
	}

	public ProcessedAssetCollection Collection { get; }

	/// <summary>
	/// Makes a texture whose data is in the texture itself.
	/// </summary>
	public ITexture2D CreateTexture(TextureFormat format, int width, int height, int levels, byte[] data)
	{
		ITexture2D texture = Collection.CreateTexture2D();
		texture.Name = "Bricks";
		texture.Format_C28E = format;
		texture.Width_C28 = width;
		texture.Height_C28 = height;
		texture.MipCount_C28 = levels;
		texture.ImageCount_C28 = 1;
		texture.ColorSpace_C28E = ColorSpace.Linear;
		texture.ImageData_C28 = data;
		return texture;
	}

	/// <summary>
	/// Makes a texture whose data is in another file.
	/// </summary>
	public ITexture2D CreateStreamedTexture(TextureFormat format, int width, int height, int levels, byte[] data)
	{
		ITexture2D texture = CreateTexture(format, width, height, levels, []);
		AddResource(data);
		texture.StreamData_C28!.SetValues(ResourceName, ResourceStart, (uint)data.Length);
		return texture;
	}

	/// <summary>
	/// Makes a texture array whose data is in another file.
	/// </summary>
	public ITexture2DArray CreateStreamedArray(GraphicsFormat format, int width, int height, int levels, int depth, byte[] data)
	{
		ITexture2DArray texture = Collection.CreateTexture2DArray();
		texture.Name = "Atlas";
		texture.Format = (int)format;
		texture.Width = width;
		texture.Height = height;
		texture.MipCount = levels;
		texture.Depth = depth;
		texture.DataSize = (uint)data.Length;
		AddResource(data);
		texture.StreamData!.SetValues(ResourceName, ResourceStart, (uint)data.Length);
		return texture;
	}

	private void AddResource(byte[] data)
	{
		byte[] file = [.. Enumerable.Repeat((byte)0xEE, ResourceStart), .. data, .. Enumerable.Repeat((byte)0xEE, ResourceStart)];
		Collection.Bundle.AddResource(new ResourceFile(file, ResourceName, ResourceName));
	}

	/// <summary>
	/// Bytes in which every place looks different from the ones around it.
	/// </summary>
	public static byte[] CreateNoise(long length)
	{
		byte[] data = new byte[length];
		new Random(17).NextBytes(data);
		return data;
	}

	/// <summary>
	/// A BC1 block with one color in all pixels.
	/// </summary>
	/// <param name="color">Red, green and blue with 5, 6 and 5 bits.</param>
	public static byte[] CreateBc1Block(ushort color)
	{
		return [(byte)(color & 0xFF), (byte)(color >> 8), (byte)(color & 0xFF), (byte)(color >> 8), 0, 0, 0, 0];
	}

	/// <summary>
	/// What <see cref="TextureReader.Write"/> makes from a texture.
	/// </summary>
	public static TextureSection Read(ViewerTexture texture, int size, BlockFormats formats = BlockFormats.S3tc | BlockFormats.Rgtc | BlockFormats.Bptc)
	{
		const int Id = 77;
		ArrayBufferWriter<byte> output = new();
		TextureReader.Write(Id, texture, size, formats, output);

		ReadOnlySpan<byte> section = output.WrittenSpan;
		ViewerSection kind = (ViewerSection)ReadInt32(section, 0);
		int length = ReadInt32(section, 1);
		ReadOnlySpan<byte> payload = section.Slice(2 * sizeof(int), length);
		if (ReadInt32(payload, 0) != Id || section.Length != 2 * sizeof(int) + (length + 7) / 8 * 8)
		{
			throw new InvalidDataException("The section is not complete, or it is for another texture.");
		}
		if (kind is ViewerSection.TextureProblem)
		{
			return new TextureSection(0, 0, 0, 0, false, [], Encoding.UTF8.GetString(payload[sizeof(int)..]));
		}

		byte[] data = payload[(8 * sizeof(int))..].ToArray();
		if (kind is not ViewerSection.Texture || ReadInt32(payload, 5) != data.Length)
		{
			throw new InvalidDataException("The length in the section is wrong.");
		}
		return new TextureSection(ReadInt32(payload, 1), ReadInt32(payload, 2), ReadInt32(payload, 3), ReadInt32(payload, 4), ReadInt32(payload, 6) == 1, data, null);
	}

	private static int ReadInt32(ReadOnlySpan<byte> data, int index)
	{
		return BinaryPrimitives.ReadInt32LittleEndian(data[(index * sizeof(int))..]);
	}
}
