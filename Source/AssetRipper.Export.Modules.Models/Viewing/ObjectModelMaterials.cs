using AssetRipper.Export.Modules.Textures;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.TextureDecoder.Rgb.Formats;
using SharpGLTF.Materials;
using SharpGLTF.Memory;
using SharpGLTF.Schema2;
using System.Numerics;
using System.Text.Json;
using AlphaMode = SharpGLTF.Materials.AlphaMode;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Makes the materials of a saved object from the look that the browser gets.
/// </summary>
/// <param name="scene">The scene.</param>
/// <param name="header">The JSON of its description.</param>
internal sealed class ObjectModelMaterials(ViewerScene scene, JsonElement header)
{
	private const int CullOff = 0;
	private const int BlendOne = 1;
	private const int BlendZero = 0;

	private readonly Dictionary<(int Material, uint Color), MaterialBuilder> materials = new();
	private readonly Dictionary<int, ImageBuilder?> images = new();

	/// <summary>
	/// The number of textures that are not in the file, because they could not be read.
	/// </summary>
	public int UnreadableTextures => images.Values.Count(static image => image is null);

	/// <summary>
	/// Makes a material, or gets it when it is there already.
	/// </summary>
	/// <param name="material">The number of the material, or -1 for none.</param>
	/// <param name="color">The color of the instance as RGBA bytes.</param>
	public MaterialBuilder GetOrMake(int material, uint color)
	{
		if (!materials.TryGetValue((material, color), out MaterialBuilder? result))
		{
			result = material < 0
				? Make(ViewerMaterial.Default.Name, ViewerMaterial.Default.Color * GetColor(color))
				: Make(header.GetProperty("materials"u8)[material], GetColor(color));
			materials.Add((material, color), result);
		}
		return result;
	}

	private static MaterialBuilder Make(string name, Vector4 color)
	{
		// Without this, everything would be metal.
		return new MaterialBuilder(name)
			.WithMetallicRoughness(0, 1)
			.WithBaseColor(ToLinear(color));
	}

	private MaterialBuilder Make(JsonElement look, Vector4 color)
	{
		MaterialBuilder result = Make(look.GetProperty("name"u8).GetString() ?? "", ToVector4(look.GetProperty("color"u8)) * color)
			.WithDoubleSide(look.GetProperty("cull"u8).GetInt32() == CullOff);

		JsonElement blend = look.GetProperty("blend"u8);
		float cutoff = look.GetProperty("cutoff"u8).GetSingle();
		if (blend[0].GetInt32() != BlendOne || blend[1].GetInt32() != BlendZero)
		{
			result.WithAlpha(AlphaMode.BLEND);
		}
		else if (cutoff > 0)
		{
			result.WithAlpha(AlphaMode.MASK, cutoff);
		}
		if (look.GetProperty("unlit"u8).GetBoolean())
		{
			result.WithUnlitShader();
		}

		int texture = look.GetProperty("texture"u8).GetInt32();
		if (texture >= 0 && GetOrMakeImage(texture) is { } image)
		{
			AddTexture(result, image, header.GetProperty("textures"u8)[texture], ToVector4(look.GetProperty("st"u8)));
		}
		return result;
	}

	private static void AddTexture(MaterialBuilder material, ImageBuilder image, JsonElement info, Vector4 tilingAndOffset)
	{
		JsonElement wrap = info.GetProperty("wrap"u8);
		TextureBuilder texture = material.UseChannel(KnownChannel.BaseColor).UseTexture()
			.WithPrimaryImage(image)
			.WithCoordinateSet(0);
		texture = info.GetProperty("point"u8).GetBoolean()
			? texture.WithSampler(ToWrapMode(wrap[0]), ToWrapMode(wrap[1]), TextureMipMapFilter.NEAREST, TextureInterpolationFilter.NEAREST)
			: texture.WithSampler(ToWrapMode(wrap[0]), ToWrapMode(wrap[1]));
		if (tilingAndOffset != new Vector4(1, 1, 0, 0))
		{
			// The first row is at the top in glTF and at the bottom in Unity.
			Vector2 scale = new(tilingAndOffset.X, tilingAndOffset.Y);
			texture.WithTransform(new Vector2(tilingAndOffset.Z, 1 - scale.Y - tilingAndOffset.W), scale);
		}
	}

	private ImageBuilder? GetOrMakeImage(int texture)
	{
		if (!images.TryGetValue(texture, out ImageBuilder? result))
		{
			result = MakeImage(scene.Textures[texture], IsLight(header.GetProperty("textures"u8)[texture]));
			images.Add(texture, result);
		}
		return result;
	}

