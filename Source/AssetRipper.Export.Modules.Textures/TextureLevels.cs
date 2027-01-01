using AssetRipper.Export.UnityProjects.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers.Binary;
using System.Numerics;
using BuildTarget = AssetRipper.IO.Files.BuildTarget;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// The levels of a texture as they are in the data of the game: their size, their place, and a way to read a part of one.
/// </summary>
/// <remarks>
/// Level 0 is the biggest one, and the first row is the lowest one. A level only counts when all its bytes are really there,
/// because the header of a damaged texture can promise anything.
/// </remarks>
public sealed class TextureLevels
{
	/// <summary>
	/// The most pixels that a level can have to be decoded.
	/// </summary>
	public const int MaxDecodedPixels = 64_000_000;

	private const int CrunchHeaderLength = 18;

	private readonly IImageTexture texture;

	/// <summary>
	/// The start of the layer in the data of the texture.
	/// </summary>
	private long start;

	/// <summary>
	/// The data when the stored bytes are not the ones that a decoder needs, after <see cref="TryPrepare"/>.
	/// </summary>
	private byte[]? converted;

	/// <summary>
	/// Whether the data has to be read and changed as a whole before a level can be read. See <see cref="TryPrepare"/>.
	/// </summary>
	private readonly bool needsConversion;

	private TextureLevels(IImageTexture texture, TextureFormat storedFormat, GraphicsFormat graphicsFormat, TextureBlock block, int width, int height, bool needsConversion)
	{
		this.texture = texture;
		this.needsConversion = needsConversion;
		StoredFormat = storedFormat;
		Format = GetFormatWithoutCrunch(storedFormat);
		GraphicsFormat = graphicsFormat;
		Block = block;
		Width = width;
		Height = height;
	}

	/// <summary>
	/// The format in the game.
	/// </summary>
	public TextureFormat StoredFormat { get; }

	/// <summary>
	/// The format of the bytes that <see cref="TryRead"/> gives. It differs from <see cref="StoredFormat"/> for crunched textures.
	/// </summary>
	public TextureFormat Format { get; }

	/// <summary>
	/// The more exact format of a texture array, else <see cref="GraphicsFormat.None"/>.
	/// </summary>
	public GraphicsFormat GraphicsFormat { get; }

	/// <summary>
	/// The smallest part of the data that has pixels of its own.
	/// </summary>
	public TextureBlock Block { get; }

	/// <summary>
	/// The width of level 0.
	/// </summary>
	public int Width { get; }

	/// <summary>
	/// The height of level 0.
	/// </summary>
	public int Height { get; }

	/// <summary>
	/// The number of levels, at least 1.
	/// </summary>
	public int Count { get; private set; }

	/// <summary>
	/// Finds the levels of a texture. This reads no image data.
	/// </summary>
	/// <param name="texture">A 2D texture or a texture array.</param>
	/// <param name="layer">The layer of a texture array, else 0.</param>
	/// <param name="levels">The levels.</param>
	/// <param name="problem">For a person: why there are none.</param>
	/// <returns>False when nothing can be read.</returns>
	public static bool TryCreate(IImageTexture texture, int layer, [NotNullWhen(true)] out TextureLevels? levels, [NotNullWhen(false)] out string? problem)
	{
		lock (texture)
		{
			levels = null;
			problem = texture switch
			{
				ITexture2D texture2D => TryCreate(texture2D, out levels),
				ITexture2DArray array => TryCreate(array, layer, out levels),
				_ => $"The viewer does not show a {texture.ClassName}.",
			};
			return levels is not null;
		}
	}

	private static string? TryCreate(ITexture2D texture, out TextureLevels? levels)
	{
		levels = null;
		TextureFormat format = texture.Format_C28E;
		if (!TextureBlock.TryGet(GetFormatWithoutCrunch(format), out TextureBlock block))
		{
			return $"The format {format} cannot be read.";
		}
		if (texture.Width_C28 <= 0 || texture.Height_C28 <= 0)
		{
			return "The texture has no size.";
		}

		bool isSwizzled = texture is { PlatformBlob_C28.Length: >= 12, Collection.Platform: BuildTarget.Switch };
		bool needsConversion = format.IsCrunched() || isSwizzled || texture.Collection.Platform is BuildTarget.Xbox360;
		TextureLevels result = new(texture, format, GraphicsFormat.None, block, texture.Width_C28, texture.Height_C28, needsConversion);
		// Only the first level of a swizzled texture gets its rows back in order.
		int count = isSwizzled ? 1 : texture.Has_MipCount_C28() ? texture.MipCount_C28 : texture.MipMap_C28 ? int.MaxValue : 1;
		long length = GetDataLength(texture);
		if (length == 0)
		{
			return "The texture has no image data.";
		}

		// How much is behind crunched data is only known after it was read.
		result.Count = result.LimitCount(count, format.IsCrunched() ? long.MaxValue : length);
		if (result.Count == 0)
		{
			return result.DescribeMissingData(length);
		}

		levels = result;
		return null;
	}

