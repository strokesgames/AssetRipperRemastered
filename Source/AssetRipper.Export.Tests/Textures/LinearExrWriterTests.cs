using AssetRipper.Export.Modules.Textures;
using AssetRipper.TextureDecoder.Rgb;
using AssetRipper.TextureDecoder.Rgb.Formats;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// A bitmap with floating point channels saves its exact values to an EXR file.
/// </summary>
internal class LinearExrWriterTests
{
	[Test]
	public async Task HalfValuesAreExact()
	{
		// The heights end inside, at and after a block of 16 rows.
		foreach (int height in new[] { 1, 15, 16, 17, 40 })
		{
			DirectBitmap<ColorRGB<Half>, Half> bitmap = new(5, height);
			for (int i = 0; i < bitmap.Pixels.Length; i++)
			{
				bitmap.Pixels[i] = new((Half)(i * 0.25f), (Half)(65504f - i), (Half)(i * -0.5f));
			}

			ExrImage image = Save(bitmap);

			await Assert.That((image.Width, image.Height, image.ChannelNames, image.IsHalf)).IsEqualTo((5, height, "BGR", true));
			await Assert.That(CountDifferences(image, bitmap)).IsEqualTo(0).Because($"the image has {height} rows");
		}
	}

	/// <summary>
	/// Random bits do not get smaller, so the blocks are stored without compression.
	/// </summary>
	[Test]
	public async Task FloatValuesAreExact()
	{
		DirectBitmap<ColorRGBA<float>, float> bitmap = new(7, 33);
		Random random = new(1);
		for (int i = 0; i < bitmap.Pixels.Length; i++)
		{
			bitmap.Pixels[i] = new(random.NextSingle() * 1000, -random.NextSingle(), random.NextSingle() * 1e-9f, random.NextSingle());
		}

		ExrImage image = Save(bitmap);

		await Assert.That((image.ChannelNames, image.IsHalf)).IsEqualTo(("ABGR", false));
		await Assert.That(CountDifferences(image, bitmap)).IsEqualTo(0);
	}

	/// <summary>
	/// The colors keep their values next to alpha, and an alpha channel that is 1 everywhere is not written.
	/// </summary>
	[Test]
	[Arguments(0.5f, "ABGR")]
	[Arguments(0f, "ABGR")]
	[Arguments(1f, "BGR")]
	public async Task ColorsAreNotMultipliedByAlpha(float alpha, string channelNames)
	{
		DirectBitmap<ColorRGBA<float>, float> bitmap = new(2, 1);
		bitmap.Pixels[0] = new(4, 2, 0.5f, alpha);
		bitmap.Pixels[1] = new(1, 1, 1, 1);

		ExrImage image = Save(bitmap);

		await Assert.That(image.ChannelNames).IsEqualTo(channelNames);
		await Assert.That(image[0, 0]).IsEqualTo((4f, 2f, 0.5f));
		if (alpha != 1)
		{
			await Assert.That(image.GetAlpha(0, 0)).IsEqualTo(alpha);
		}
	}

	[Test]
	public async Task MissingChannelsAreZero()
	{
		DirectBitmap<ColorR<float>, float> bitmap = new(1, 1);
		bitmap.Pixels[0] = new(12.5f);

		ExrImage image = Save(bitmap);

		await Assert.That(image.ChannelNames).IsEqualTo("BGR");
		await Assert.That(image[0, 0]).IsEqualTo((12.5f, 0f, 0f));
	}

	[Test]
	public async Task StreamStaysOpen()
	{
		DirectBitmap<ColorR<float>, float> bitmap = new(1, 1);
		using MemoryStream stream = new();

		bitmap.SaveAsExr(stream);

		await Assert.That(stream.CanWrite).IsTrue();
	}

	private static ExrImage Save(DirectBitmap bitmap)
	{
		using MemoryStream stream = new();
		bitmap.SaveAsExr(stream);
		return new ExrImage(stream.ToArray());
	}

	private static int CountDifferences<TColor, TChannel>(ExrImage image, DirectBitmap<TColor, TChannel> bitmap)
		where TChannel : unmanaged
		where TColor : unmanaged, IColor<TChannel>
	{
		int differences = 0;
		for (int i = 0; i < bitmap.Pixels.Length; i++)
		{
			TColor pixel = bitmap.Pixels[i];
			(int x, int y) = (i % bitmap.Width, i / bitmap.Width);
			(float, float, float) expected = (ToSingle(pixel.R), ToSingle(pixel.G), ToSingle(pixel.B));
			bool sameAlpha = !TColor.HasAlphaChannel || image.GetAlpha(x, y) == ToSingle(pixel.A);
			differences += image[x, y] == expected && sameAlpha ? 0 : 1;
		}
		return differences;

		static float ToSingle(TChannel value)
		{
			return NumericConversion.Convert<TChannel, float>(value);
		}
	}
}
