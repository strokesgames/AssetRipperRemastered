using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_1006;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// Changes the import settings of the cubemaps that were baked for reflection probes or for the reflection of the sky.
/// </summary>
/// <remarks>
/// The smaller mipmaps of such a cubemap are blurred for rough surfaces. An image file only has the biggest one, so Unity makes the
/// others again on import. With these settings, which it uses for its own bakes, the mipmaps of an EXR file are the original ones.
/// Unity makes them about 50 % too bright if the file has 8 bits per channel, so those files keep plain mipmaps.
/// </remarks>
internal static class BakedReflectionImporterSettings
{
	private static readonly ConditionalWeakTable<Bundle, HashSet<ICubemap>> Games = new();

	/// <summary>
	/// Adjust the import settings of an exported texture. Does nothing unless the lighting data of a scene uses it as a reflection,
	/// and both the texture and the file format are HDR.
	/// </summary>
	/// <param name="importer">The import settings from <see cref="ImporterFactory"/>.</param>
	/// <param name="texture">The exported texture.</param>
	/// <param name="format">The file format of the exported texture.</param>
	public static void Apply(ITextureImporter importer, ITexture2D texture, ImageExportFormat format)
	{
		if (format.IsHdr() && texture.IsHdr() && texture is ICubemap cubemap && Games.GetValue(cubemap.Collection.Bundle.GetRoot(), FindBakedReflections).Contains(cubemap))
		{
			importer.CubemapConvolution = (int)TextureImporterCubemapConvolution.Specular;
			importer.SeamlessCubemap = 1;
		}
	}

	private static HashSet<ICubemap> FindBakedReflections(Bundle game)
	{
		return game.FetchAssets()
			.OfType<ILightingDataAsset>()
			.SelectMany(lightingData => lightingData.BakedReflectionProbeCubemapsP)
			.OfType<ICubemap>()
			.ToHashSet();
	}
}
