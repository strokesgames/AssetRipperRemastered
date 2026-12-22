using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Import.AssetCreation;
using AssetRipper.SourceGenerated.Enums;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// Prepares the HDR textures of games in the Gamma color space for EXR and Radiance HDR files.
/// </summary>
/// <remarks>
/// The colors in these files are linear. When Unity imports one into a Gamma project, it changes every color with
/// Mathf.LinearToGammaSpace, whatever the sRGB option of the texture says (measured in 2022.3 and 6000.0). The textures
/// of such a game went through that already, so their files get the opposite conversion and the import gives them back.
/// </remarks>
internal static class GammaColorSpace
{
	private static readonly ConditionalWeakTable<Bundle, StrongBox<bool>> Games = new();

	/// <summary>
	/// Whether the game that an asset belongs to uses the Gamma color space.
	/// </summary>
	/// <remarks>
	/// Without PlayerSettings, for example when only asset bundles are loaded, the color space is unknown and the answer is no.
	/// </remarks>
	public static bool IsUsedFor(IUnityObjectBase asset)
	{
		return Games.GetValue(asset.Collection.Bundle.GetRoot(), FindColorSpace).Value;
	}

	private static StrongBox<bool> FindColorSpace(Bundle game)
	{
		TypeTreeObject? playerSettings = game.FetchAssets().OfType<TypeTreeObject>().FirstOrDefault(asset => asset.IsPlayerSettings);
		return new(playerSettings?.ReleaseFields.TryGetField("m_ActiveColorSpace") is { } field && field.AsInt32 == (int)ColorSpace.Gamma);
	}

	/// <summary>
	/// Convert the colors of a bitmap from the Gamma color space to linear. Alpha stays the same.
	/// </summary>
	/// <param name="bitmap">A bitmap with 32-bit floating point channels, red, green and blue first.</param>
	public static void ConvertToLinear(DirectBitmap bitmap)
	{
		Span<float> channels = MemoryMarshal.Cast<byte, float>(bitmap.Bits);
		int channelsPerPixel = bitmap.PixelSize / sizeof(float);
		for (int i = 0; i < channels.Length; i += channelsPerPixel)
		{
			foreach (ref float channel in channels.Slice(i, 3))
			{
				channel = ToLinear(channel);
			}
		}
	}

	/// <summary>
	/// The same as Mathf.GammaToLinearSpace in Unity: the sRGB curve up to 1, and a power of 2.2 above it.
	/// </summary>
	private static float ToLinear(float value)
	{
		return value switch
		{
			<= 0.04045f => value / 12.92f,
			< 1 => float.Pow((value + 0.055f) / 1.055f, 2.4f),
			_ => float.Pow(value, 2.2f),
		};
	}
}
