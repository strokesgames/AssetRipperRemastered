using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// Writes the textures an image file cannot hold as native Unity assets: textures without pixels, and the cleared atlas
/// of a font asset that is filled at run time.
/// </summary>
/// <remarks>
/// Both are font atlases in practice. TextMesh Pro clears its dynamic font assets when a player is built, and depending
/// on its version leaves an atlas of 0x0 or 1x1 pixels, which it resizes and fills when text needs a character. An
/// imported image would lose the Alpha8 format of the atlas, so it is written the way Unity stores it inside a font asset.
/// </remarks>
internal sealed class NativeTextureExporter : YamlExporterBase
{
	private readonly DynamicFontAtlases dynamicFontAtlases = new();

	/// <inheritdoc/>
	/// <remarks>
	/// A texture with sprites is left to <see cref="TextureAssetExporter"/>, which exports the sprites with it.
	/// </remarks>
	public override bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
	{
		SpriteInformationObject? spriteInformation = asset.MainAsset as SpriteInformationObject;
		ITexture2D? texture = asset as ITexture2D ?? spriteInformation?.Texture;
		if (texture is not null
			&& (spriteInformation is null || spriteInformation.Sprites.Count == 0)
			&& (HasNoPixels(texture) || IsClearedFontAtlas(texture)))
		{
			exportCollection = new NativeTextureExportCollection(this, texture, spriteInformation);
			return true;
		}
		else
		{
			exportCollection = null;
			return false;
		}
	}

	/// <summary>
	/// Whether the texture has a size of zero. Unity stores such a texture without image data, so nothing is missing.
	/// </summary>
	/// <remarks>
	/// A texture that has a size but no image data is not included, because its pixels were lost.
	/// </remarks>
	private static bool HasNoPixels(ITexture2D texture)
	{
		return (texture.Width_C28 <= 0 || texture.Height_C28 <= 0)
			&& texture.ImageData_C28.IsNullOrEmpty()
			&& (texture.StreamData_C28 is null || !texture.StreamData_C28.IsSet());
	}

	/// <summary>
	/// Whether the texture is the placeholder of one pixel that a dynamic font asset has after it was cleared.
	/// </summary>
	private bool IsClearedFontAtlas(ITexture2D texture)
	{
		return (texture.Width_C28 == 1 || texture.Height_C28 == 1)
			&& texture.IsReadable_C28
			&& !texture.ImageData_C28.IsNullOrEmpty()
			&& dynamicFontAtlases.Contains(texture);
	}
}
