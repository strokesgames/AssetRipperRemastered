using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using StbImageNext;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// HDR textures keep their values in EXR and HDR files, whatever the reason for that file format is.
/// </summary>
internal class HdrTextureExportTests
{
	/// <summary>
	/// The rows of a texture are stored from the bottom to the top, those of an EXR file from the top to the bottom.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task Bc6hKeepsItsValues(bool primaryContent)
	{
		HdrTestGame game = CreateGame();
		game.AddTexture("Sky", TextureFormat.BC6H, HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0), HdrTestGame.CreateBc6h(1023, HdrTestGame.Bright, HdrTestGame.Dark));

		ExrImage image = new((primaryContent ? game.ExportPrimaryContent() : game.ExportProject()).ReadBytes("Sky.exr"));

		float bright = HdrTestGame.DecodeBc6h(HdrTestGame.Bright);
		float dark = HdrTestGame.DecodeBc6h(HdrTestGame.Dark);
		await Assert.That(bright).IsBetween(3.9f, 4.1f);
		await Assert.That(dark).IsBetween(0.49f, 0.51f);
		await Assert.That((image.Width, image.Height, image.ChannelNames)).IsEqualTo((4, 8, "BGR"));
		await Assert.That(image[0, 0]).IsEqualTo((65504f, bright, dark));
		await Assert.That(image[3, 3]).IsEqualTo((65504f, bright, dark));
		await Assert.That(image[0, 4]).IsEqualTo((bright, dark, 0f));
		await Assert.That(image[3, 7]).IsEqualTo((bright, dark, 0f));
	}

	public static IEnumerable<Func<(TextureFormat, byte[], string, (float, float, float))>> GetUncompressedFormats()
	{
		yield return () => (TextureFormat.RHalf, HdrTestGame.CreateHalves(4), "BGR", (4, 0, 0));
		yield return () => (TextureFormat.RGHalf, HdrTestGame.CreateHalves(4, -2), "BGR", (4, -2, 0));
		yield return () => (TextureFormat.RGBAHalf, HdrTestGame.CreateHalves(4, -2, 0.5f, 0.25f), "ABGR", (4, -2, 0.5f));
		yield return () => (TextureFormat.RFloat, HdrTestGame.CreateFloats(100000), "BGR", (100000, 0, 0));
		yield return () => (TextureFormat.RGFloat, HdrTestGame.CreateFloats(4, -2), "BGR", (4, -2, 0));
		yield return () => (TextureFormat.RGBAFloat, HdrTestGame.CreateFloats(4, -2, 0.1f, 0), "ABGR", (4, -2, 0.1f));
		yield return () => (TextureFormat.RGB9e5Float, HdrTestGame.CreateRgb9e5(256, 128, 511, 3), "BGR", (8, 4, 15.96875f));
	}

	/// <summary>
	/// Unity gets the original format back, because compression would cut off negative numbers.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(GetUncompressedFormats))]
	public async Task UncompressedFormatsKeepTheirValuesAndFormat(TextureFormat format, byte[] block, string channelNames, (float, float, float) expected)
	{
		HdrTestGame game = CreateGame();
		game.AddTexture("Data", format, block);

		ExportedProject project = game.ExportProject();
		ExrImage image = new(project.ReadBytes("Data.exr"));
		string meta = project.ReadText("Data.exr.meta");

		await Assert.That(image.ChannelNames).IsEqualTo(channelNames);
		await Assert.That(image[1, 2]).IsEqualTo(expected);
		await Assert.That(meta).Contains($"\n    textureFormat: {(int)format}\n    textureCompression: 0\n");
	}

	/// <summary>
	/// An ASTC texture always has alpha, but an opaque one must not make Unity choose a format with alpha.
	/// </summary>
	[Test]
	[Arguments(1f, "BGR")]
	[Arguments(0.5f, "ABGR")]
	public async Task AstcHdrKeepsItsValues(float alpha, string channelNames)
	{
		HdrTestGame game = CreateGame();
		game.AddTexture("Sky", TextureFormat.ASTC_HDR_4x4, HdrTestGame.CreateAstcHdr(4, 0.5f, 1000, alpha));

		ExrImage image = new(game.ExportProject().ReadBytes("Sky.exr"));

		await Assert.That(image.ChannelNames).IsEqualTo(channelNames);
		await Assert.That(image[1, 2]).IsEqualTo((4f, 0.5f, 1000f));
	}

	/// <summary>
	/// The faces of a cubemap are below each other in the order +X, -X, +Y, -Y, +Z, -Z, which Unity recognizes by the shape of the image.
	/// </summary>
	[Test]
	public async Task CubemapFacesAreBelowEachOther()
	{
		HdrTestGame game = CreateGame();
		// The first two rows of each face differ from the last two.
		float[] top = [1, 2, 3, 4, 5, 6];
		game.AddCubemap("Probe", TextureFormat.RGBAHalf, top.Select(value => (byte[])
			[
				.. HdrTestGame.CreateHalves(value, 10, 0, 1).AsSpan(0, 64),
				.. HdrTestGame.CreateHalves(value, 20, 0, 1).AsSpan(0, 64),
			]).ToArray());

		ExportedProject project = game.ExportProject();
		ExrImage image = new(project.ReadBytes("Probe.exr"));
		string meta = project.ReadText("Probe.exr.meta");

		await Assert.That((image.Width, image.Height)).IsEqualTo((4, 24));
		for (int face = 0; face < 6; face++)
		{
			await Assert.That(image[0, face * 4]).IsEqualTo((top[face], 10f, 0f));
			await Assert.That(image[0, face * 4 + 3]).IsEqualTo((top[face], 20f, 0f));
		}
		await Assert.That(meta).Contains($"\n  textureShape: {(int)TextureImporterShape.TextureCube}\n");
		await Assert.That(meta).Contains($"\n  generateCubemap: {(int)TextureImporterGenerateCubemap.FullCubemap}\n");
	}

	[Test]
	[Arguments(GraphicsFormat.RGB_BC6H_UFloat)]
	[Arguments(GraphicsFormat.R16G16B16A16_SFloat)]
	[Arguments(GraphicsFormat.R32G32B32A32_SFloat)]
	[Arguments(GraphicsFormat.RGBA_ASTC4X4_UFloat)]
	[Arguments(GraphicsFormat.E5B9G9R9_UFloatPack32)]
	public async Task TextureArrayKeepsItsValues(GraphicsFormat format)
	{
		HdrTestGame game = CreateGame();
		game.AddTextureArray("Array", format, CreateLayer(format, 0), CreateLayer(format, 1));

		ExrImage image = new(game.ExportProject().ReadBytes("Array.exr"));

		await Assert.That((image.Width, image.Height, image.ChannelNames)).IsEqualTo((4, 8, "BGR"));
		// The array is upside down in the file, like it always was.
		await Assert.That(image[0, 0].R).IsBetween(3.9f, 4.1f);
		await Assert.That(image[0, 7].R).IsBetween(0.49f, 0.51f);

		static byte[] CreateLayer(GraphicsFormat format, int layer)
		{
			return format switch
			{
				GraphicsFormat.RGB_BC6H_UFloat => HdrTestGame.CreateBc6h(layer == 0 ? HdrTestGame.Bright : HdrTestGame.Dark, 0, 0),
				GraphicsFormat.RGBA_ASTC4X4_UFloat => HdrTestGame.CreateAstcHdr(layer == 0 ? 4 : 0.5f, 0, 0, 1),
				GraphicsFormat.R32G32B32A32_SFloat => HdrTestGame.CreateFloats(layer == 0 ? 4 : 0.5f, 0, 0, 1),
				GraphicsFormat.R16G16B16A16_SFloat => HdrTestGame.CreateHalves(layer == 0 ? 4 : 0.5f, 0, 0, 1),
				_ => HdrTestGame.CreateRgb9e5(256, 0, 0, layer == 0 ? 2 : -1),
			};
		}
	}

	/// <summary>
	/// A compressed HDR texture stays compressed. The color space and alpha options must not change its values.
	/// </summary>
	[Test]
	public async Task ImportSettingsKeepTheValues()
	{
		HdrTestGame game = CreateGame();
		ITexture2D texture = game.AddTexture("Sky", TextureFormat.BC6H, HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0));
		texture.ColorSpace_C28E = ColorSpace.Linear;
		ITexture2D wall = game.AddTexture("Wall", TextureFormat.RGBA32, new byte[64]);
		wall.ColorSpace_C28E = ColorSpace.Linear;

		ExportedProject project = game.ExportProject();
		string sky = project.ReadText("Sky.exr.meta");

		using (Assert.Multiple())
		{
			await Assert.That(sky).Contains("\n    sRGBTexture: 0\n");
			await Assert.That(sky).Contains("\n  alphaIsTransparency: 0\n");
			await Assert.That(sky).Contains("\n  textureType: 0\n");
			await Assert.That(sky).Contains("\n    textureFormat: -1\n    textureCompression: 2\n");
			await Assert.That(project.ReadText("Wall.exr.meta")).Contains("\n    sRGBTexture: 1\n");
			await Assert.That(project.ReadText("Wall.exr.meta")).Contains("\n  alphaIsTransparency: 1\n");
		}
	}

	/// <summary>
	/// By default, a texture whose original file was an EXR or HDR file is exported as one.
	/// </summary>
	[Test]
	[Arguments("exr")]
	[Arguments("hdr")]
	public async Task OriginalExtensionKeepsTheValues(string extension)
	{
		HdrTestGame game = new();
		ITexture2D texture = game.AddTexture("Sky", TextureFormat.BC6H, HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0));
		texture.OriginalExtension = extension;

		byte[] file = game.ExportProject().ReadBytes($"Sky.{extension}");

		(float red, float green, _) = extension == "exr" ? new ExrImage(file)[0, 0] : ReadRadianceHdr(file);
		await Assert.That(red).IsBetween(3.9f, 4.1f);
		await Assert.That(green).IsBetween(0.49f, 0.51f);

		static (float, float, float) ReadRadianceHdr(byte[] file)
		{
			ImageResultFloat image = ImageResultFloat.FromMemory(file, ColorComponents.RedGreenBlue);
			return (image.Data[0], image.Data[1], image.Data[2]);
		}
	}

	/// <summary>
	/// Unity stores HDR lightmaps the way the project expects if they have the lightmap type. RGBM lightmaps are 8-bit images.
	/// </summary>
	[Test]
	public async Task HdrLightmapsAreImportedAsLightmaps()
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.LightmapTextureExportFormat = LightmapTextureExportFormat.Exr;
		game.SetLightmap(game.AddTexture("Bright", TextureFormat.BC6H, HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0)), TextureUsageMode.BakedLightmapFullHDR);
		game.SetLightmap(game.AddTexture("Packed", TextureFormat.RGBA32, new byte[64]), TextureUsageMode.BakedLightmapRGBM);

		ExportedProject project = game.ExportProject();

		await Assert.That(new ExrImage(project.ReadBytes("Bright.exr"))[0, 0].R).IsEqualTo(HdrTestGame.DecodeBc6h(HdrTestGame.Bright));
		await Assert.That(project.ReadText("Bright.exr.meta")).Contains("\n  textureType: 6\n");
		await Assert.That(project.ReadText("Packed.exr.meta")).Contains("\n  textureType: 0\n");
	}

	[Test]
	public async Task FormatsWithPackedOrOrdinaryColorsAreNotHdr()
	{
		TextureFormat[] formats = [TextureFormat.DXT5, TextureFormat.BC7, TextureFormat.BC4, TextureFormat.R16, TextureFormat.RGBA64, TextureFormat.ASTC_RGBA_4x4, TextureFormat.ETC2_RGBA8, TextureFormat.RGBA32];
		await Assert.That(formats.Where(format => format.IsHdr())).IsEmpty();

		GraphicsFormat[] graphicsFormats = [GraphicsFormat.RGBA_DXT5_SRGB, GraphicsFormat.RGBA_BC7_UNorm, GraphicsFormat.R16G16B16A16_UNorm, GraphicsFormat.RGBA_ASTC4X4_UNorm, GraphicsFormat.D32_SFloat];
		await Assert.That(graphicsFormats.Where(format => format.IsHdr())).IsEmpty();
	}

	/// <summary>
	/// The web preview shows a PNG file, which gets the same pixels as without a file format.
	/// </summary>
	[Test]
	public async Task OtherImageFormatsAreDecodedLikeBefore()
	{
		ITexture2D texture = new HdrTestGame().AddTexture("Sky", TextureFormat.BC6H, HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0));

		await Assert.That(TextureConverter.TryConvertToBitmap(texture, out DirectBitmap expected)).IsTrue();
		await Assert.That(TextureConverter.TryConvertToBitmap(texture, ImageExportFormat.Png, out DirectBitmap bitmap)).IsTrue();
		await Assert.That(bitmap.GetType()).IsEqualTo(expected.GetType());
		await Assert.That(bitmap.Bits.SequenceEqual(expected.Bits)).IsTrue();
	}

	private static HdrTestGame CreateGame()
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.ImageExportFormat = ImageExportFormat.Exr;
		return game;
	}
}
