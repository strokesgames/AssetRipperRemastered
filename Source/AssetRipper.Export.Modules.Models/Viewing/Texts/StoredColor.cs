using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Finds the color that becomes a certain amount of light in a linear game.
/// </summary>
/// <remarks>
/// The page turns every color into light. Some shaders take a color as light already, and then it looks brighter than the one in the file.
/// </remarks>
internal static class StoredColor
{
	/// <summary>
	/// Turns light into the color that people see. Alpha stays the same.
	/// </summary>
	public static Vector4 FromLight(Vector4 light)
	{
		return new Vector4(FromLight(light.X), FromLight(light.Y), FromLight(light.Z), light.W);
	}

	/// <summary>
	/// The same as Mathf.LinearToGammaSpace in Unity: the sRGB curve up to 1, and a power above it.
	/// </summary>
	private static float FromLight(float light)
	{
		return light switch
		{
			<= 0.0031308f => light * 12.92f,
			< 1 => 1.055f * MathF.Pow(light, 1 / 2.4f) - 0.055f,
			_ => MathF.Pow(light, 1 / 2.2f),
		};
	}
}
