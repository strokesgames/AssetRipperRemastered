using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.Export.Tests.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

internal class TextureReaderTests
{
	private const ushort Red = 0xF800;
	private const ushort Blue = 0x001F;

	[Test]
	[Arguments(16384, 1024, 11, true)]
	[Arguments(1024, 1024, 11, true)]
	[Arguments(512, 512, 10, false)]
	[Arguments(64, 64, 7, false)]
	public async Task TheBlocksOfTheGameAreSentAsTheyAre(int size, int expectedSize, int expectedLevels, bool isBest)
	{
		byte[] data = TextureTestGame.CreateNoise(699064);
		ITexture2D texture = new TextureTestGame().CreateStreamedTexture(TextureFormat.DXT1, 1024, 1024, 11, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), size);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((1, expectedSize, expectedSize, expectedLevels, isBest));
			// The wanted level and the smaller ones are at the end of the data.
			await Assert.That(section.Data.AsSpan().SequenceEqual(data.AsSpan(data.Length - section.Data.Length))).IsTrue();
			await Assert.That(section.Data[^8..]).IsEquivalentTo(data[^8..], CollectionOrdering.Matching);
		}
	}

	[Test]
	[Arguments(TextureFormat.DXT1, BlockFormats.S3tc, 1)]
	[Arguments(TextureFormat.DXT5, BlockFormats.S3tc, 2)]
	[Arguments(TextureFormat.BC7, BlockFormats.Bptc, 3)]
	[Arguments(TextureFormat.BC6H, BlockFormats.Bptc, 4)]
	[Arguments(TextureFormat.BC4, BlockFormats.Rgtc, 5)]
	[Arguments(TextureFormat.BC5, BlockFormats.Rgtc, 6)]
	public async Task WhatTheGraphicsCardCannotReadIsDecoded(TextureFormat format, BlockFormats needed, int code)
	{
		TextureBlock.TryGet(format, out TextureBlock block);
		ViewerTexture texture = new(new TextureTestGame().CreateTexture(format, 4, 4, 1, TextureTestGame.CreateNoise(block.Length)), 0, false);

		using (Assert.Multiple())
		{
			await Assert.That(TextureTestGame.Read(texture, 64, needed).Shape).IsEqualTo((code, 4, 4, 1, true));
			await Assert.That(TextureTestGame.Read(texture, 64, ~needed).Shape).IsEqualTo((7, 4, 4, 1, true));
		}
	}

	[Test]
	public async Task OneLayerOfAnArrayIsSent()
	{
		byte[] data = TextureTestGame.CreateNoise(3 * 40);
		ITexture2DArray texture = new TextureTestGame().CreateStreamedArray(GraphicsFormat.RGB_DXT1_UNorm, 8, 8, 2, 3, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 2, false), 64);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((1, 8, 8, 2, true));
			await Assert.That(section.Data).IsEquivalentTo(data[80..], CollectionOrdering.Matching);
		}
	}

	/// <summary>
	/// The biggest level has to have sides that are multiples of 4. 508 x 460 has them, 254 x 230 has not, and 127 x 115 not either.
	/// </summary>
	[Test]
	[Arguments(512, 1, 508, 460)]
	[Arguments(256, 1, 508, 460)]
	[Arguments(128, 7, 127, 115)]
	public async Task ALevelThatTheGraphicsCardRefusesIsNotTheFirst(int size, int code, int width, int height)
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.DXT1, 508, 460, 9, TextureTestGame.CreateNoise(200000));

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), size);

		await Assert.That((section.Code, section.Width, section.Height)).IsEqualTo((code, width, height));
	}

	[Test]
	public async Task ATextureWithSuchASizeIsDecoded()
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.DXT1, 254, 230, 1, TextureTestGame.CreateNoise(8 * 64 * 58));

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 512);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, 254, 230, 1, true));
			await Assert.That(section.Data.Length).IsEqualTo(254 * 230 * 4);
		}
	}

	[Test]
	public async Task ADecodedPictureHasItsLowestRowFirstAndAllItsLevels()
	{
		// Without compression to four bytes a pixel, but with the red and blue channels in the other order: blue below, red above.
		byte[] data = [255, 0, 0, 255, 255, 0, 0, 255, 0, 0, 255, 255, 0, 0, 255, 255, 1, 2, 3, 4];
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.BGRA32_14, 2, 2, 2, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 64);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, 2, 2, 2, true));
			await Assert.That(section.Data).IsEquivalentTo((byte[])[0, 0, 255, 255, 0, 0, 255, 255, 255, 0, 0, 255, 255, 0, 0, 255, 3, 2, 1, 4], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task PixelsWithoutCompressionAreSentAsTheyAre()
	{
		byte[] data = TextureTestGame.CreateNoise(4 * (8 * 8 + 4 * 4));
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.RGBA32, 8, 8, 2, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 4, BlockFormats.None);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, 4, 4, 1, false));
			await Assert.That(section.Data).IsEquivalentTo(data[256..], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ATextureWithNothingButAlphaIsWhite()
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.Alpha8, 2, 1, 1, [0, 200]);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 64);

		await Assert.That(section.Data).IsEquivalentTo((byte[])[255, 255, 255, 0, 255, 255, 255, 200], CollectionOrdering.Matching);
	}

	/// <summary>
	/// The left half of the texture is red and the right half is blue, so a preview that mixes up rows or columns is seen.
	/// </summary>
	[Test]
	[Arguments(16, 16, 16)]
	[Arguments(32, 32, 16)]
	public async Task ABigTextureWithoutLevelsGetsAPreview(int size, int width, int height)
	{
		ITexture2D texture = CreateTwoColors(1024, 512);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), size);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, width, height, 1, false));
			for (int i = 0; i < width * height; i++)
			{
				byte[] expected = i % width < width / 2 ? [255, 0, 0, 255] : [0, 0, 255, 255];
				await Assert.That(section.Data[(4 * i)..(4 * i + 4)]).IsEquivalentTo(expected, CollectionOrdering.Matching).Because($"of pixel {i}");
			}
		}
	}

	/// <summary>
	/// The first one is read in four parts, and the second one row by row, because its rows are far away from each other.
	/// </summary>
	[Test]
	[Arguments(4096, 8192, 32, 64)]
	[Arguments(16384, 2048, 64, 16)]
	public async Task EachRowOfAPreviewIsFromItsPlaceInTheTexture(int width, int height, int expectedWidth, int expectedHeight)
	{
		int columns = width / 4;
		int rows = height / 4;
		byte[] data = new byte[8 * columns * rows];
		for (int row = 0; row < rows; row++)
		{
			// The number of the row in the preview is the green of the row in the texture.
			ReadOnlySpan<byte> block = TextureTestGame.CreateBc1Block((ushort)(row * expectedHeight / rows << 5));
			for (int column = 0; column < columns; column++)
			{
				block.CopyTo(data.AsSpan(8 * (row * columns + column)));
			}
		}
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.DXT1, width, height, 1, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 64);

		int[] greens = Enumerable.Range(0, expectedHeight).Select(y => (int)Math.Round(section.Data[4 * (y * expectedWidth + y % expectedWidth) + 1] * 63 / 255.0)).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, expectedWidth, expectedHeight, 1, false));
			await Assert.That(greens).IsEquivalentTo(Enumerable.Range(0, expectedHeight), CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ThePreviewOfPixelsIsTheirAverage()
	{
		// Each square of 2 x 2 pixels has two black and two white ones.
		byte[] data = new byte[4 * 32 * 32];
		for (int i = 0; i < 32 * 32; i++)
		{
			data.AsSpan(4 * i, 4).Fill(i % 2 == 0 ? (byte)0 : (byte)200);
		}
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.RGBA32, 32, 32, 1, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 16);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, 16, 16, 1, false));
			await Assert.That(section.Data.All(value => value == 100)).IsTrue();
		}
	}

	[Test]
	[Arguments(TextureFormat.RGBA32, 64, 1, 8, 1)]
	[Arguments(TextureFormat.RGBA32, 1, 64, 1, 8)]
	[Arguments(TextureFormat.RGBA32, 90, 50, 7, 7)]
	[Arguments(TextureFormat.DXT5, 256, 4, 8, 4)]
	public async Task AThinTextureGetsAPreviewToo(TextureFormat format, int width, int height, int expectedWidth, int expectedHeight)
	{
		TextureBlock.TryGet(format, out TextureBlock block);
		ITexture2D texture = new TextureTestGame().CreateTexture(format, width, height, 1, TextureTestGame.CreateNoise(block.GetLength(width, height)));

		await Assert.That(TextureTestGame.Read(new ViewerTexture(texture, 0, false), 8).Shape).IsEqualTo((7, expectedWidth, expectedHeight, 1, false));
	}

	/// <summary>
	/// A ramp has one row for each of its colors. Their average is in none of them.
	/// </summary>
	[Test]
	[Arguments(TextureFormat.RGBA32)]
	[Arguments(TextureFormat.DXT1)]
	public async Task ThePreviewOfARampKeepsItsRows(TextureFormat format)
	{
		const int Width = 512;
		bool isPlain = format is TextureFormat.RGBA32;
		byte[] red = isPlain ? [255, 0, 0, 255] : TextureTestGame.CreateBc1Block(Red);
		byte[] blue = isPlain ? [0, 0, 255, 255] : TextureTestGame.CreateBc1Block(Blue);
		int columns = isPlain ? Width : Width / 4;
		byte[] data = [.. Enumerable.Repeat(red, columns).SelectMany(block => block), .. Enumerable.Repeat(blue, columns).SelectMany(block => block)];
		int height = isPlain ? 2 : 8;
		ITexture2D texture = new TextureTestGame().CreateTexture(format, Width, height, 1, data);

		TextureSection section = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 64);

		using (Assert.Multiple())
		{
			await Assert.That(section.Shape).IsEqualTo((7, 64, height, 1, false));
			await Assert.That(Convert.ToHexString(section.Data.AsSpan(0, 4))).IsEqualTo("FF0000FF");
			await Assert.That(Convert.ToHexString(section.Data.AsSpan(section.Data.Length - 4))).IsEqualTo("0000FFFF");
		}
	}

	[Test]
	public async Task TheWholeTextureIsBetterThanAPreviewWithMoreBytes()
	{
		ITexture2D texture = CreateTwoColors(1024, 512);

		using (Assert.Multiple())
		{
			// 1024 x 512 pixels as BC1 are 262,144 bytes. 512 x 256 pixels without compression are 524,288, and 256 x 128 are 131,072.
			await Assert.That(TextureTestGame.Read(new ViewerTexture(texture, 0, false), 512).Shape).IsEqualTo((1, 1024, 512, 1, true));
			await Assert.That(TextureTestGame.Read(new ViewerTexture(texture, 0, false), 256).Shape).IsEqualTo((7, 256, 128, 1, false));
		}
	}

	[Test]
	public async Task ABigBlockIsNotOnePixelOfABigPreview()
	{
		// 24 x 24 pixels are only 2 x 2 blocks, so everything is decoded for a preview with 16 pixels.
		byte[] data = TextureTestGame.CreateNoise(4 * 16);
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.ASTC_RGBA_12x12, 24, 24, 1, data);

		await Assert.That(TextureTestGame.Read(new ViewerTexture(texture, 0, false), 16).Shape).IsEqualTo((7, 12, 12, 1, false));
	}

	[Test]
	public async Task AMissingFileIsAProblemAndNoException()
	{
		TextureTestGame game = new();
		ITexture2D texture = game.CreateTexture(TextureFormat.DXT1, 8, 8, 1, []);
		texture.StreamData_C28!.SetValues("missing.resS", 0, 32);

		TextureSection missing = TextureTestGame.Read(new ViewerTexture(texture, 0, false), 64);
		TextureSection empty = TextureTestGame.Read(new ViewerTexture(game.CreateTexture(TextureFormat.DXT1, 8, 8, 1, []), 0, false), 64);
		TextureSection format = TextureTestGame.Read(new ViewerTexture(game.CreateTexture(TextureFormat.ATF_RGB_JPG, 8, 8, 1, [1]), 0, false), 64);
		TextureSection cubes = TextureTestGame.Read(new ViewerTexture(game.Collection.CreateCubemapArray(), 0, false), 64);

		using (Assert.Multiple())
		{
			await Assert.That(missing.Problem).IsEqualTo("The DXT1 picture with 8 x 8 pixels cannot be read.");
			await Assert.That(empty.Problem).IsEqualTo("The texture has no image data.");
			await Assert.That(format.Problem).IsEqualTo("The format ATF_RGB_JPG cannot be read.");
			await Assert.That(cubes.Problem).IsEqualTo("The viewer does not show a CubemapArray.");
		}
	}

	[Test]
	public async Task DamagedCrunchedDataIsAProblem()
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.DXT5Crunched, 16384, 16384, 1, TextureTestGame.CreateNoise(100));

		await Assert.That(TextureTestGame.Read(new ViewerTexture(texture, 0, false), 64).Problem).IsEqualTo("The DXT5Crunched data is damaged.");
	}

	[Test]
	public async Task TheInfoNeedsNoImageData()
	{
		TextureTestGame game = new();
		ITexture2D texture = game.CreateTexture(TextureFormat.DXT1, 1024, 512, 11, []);
		texture.StreamData_C28!.SetValues("missing.resS", 0, 349552);
		texture.TextureSettings_C28.WrapU = 1;
		texture.TextureSettings_C28.WrapV = 9;
		texture.TextureSettings_C28.FilterMode = 0;

		ViewerTextureInfo info = TextureReader.GetInfo(new ViewerTexture(texture, 0, false));

		await Assert.That(info).IsEqualTo(new ViewerTextureInfo("Bricks", "DXT1", 1024, 512, 11, 4, 1, 0, true, "color"));
	}

	[Test]
	[Arguments(TextureFormat.BC7, 8, "color")]
	[Arguments(TextureFormat.DXT5, 8, "color")]
	[Arguments(TextureFormat.BC4, 4, "single")]
	[Arguments(TextureFormat.R8, 32, "single")]
	[Arguments(TextureFormat.Alpha8, 32, "color")]
	[Arguments(TextureFormat.ETC2_RGBA8, 32, "color")]
	[Arguments(TextureFormat.BC6H, 8, "hdr")]
	public async Task TheInfoSaysHowThePictureIsSent(TextureFormat format, int bits, string encoding)
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(format, 4, 4, 1, new byte[64]);

		ViewerTextureInfo info = TextureReader.GetInfo(new ViewerTexture(texture, 0, false));

		await Assert.That((info.Bits, info.Encoding)).IsEqualTo((bits, encoding));
	}

	/// <summary>
	/// Somebody switched "sRGB" off for the texture, so the game takes its numbers as light. A Gamma game does that with all of them.
	/// </summary>
	[Test]
	[Arguments(TextureFormat.RGBA32, ColorSpace.Linear, false, "color")]
	[Arguments(TextureFormat.RGBA32, ColorSpace.Gamma, false, "linear")]
	[Arguments(TextureFormat.RGBA32, ColorSpace.Gamma, true, "color")]
	[Arguments(TextureFormat.RGBA4444, ColorSpace.Linear, false, "linear")]
	[Arguments(TextureFormat.RGBA4444, ColorSpace.Linear, true, "color")]
	public async Task TheInfoSaysWhetherThePixelsAreLight(TextureFormat format, ColorSpace space, bool isGammaGame, string encoding)
	{
		TextureTestGame game = new();
		if (isGammaGame)
		{
			HdrTestGame.SetColorSpace(game.Collection, ColorSpace.Gamma);
		}
		ITexture2D texture = game.CreateTexture(format, 4, 4, 1, new byte[64]);
		texture.ColorSpace_C28E = space;

		await Assert.That(TextureReader.GetInfo(new ViewerTexture(texture, 0, false)).Encoding).IsEqualTo(encoding);
	}

	[Test]
	[Arguments(TextureUsageMode.BakedLightmapRGBM, TextureFormat.DXT5, "rgbm")]
	[Arguments(TextureUsageMode.BakedLightmapDoubleLDR, TextureFormat.DXT1, "dldr")]
	[Arguments(TextureUsageMode.BakedLightmapFullHDR, TextureFormat.BC6H, "hdr")]
	public async Task TheInfoSaysHowLightIsPacked(TextureUsageMode usage, TextureFormat format, string encoding)
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(format, 4, 4, 1, new byte[64]);
		texture.LightmapFormat_C28E = usage;

		await Assert.That(TextureReader.GetInfo(new ViewerTexture(texture, 0, true)).Encoding).IsEqualTo(encoding);
	}

	/// <summary>
	/// A BC1 texture without small levels, red on the left and blue on the right.
	/// </summary>
	private static ITexture2D CreateTwoColors(int width, int height)
	{
		int columns = width / 4;
		byte[] red = TextureTestGame.CreateBc1Block(Red);
		byte[] blue = TextureTestGame.CreateBc1Block(Blue);
		byte[] data = new byte[columns * (height / 4) * 8];
		for (int i = 0; i < data.Length / 8; i++)
		{
			(i % columns < columns / 2 ? red : blue).CopyTo(data, 8 * i);
		}
		return new TextureTestGame().CreateStreamedTexture(TextureFormat.DXT1, width, height, 1, data);
	}
}
