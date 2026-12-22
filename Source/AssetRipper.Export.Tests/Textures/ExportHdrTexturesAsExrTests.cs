using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// The setting that exports HDR textures as EXR files, and nothing else.
/// </summary>
internal class ExportHdrTexturesAsExrTests
{
	private static readonly byte[] Sky = HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0);

	[Test]
	public async Task SettingIsOffByDefault()
	{
		await Assert.That(new ExportSettings().ExportHdrTexturesAsExr).IsFalse();
	}

	[Test]
	[Arguments(false, false, "Sky.tga")]
	[Arguments(true, false, "Sky.exr")]
	[Arguments(false, true, "Sky.tga")]
	[Arguments(true, true, "Sky.exr")]
	public async Task OnlyHdrTexturesBecomeExr(bool exportAsExr, bool primaryContent, string expected)
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.ExportHdrTexturesAsExr = exportAsExr;
		game.AddTexture("Sky", TextureFormat.BC6H, Sky);
		game.AddTexture("Wall", TextureFormat.RGBA32, new byte[64]);
		game.AddTexture("Height", TextureFormat.R16, new byte[32]);

		ExportedProject project = primaryContent ? game.ExportPrimaryContent() : game.ExportProject();

		await Assert.That(project.FindNames("Sky")).IsEquivalentTo([expected]);
		await Assert.That(project.FindNames("Wall")).IsEquivalentTo(["Wall.tga"]);
		await Assert.That(project.FindNames("Height")).IsEquivalentTo(["Height.tga"]);
		if (exportAsExr)
		{
			await Assert.That(new ExrImage(project.ReadBytes("Sky.exr"))[0, 0].R).IsEqualTo(HdrTestGame.DecodeBc6h(HdrTestGame.Bright));
		}
	}

	[Test]
	[Arguments(false, "Array.tga")]
	[Arguments(true, "Array.exr")]
	public async Task TextureArraysFollowTheSetting(bool exportAsExr, string expected)
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.ExportHdrTexturesAsExr = exportAsExr;
		game.AddTextureArray("Array", GraphicsFormat.RGB_BC6H_UFloat, Sky, Sky);

		await Assert.That(game.ExportProject().FindNames("Array")).IsEquivalentTo([expected]);
	}

	/// <summary>
	/// The original file extension is only replaced if the format cannot hold values above 1.
	/// </summary>
	[Test]
	[Arguments("hdr", true, "Sky.hdr")]
	[Arguments("exr", true, "Sky.exr")]
	[Arguments("psd", true, "Sky.exr")]
	[Arguments("jpg", true, "Sky.exr")]
	[Arguments("jpg", false, "Sky.jpg")]
	public async Task OriginalExtensionIsKeptIfItHoldsHdr(string extension, bool exportAsExr, string expected)
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.ExportHdrTexturesAsExr = exportAsExr;
		ITexture2D texture = game.AddTexture("Sky", TextureFormat.BC6H, Sky);
		texture.OriginalExtension = extension;

		await Assert.That(game.ExportProject().FindNames("Sky")).IsEquivalentTo([expected]);
	}

	/// <summary>
	/// Lightmaps have a file format setting of their own, and the native Unity format keeps every value already.
	/// </summary>
	[Test]
	[Arguments(LightmapTextureExportFormat.Exr, false, "Bright.exr", "Packed.exr")]
	[Arguments(LightmapTextureExportFormat.Image, true, "Bright.exr", "Packed.tga")]
	[Arguments(LightmapTextureExportFormat.Image, false, "Bright.tga", "Packed.tga")]
	[Arguments(LightmapTextureExportFormat.Yaml, true, "Bright.texture2D", "Packed.texture2D")]
	public async Task LightmapsFollowTheirOwnFormat(LightmapTextureExportFormat lightmapFormat, bool exportAsExr, string expectedHdr, string expectedPacked)
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.LightmapTextureExportFormat = lightmapFormat;
		game.Settings.ExportSettings.ExportHdrTexturesAsExr = exportAsExr;
		game.SetLightmap(game.AddTexture("Bright", TextureFormat.BC6H, Sky), TextureUsageMode.BakedLightmapFullHDR);
		game.SetLightmap(game.AddTexture("Packed", TextureFormat.RGBA32, new byte[64]), TextureUsageMode.BakedLightmapRGBM);

		ExportedProject project = game.ExportProject();

		await Assert.That(project.FindNames("Bright")).IsEquivalentTo([expectedHdr]);
		await Assert.That(project.FindNames("Packed")).IsEquivalentTo([expectedPacked]);
	}
}
