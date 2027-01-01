using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The materials and textures of a scene with their numbers. Each one is read once.
/// </summary>
internal sealed class SceneMaterials
{
	/// <summary>
	/// Stands for a material that draws nothing, see <see cref="MaterialReader.IsVisible"/>.
	/// </summary>
	public const int Invisible = -2;

	private readonly NumberedList<MaterialUse> uses = new();
	private readonly Dictionary<IMaterial, bool> visibility = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<MaterialUse, int> layers = new();
	private readonly NumberedList<ViewerTexture> textures = new();
	private readonly List<ViewerMaterial> materials = [];

	/// <summary>
	/// The materials. Their place is their number.
	/// </summary>
	public IReadOnlyList<ViewerMaterial> Materials => materials;

	/// <summary>
	/// The textures, light maps included. Their place is their number.
	/// </summary>
	public IReadOnlyList<ViewerTexture> Textures => textures.Items;

	/// <summary>
	/// Gets the number of a material of a mesh.
	/// </summary>
	/// <returns>The number, -1 when there is no material, or <see cref="Invisible"/>.</returns>
	public int GetMaterial(IMaterial? material)
	{
		return material is null ? -1 : GetNumber(new MaterialUse(material, null, false, null));
	}

	/// <summary>
	/// Gets the number of a material for the triangles of a mesh with one layer of a texture array.
	/// </summary>
	/// <param name="number">The number of the material.</param>
	/// <param name="layer">The number of the layer.</param>
	/// <returns>The number, which is the same for layers that are the same texture.</returns>
	public int GetMaterial(int number, int layer)
	{
		MaterialUse use = uses.Items[number] with { Layer = layer };
		if (!layers.TryGetValue(use, out int result))
		{
			ViewerMaterial look = Read(use);
			result = look.Texture == materials[number].Texture ? number : GetNumber(use with { Layer = look.Texture?.Layer });
			layers.Add(use, result);
		}
		return result;
	}

	/// <summary>
	/// Gets the number for a sprite, which brings its own picture. Every sprite has a material, also without one in the game.
	/// </summary>
	/// <returns>The number, or <see cref="Invisible"/>.</returns>
	public int GetSpriteMaterial(IMaterial? material, ITexture2D? texture)
	{
		return GetNumber(new MaterialUse(material, texture, true, null));
	}

	/// <summary>
	/// Gets the number for the letters of a text.
	/// </summary>
	/// <returns>The number, or <see cref="Invisible"/>.</returns>
	public int GetTextMaterial(TextMaterial text)
	{
		return GetNumber(new MaterialUse(text.Look, null, false, null, text));
	}

	/// <summary>
	/// Gets the number of a light map.
	/// </summary>
	/// <returns>The number, or -1 when there is no texture.</returns>
	public int GetLightmap(ITexture2D? texture)
	{
		return texture is null ? -1 : textures.GetNumber(new ViewerTexture(texture, 0, true));
	}

	/// <summary>
	/// Gets the number of the picture of a material.
	/// </summary>
	/// <returns>The number, or -1 when it has none.</returns>
	public int GetTexture(ViewerMaterial material)
	{
		return material.Texture is { } texture ? textures.GetNumber(texture) : -1;
	}

	/// <summary>
	/// Describes a texture.
	/// </summary>
	public static ViewerTextureInfo GetInfo(ViewerTexture texture)
	{
		try
		{
			return TextureReader.GetInfo(texture);
		}
		catch (Exception ex)
		{
			// The browser asks for it and gets the reason. The rest of the scene does not need it.
			Logger.Warning(LogCategory.General, $"The scene viewer could not describe the texture '{texture.Texture.Name}'. {ex.Message}");
			return new ViewerTextureInfo(texture.Texture.Name, "", 1, 1, 1, 32, 0, 0, false, "color");
		}
	}

	private int GetNumber(MaterialUse use)
	{
		if (!IsVisible(use.Material))
		{
			return Invisible;
		}
		int number = uses.GetNumber(use);
		if (number == materials.Count)
		{
			ViewerMaterial material = Read(use);
			materials.Add(material);
			GetTexture(material);
		}
		return number;
	}

	private bool IsVisible(IMaterial? material)
	{
		if (material is null)
		{
			return true;
		}
		if (!visibility.TryGetValue(material, out bool isVisible))
		{
			try
			{
				isVisible = MaterialReader.IsVisible(material);
			}
			catch (Exception)
			{
				// Reading its look fails as well, and that is where the reason goes into the log.
				isVisible = true;
			}
			visibility.Add(material, isVisible);
		}
		return isVisible;
	}

	private static ViewerMaterial Read(MaterialUse use)
	{
		try
		{
			if (use.Text is { } text)
			{
				return TextLookReader.Read(text);
			}
			return use.IsSprite ? MaterialReader.ReadForSprite(use.Material, use.Texture) : MaterialReader.Read(use.Material, use.Layer);
		}
		catch (Exception ex)
		{
			string name = use.Material?.Name ?? "";
			Logger.Warning(LogCategory.General, $"The scene viewer shows the material '{name}' in grey, because it could not be read. {ex.Message}");
			return ViewerMaterial.Default with { Name = name };
		}
	}

	/// <summary>
	/// What makes the look of something.
	/// </summary>
	/// <param name="Material">The material of the renderer.</param>
	/// <param name="Texture">The picture of the sprite.</param>
	/// <param name="IsSprite">Whether it is a sprite.</param>
	/// <param name="Layer">The layer of the texture array that the mesh asks for, or null for the one of the material.</param>
	/// <param name="Text">The letters, or null when it is no text.</param>
	private readonly record struct MaterialUse(IMaterial? Material, ITexture2D? Texture, bool IsSprite, int? Layer, TextMaterial? Text = null);
}