	/// <summary>
	/// Whether the pixels of a texture are amounts of light. The picture of a material is always made of colors in glTF.
	/// </summary>
	private bool IsLight(JsonElement info)
	{
		return header.GetProperty("linear"u8).GetBoolean() && info.GetProperty("encoding"u8).GetString() is "linear" or "hdr";
	}

	private static ImageBuilder? MakeImage(ViewerTexture texture, bool isLight)
	{
		string name = texture.Texture.Name;
		try
		{
			bool isConverted;
			DirectBitmap bitmap;
			// An export changes the texture while it writes it.
			lock (texture.Texture)
			{
				isConverted = isLight || texture.Texture is ITexture2DArray
					? TryDecodeLayer(texture, isLight, out bitmap)
					: TextureConverter.TryConvertToBitmap(texture.Texture, out bitmap);
			}
			if (isConverted)
			{
				using MemoryStream stream = new();
				bitmap.SaveAsPng(stream);
				return ImageBuilder.From(new MemoryImage(stream.ToArray()), name);
			}
			Logger.Warning(LogCategory.Export, $"The texture '{name}' is not in the saved object, because it could not be decoded.");
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			Logger.Error(LogCategory.Export, $"The texture '{name}' is not in the saved object, because it could not be read.", ex);
		}
		return null;
	}

	/// <summary>
	/// Decodes one layer of a texture array. Games put the textures of a whole level into one array, and all of them would take seconds and gigabytes.
	/// </summary>
	/// <param name="texture">The texture, which can also have only one layer.</param>
	/// <param name="isLight">Whether the pixels have to become colors.</param>
	/// <param name="bitmap">The picture.</param>
	private static bool TryDecodeLayer(ViewerTexture texture, bool isLight, out DirectBitmap bitmap)
	{
		if (TextureLevels.TryCreate(texture.Texture, texture.Layer, out TextureLevels? levels, out _)
			&& levels.TryPrepare(out _)
			&& TextureConverter.TryDecodeLevel(levels, 0, out byte[] rgba, out int width, out int height))
		{
			if (isLight)
			{
				TurnIntoColors(rgba);
			}
			bitmap = new DirectBitmap<ColorRGBA<byte>, byte>(width, height, 1, rgba);
			bitmap.FlipY();
			return true;
		}
		bitmap = DirectBitmap.Empty;
		return false;
	}

	private static void TurnIntoColors(Span<byte> rgba)
	{
		byte[] colors = new byte[byte.MaxValue + 1];
		for (int i = 0; i < colors.Length; i++)
		{
			float light = i / (float)byte.MaxValue;
			colors[i] = (byte)MathF.Round(byte.MaxValue * (light <= 0.0031308f ? 12.92f * light : 1.055f * float.Pow(light, 1 / 2.4f) - 0.055f));
		}
		for (int i = 0; i < rgba.Length; i++)
		{
			// Every fourth byte is alpha, which is never a color.
			rgba[i] = i % 4 == 3 ? rgba[i] : colors[rgba[i]];
		}
	}

	private static TextureWrapMode ToWrapMode(JsonElement wrap)
	{
		return wrap.GetInt32() switch
		{
			0 => TextureWrapMode.REPEAT,
			2 => TextureWrapMode.MIRRORED_REPEAT,
			_ => TextureWrapMode.CLAMP_TO_EDGE,
		};
	}

	private static Vector4 GetColor(uint color)
	{
		return new Vector4(color & 0xFF, color >> 8 & 0xFF, color >> 16 & 0xFF, color >> 24) / byte.MaxValue;
	}

	private static Vector4 ToVector4(JsonElement numbers)
	{
		return new Vector4(numbers[0].GetSingle(), numbers[1].GetSingle(), numbers[2].GetSingle(), numbers[3].GetSingle());
	}

	/// <summary>
	/// Converts a color as it is stored in the game to the linear color that glTF has.
	/// </summary>
	private static Vector4 ToLinear(Vector4 color)
	{
		// A color can be brighter than white, and only its hue can be kept.
		float brightest = float.Max(1, float.Max(color.X, float.Max(color.Y, color.Z)));
		return new Vector4(ToLinear(color.X / brightest), ToLinear(color.Y / brightest), ToLinear(color.Z / brightest), float.Clamp(color.W, 0, 1));
	}

	private static float ToLinear(float value)
	{
		value = float.Clamp(value, 0, 1);
		return value <= 0.04045f ? value / 12.92f : float.Pow((value + 0.055f) / 1.055f, 2.4f);
	}
}
