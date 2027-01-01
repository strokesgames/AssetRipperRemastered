using AssetRipper.Assets.Generics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ColorRGBAf;
using AssetRipper.SourceGenerated.Subclasses.FastPropertyName;
using AssetRipper.SourceGenerated.Subclasses.UnityPropertySheet;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The values that are saved in a material, by the name of the property.
/// </summary>
/// <remarks>
/// A material keeps the values of every shader that it ever had, so a value alone does not say that it is used.
/// </remarks>
internal sealed class MaterialProperties
{
	private readonly IMaterial material;
	private readonly Dictionary<string, IUnityTexEnv> textures = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Vector4> colors = new(StringComparer.Ordinal);
	private readonly Dictionary<string, float> numbers = new(StringComparer.Ordinal);

	public MaterialProperties(IMaterial material)
	{
		this.material = material;
		IUnityPropertySheet sheet = material.SavedProperties_C21;
		foreach ((Utf8String name, IUnityTexEnv texture) in material.GetTextureProperties())
		{
			textures.TryAdd(name.String, texture);
		}

		if (sheet.Has_Colors_AssetDictionary_Utf8String_ColorRGBAf())
		{
			foreach ((Utf8String name, ColorRGBAf color) in sheet.Colors_AssetDictionary_Utf8String_ColorRGBAf)
			{
				AddColor(name, color);
			}
		}
		else if (sheet.Has_Colors_AssetDictionary_FastPropertyName_ColorRGBAf())
		{
			foreach ((FastPropertyName name, ColorRGBAf color) in sheet.Colors_AssetDictionary_FastPropertyName_ColorRGBAf)
			{
				AddColor(name.Name, color);
			}
		}

		if (sheet.Has_Floats_AssetDictionary_Utf8String_Single())
		{
			foreach ((Utf8String name, float value) in sheet.Floats_AssetDictionary_Utf8String_Single)
			{
				numbers.TryAdd(name.String, value);
			}
		}
		else if (sheet.Has_Floats_AssetDictionary_FastPropertyName_Single())
		{
			foreach ((FastPropertyName name, float value) in sheet.Floats_AssetDictionary_FastPropertyName_Single)
			{
				numbers.TryAdd(name.Name.String, value);
			}
		}

		if (sheet.Has_Ints())
		{
			foreach ((Utf8String name, int value) in sheet.Ints)
			{
				numbers.TryAdd(name.String, value);
			}
		}
	}

	private void AddColor(Utf8String name, ColorRGBAf color)
	{
		colors.TryAdd(name.String, new Vector4(color.R, color.G, color.B, color.A));
	}

	/// <summary>
	/// Finds a color or vector.
	/// </summary>
	public bool TryGetColor(string name, out Vector4 color)
	{
		return colors.TryGetValue(name, out color);
	}

	/// <summary>
	/// Finds a float or integer.
	/// </summary>
	public bool TryGetNumber(string name, out float value)
	{
		return numbers.TryGetValue(name, out value);
	}

	/// <summary>
	/// Finds a texture that is set and in the game.
	/// </summary>
	public IImageTexture? GetTexture(string name)
	{
		return textures.TryGetValue(name, out IUnityTexEnv? value) ? value.Texture.TryGetAsset(material.Collection) as IImageTexture : null;
	}

	/// <summary>
	/// The scale x and y and the offset x and y of a texture.
	/// </summary>
	public Vector4 GetTilingAndOffset(string name)
	{
		return textures.TryGetValue(name, out IUnityTexEnv? value)
			? new Vector4(value.Scale.X, value.Scale.Y, value.Offset.X, value.Offset.Y)
			: new Vector4(1, 1, 0, 0);
	}
}
