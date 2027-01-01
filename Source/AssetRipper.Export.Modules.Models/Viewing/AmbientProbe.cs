using AssetRipper.SourceGenerated.Subclasses.SphericalHarmonicsL2;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The light of a sky box, which Unity stores as spherical harmonics with nine numbers for each color channel.
/// </summary>
internal readonly ref struct AmbientProbe
{
	private const int NumbersPerChannel = 9;

	private readonly ReadOnlySpan<float> numbers;

	public AmbientProbe(SphericalHarmonicsL2_5 probe)
	{
		numbers = (float[])
		[
			probe.Sh__0_, probe.Sh__1_, probe.Sh__2_, probe.Sh__3_, probe.Sh__4_, probe.Sh__5_, probe.Sh__6_, probe.Sh__7_, probe.Sh__8_,
			probe.Sh__9_, probe.Sh_10_, probe.Sh_11_, probe.Sh_12_, probe.Sh_13_, probe.Sh_14_, probe.Sh_15_, probe.Sh_16_, probe.Sh_17_,
			probe.Sh_18_, probe.Sh_19_, probe.Sh_20_, probe.Sh_21_, probe.Sh_22_, probe.Sh_23_, probe.Sh_24_, probe.Sh_25_, probe.Sh_26_,
		];
	}

	/// <summary>
	/// The light from above.
	/// </summary>
	public Vector3 Sky => GetLight(Vector3.UnitY);

	/// <summary>
	/// The light from the side, the same all around.
	/// </summary>
	public Vector3 Equator => (GetLight(Vector3.UnitX) + GetLight(-Vector3.UnitX) + GetLight(Vector3.UnitZ) + GetLight(-Vector3.UnitZ)) / 4;

	/// <summary>
	/// The light from below.
	/// </summary>
	public Vector3 Ground => GetLight(-Vector3.UnitY);

	/// <summary>
	/// Calculates what a surface gets, like the shaders of Unity, in linear colors.
	/// </summary>
	/// <param name="normal">Where the surface looks to.</param>
	private Vector3 GetLight(Vector3 normal)
	{
		return new Vector3(GetLight(normal, 0), GetLight(normal, 1), GetLight(normal, 2));
	}

	private float GetLight(Vector3 normal, int channel)
	{
		ReadOnlySpan<float> n = numbers.Slice(channel * NumbersPerChannel, NumbersPerChannel);
		(float x, float y, float z) = (normal.X, normal.Y, normal.Z);
		return n[0] + n[3] * x + n[1] * y + n[2] * z
			+ n[4] * x * y + n[5] * y * z + n[6] * (3 * z * z - 1) + n[7] * z * x + n[8] * (x * x - y * y);
	}
}
