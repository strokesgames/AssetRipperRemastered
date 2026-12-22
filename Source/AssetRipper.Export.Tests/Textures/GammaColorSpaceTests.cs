using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using StbImageNext;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// Unity converts the colors of EXR and HDR files when it imports them into a Gamma project, so the files of such a game are linear.
/// </summary>
internal class GammaColorSpaceTests
{
	/// <summary>
	/// What Unity 2022.3.62f3 and 6000.0.79f1 make of a color in an EXR file when they import it into a Gamma project.
	/// </summary>
	public static IEnumerable<Func<(float InFile, float InGame)>> GetMeasuredColors()
	{
		yield return () => (0, 0);
		yield return () => (0.001f, 0.0129200006f);
		yield return () => (0.0031f, 0.0400520004f);
		yield return () => (0.0032f, 0.0413233414f);
		yield return () => (0.01f, 0.0998527929f);
		yield return () => (0.25f, 0.537098706f);
		yield return () => (0.99f, 0.995591223f);
		yield return () => (1, 1);
		yield return () => (1.01f, 1.00453317f);
		yield return () => (4, 1.87786186f);
		yield return () => (59.9375f, 6.42754078f);
		yield return () => (60000, 148.554901f);
		yield return () => (123980, 206.614075f);
	}

	[Test]
	[MethodDataSource(nameof(GetMeasuredColors))]
	public async Task ImportGivesTheColorsOfTheGameBack(float inFile, float inGame)
	{
		HdrTestGame game = CreateGame(ColorSpace.Gamma);
		game.AddTexture("Sky", TextureFormat.RGBAFloat, HdrTestGame.CreateFloats(inGame, 1, 0, 0.25f));

		ExrImage image = new(game.ExportProject().ReadBytes("Sky.exr"));

		await Assert.That(image[1, 2].R).IsEqualTo(inFile).Within(inFile * 2e-6f);
		await Assert.That((image[1, 2].G, image[1, 2].B)).IsEqualTo((1f, 0f));
		await Assert.That(image.GetAlpha(1, 2)).IsEqualTo(0.25f).Because("alpha has no color space");
	}

	public static IEnumerable<Func<(TextureFormat, byte[])>> GetFormats()
	{
		yield return () => (TextureFormat.BC6H, HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0));
		yield return () => (TextureFormat.ASTC_HDR_4x4, HdrTestGame.CreateAstcHdr(4, 0.5f, 0, 1));
		yield return () => (TextureFormat.RGHalf, HdrTestGame.CreateHalves(4, 0.5f));
		yield return () => (TextureFormat.RGBAHalf, HdrTestGame.CreateHalves(4, 0.5f, 0, 1));
		yield return () => (TextureFormat.RGFloat, HdrTestGame.CreateFloats(4, 0.5f));
		yield return () => (TextureFormat.RGB9e5Float, HdrTestGame.CreateRgb9e5(256, 32, 0, 2));
	}

	[Test]
	[MethodDataSource(nameof(GetFormats))]
	public async Task EveryFormatIsConverted(TextureFormat format, byte[] block)
	{
		HdrTestGame game = CreateGame(ColorSpace.Gamma);
		game.AddTexture("Sky", format, block);

		ExportedProject project = game.ExportProject();
		ExrImage image = new(project.ReadBytes("Sky.exr"));

		await Assert.That(image.ChannelNames).IsEqualTo("BGR");
		await Assert.That(image[1, 2].R).IsBetween(MathF.Pow(3.9f, 2.2f), MathF.Pow(4.1f, 2.2f));
		await Assert.That(image[1, 2].G).IsBetween(0.21f, 0.22f);
		await Assert.That(image[1, 2].B).IsEqualTo(0);
	}

	/// <summary>
	/// Texture arrays are decoded by their graphics format, everything else by its texture format.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TextureArraysAreConverted(bool isCompressed)
	{
		HdrTestGame game = CreateGame(ColorSpace.Gamma);
		if (isCompressed)
		{
			game.AddTextureArray("Array", GraphicsFormat.RGB_BC6H_UFloat, HdrTestGame.CreateBc6h(HdrTestGame.Bright, 0, 0));
		}
		else
		{
			game.AddTextureArray("Array", GraphicsFormat.R16G16B16A16_SFloat, HdrTestGame.CreateHalves(4, 0, 0, 1));
		}

		ExrImage image = new(game.ExportProject().ReadBytes("Array.exr"));

		await Assert.That(image[1, 2].R).IsBetween(MathF.Pow(3.9f, 2.2f), MathF.Pow(4.1f, 2.2f));
	}

	/// <summary>
	/// The brightest half, 65504, is only 154.6 after the import into a Gamma project.
	/// </summary>
	[Test]
	public async Task BrightHalvesDoNotOverflow()
	{
		HdrTestGame game = CreateGame(ColorSpace.Gamma);
		game.AddTexture("Sun", TextureFormat.RGBAHalf, HdrTestGame.CreateHalves(1000, 0, 0, 1));

		ExrImage image = new(game.ExportProject().ReadBytes("Sun.exr"));

		await Assert.That(image.IsHalf).IsFalse();
		await Assert.That(image[1, 2].R).IsEqualTo(3981071.7f).Within(10);
	}

	[Test]
	public async Task RadianceHdrFilesAreConverted()
	{
		HdrTestGame game = CreateGame(ColorSpace.Gamma);
		game.Settings.ExportSettings.ImageExportFormat = ImageExportFormat.Hdr;
		game.AddTexture("Sky", TextureFormat.RGBAFloat, HdrTestGame.CreateFloats(4, 4, 4, 1));

		ImageResultFloat image = ImageResultFloat.FromMemory(game.ExportProject().ReadBytes("Sky.hdr"), ColorComponents.RedGreenBlue);

		// The format has 8 bits for each color and one exponent for all of them.
		await Assert.That(image.Data[0]).IsEqualTo(MathF.Pow(4, 2.2f)).Within(0.13f);
	}

	[Test]
	public async Task PrimaryContentIsConverted()
	{
		HdrTestGame game = CreateGame(ColorSpace.Gamma);
		game.AddTexture("Sky", TextureFormat.RGBAFloat, HdrTestGame.CreateFloats(1.87786186f, 0, 0, 1));

		ExrImage image = new(game.ExportPrimaryContent().ReadBytes("Sky.exr"));

		await Assert.That(image[1, 2].R).IsEqualTo(4).Within(1e-5f);
	}

	[Test]
	public async Task LinearGamesKeepTheirValues()
	{
		HdrTestGame game = CreateGame(ColorSpace.Linear);
		game.AddTexture("Sky", TextureFormat.RGBAHalf, HdrTestGame.CreateHalves(4, 0.5f, -2, 0.25f));

		ExrImage image = new(game.ExportProject().ReadBytes("Sky.exr"));

		await Assert.That(image.IsHalf).IsTrue();
		await Assert.That(image[1, 2]).IsEqualTo((4f, 0.5f, -2f));
	}

	private static HdrTestGame CreateGame(ColorSpace colorSpace)
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.ImageExportFormat = ImageExportFormat.Exr;
		game.SetColorSpace(colorSpace);
		return game;
	}
}
