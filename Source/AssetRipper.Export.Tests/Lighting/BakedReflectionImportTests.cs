using AssetRipper.Export.Tests.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// An image file has no mipmaps, so Unity makes them again on import. For a reflection, they have to be blurred for rough surfaces.
/// </summary>
internal class BakedReflectionImportTests
{
	private const string Plain = "\n  cubemapConvolution: 0\n  seamlessCubemap: 0\n";
	private const string Blurred = "\n  cubemapConvolution: 1\n  seamlessCubemap: 1\n";

	/// <summary>
	/// Unity makes the blurred mipmaps too bright if the file has 8 bits per channel, so only EXR files get them.
	/// </summary>
	[Test]
	[Arguments(false, "tga", Plain)]
	[Arguments(true, "exr", Blurred)]
	public async Task BakedReflectionsInExrFilesAreBlurredForRoughSurfaces(bool exportAsExr, string extension, string expected)
	{
		HdrTestGame game = new();
		game.Settings.ExportSettings.ExportHdrTexturesAsExr = exportAsExr;
		game.SetBakedReflection(AddCubemap(game, "ReflectionProbe-0"));
		AddCubemap(game, "Sky");

		ExportedProject project = game.ExportProject();

		using (Assert.Multiple())
		{
			await Assert.That(project.ReadText($"ReflectionProbe-0.{extension}.meta")).Contains(expected);
			await Assert.That(project.ReadText($"Sky.{extension}.meta")).Contains(Plain);
		}
	}

	private static ICubemap AddCubemap(HdrTestGame game, string name)
	{
		byte[] face = HdrTestGame.CreateBc6h(HdrTestGame.Bright, HdrTestGame.Dark, 0);
		return game.AddCubemap(name, TextureFormat.BC6H, face, face, face, face, face, face);
	}
}