	private static string? TryCreate(ITexture2DArray texture, int layer, out TextureLevels? levels)
	{
		levels = null;
		if (!TryGetFormat(texture, out TextureFormat format, out GraphicsFormat graphicsFormat) || !TextureBlock.TryGet(format, out TextureBlock block))
		{
			return $"The format {(GraphicsFormat)texture.Format} cannot be read.";
		}
		if (texture.Width <= 0 || texture.Height <= 0)
		{
			return "The texture has no size.";
		}
		if (layer < 0 || layer >= texture.Depth)
		{
			return $"The texture has no layer {layer}.";
		}

		TextureLevels result = new(texture, format, graphicsFormat, block, texture.Width, texture.Height, false);
		long dataLength = GetDataLength(texture);
		long promisedLength = texture.DataSize;
		long layerLength = promisedLength > 0 && promisedLength % texture.Depth == 0
			? promisedLength / texture.Depth
			: result.GetStart(result.LimitCount(texture.MipCount, long.MaxValue));
		result.start = layerLength * layer;
		long length = long.Min(layerLength, dataLength - result.start);
		result.Count = result.LimitCount(texture.MipCount, length);
		if (result.Count == 0)
		{
			return result.DescribeMissingData(long.Max(length, 0));
		}

		levels = result;
		return null;
	}

	/// <summary>
	/// Reads and converts the whole data of a texture that is not stored the way a decoder needs it. Does nothing for the others.
	/// </summary>
	/// <remarks>
	/// This is for crunched textures and for some consoles. <see cref="Count"/> can be smaller afterwards.
	/// </remarks>
	/// <param name="problem">For a person: why it did not work.</param>
	/// <returns>False when nothing can be read.</returns>
	public bool TryPrepare([NotNullWhen(false)] out string? problem)
	{
		problem = null;
		if (!needsConversion || converted is not null)
		{
			return true;
		}

		ITexture2D texture2D = (ITexture2D)texture;
		byte[] data;
		lock (texture)
		{
			data = texture2D.GetImageData();
		}

		if (StoredFormat.IsCrunched())
		{
			if (!HasExpectedCrunchHeader(data) || !CrunchHandler.DecompressCrunch(StoredFormat, texture.Collection.Version, data, out byte[]? decompressed))
			{
				problem = $"The {StoredFormat} data is damaged.";
				return false;
			}
			data = decompressed;
		}

		int count = LimitCount(Count, data.Length);
		if (count == 0)
		{
			problem = DescribeMissingData(data.Length);
			return false;
		}

		Count = count;
		converted = data;
		return true;
	}

	/// <summary>
	/// The width of a level in pixels.
	/// </summary>
	public int GetWidth(int level)
	{
		return int.Max(1, Width >> level);
	}

	/// <summary>
	/// The height of a level in pixels.
	/// </summary>
	public int GetHeight(int level)
	{
		return int.Max(1, Height >> level);
	}

	/// <summary>
	/// The number of pixels of a level.
	/// </summary>
	public long GetPixelCount(int level)
	{
		return (long)GetWidth(level) * GetHeight(level);
	}

	/// <summary>
	/// The number of bytes of a level.
	/// </summary>
	public long GetLength(int level)
	{
		return Block.GetLength(GetWidth(level), GetHeight(level));
	}

	/// <summary>
	/// The number of bytes in front of a level, so for <see cref="Count"/> the bytes of all levels.
	/// </summary>
	public long GetStart(int level)
	{
		long result = 0;
		for (int i = 0; i < level; i++)
		{
			result += GetLength(i);
		}
		return result;
	}

	/// <summary>
	/// Reads a part of the data. It can go on into the next levels, because they follow without a gap.
	/// </summary>
	/// <param name="level">The level.</param>
	/// <param name="offset">The first byte, from the start of the level.</param>
	/// <param name="destination">Gets the bytes.</param>
	/// <returns>False when the bytes are not there.</returns>
	public bool TryRead(int level, long offset, Span<byte> destination)
	{
		long first = start + GetStart(level) + offset;
		if (needsConversion)
		{
			return converted is not null && TryCopy(converted, first, destination);
		}

		// An export moves the data into the asset while it writes it, and puts it back afterwards. So the place is looked up
		// again for every read, and the lock is the one that the export holds meanwhile.
		lock (texture)
		{
			byte[] data = texture.ImageData_C189;
			return data.Length > 0
				? TryCopy(data, first, destination)
				: texture.Has_StreamData_C189() && texture.StreamData_C189.TryReadRange(texture.Collection, first, destination);
		}
	}

	private static bool TryCopy(byte[] data, long first, Span<byte> destination)
	{
		if (first < 0 || first > data.Length - destination.Length)
		{
			return false;
		}
		data.AsSpan((int)first, destination.Length).CopyTo(destination);
		return true;
	}

	/// <summary>
	/// The number of levels that are completely in the data.
	/// </summary>
	private int LimitCount(int promisedCount, long dataLength)
	{
		int maximum = int.Min(int.Max(promisedCount, 1), BitOperations.Log2((uint)int.Max(Width, Height)) + 1);
		int count = 0;
		long end = 0;
		while (count < maximum)
		{
			end += GetLength(count);
			if (end > dataLength)
			{
				break;
			}
			count++;
		}
		return count;
	}

	private string DescribeMissingData(long length)
	{
		return $"A {StoredFormat} picture with {Width} x {Height} pixels needs {GetLength(0)} bytes, but there are {length}.";
	}

	/// <summary>
	/// Crunched data says for itself how big the picture is, and the decompressor takes that much memory without a question.
	/// </summary>
	private bool HasExpectedCrunchHeader(ReadOnlySpan<byte> data)
	{
		return data.Length > CrunchHeaderLength
			&& BinaryPrimitives.ReadUInt16BigEndian(data[12..]) == Width
			&& BinaryPrimitives.ReadUInt16BigEndian(data[14..]) == Height
			&& GetPixelCount(0) <= MaxDecodedPixels;
	}

	private static long GetDataLength(IImageTexture texture)
	{
		byte[] data = texture.ImageData_C189;
		if (data.Length > 0)
		{
			return data.Length;
		}
		return texture.Has_StreamData_C189() && texture.StreamData_C189.IsSet() ? texture.StreamData_C189.Size : 0;
	}

	private static TextureFormat GetFormatWithoutCrunch(TextureFormat format)
	{
		return format switch
		{
			TextureFormat.DXT1Crunched => TextureFormat.DXT1,
			TextureFormat.DXT5Crunched => TextureFormat.DXT5,
			TextureFormat.ETC_RGB4Crunched => TextureFormat.ETC_RGB4,
			TextureFormat.ETC2_RGBA8Crunched => TextureFormat.ETC2_RGBA8,
			_ => format,
		};
	}

	private static bool TryGetFormat(ITexture2DArray texture, out TextureFormat format, out GraphicsFormat graphicsFormat)
	{
		// Texture arrays use the numbers of GraphicsFormat since Unity 2019.
		if (texture.Collection.Version.LessThan(2019))
		{
			format = (TextureFormat)texture.Format;
			graphicsFormat = GraphicsFormat.None;
			return true;
		}

		graphicsFormat = (GraphicsFormat)texture.Format;
		if (graphicsFormat is GraphicsFormat.R16G16B16_SFloat or GraphicsFormat.R32G32B32_SFloat or GraphicsFormat.A32R32G32B32_SFloat)
		{
			// These have no texture format with pixels of the same size.
			format = default;
			return false;
		}
		if (graphicsFormat.ToUncompressedHdrTextureFormat() is { } hdrFormat)
		{
			format = hdrFormat;
			return true;
		}

		try
		{
			format = graphicsFormat.ToTextureFormat();
			return true;
		}
		catch (Exception exception) when (exception is NotSupportedException or NotImplementedException or ArgumentOutOfRangeException)
		{
			format = default;
			return false;
		}
	}
}
