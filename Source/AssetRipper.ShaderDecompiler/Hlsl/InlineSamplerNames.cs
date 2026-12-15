using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Turns the packed state of a Unity inline sampler back into a sampler name Unity recognizes, such as <c>sampler_LinearClamp</c>.
/// </summary>
/// <remarks>
/// <para>
/// Unity stores an inline sampler as its state, not its name. The low bits hold the filter (0 point, 1 linear, 2 trilinear),
/// then two bits of wrap mode for each of U, V and W (0 repeat, 1 clamp, 2 mirror, 3 mirror once), then a comparison flag.
/// Unity builds the state from words in the name, so any name with the same words gives the same sampler.
/// </para>
/// <para>
/// The layout was confirmed on a Unity 6 build, where the URP samplers sampler_PointRepeat, sampler_LinearRepeat,
/// sampler_PointClamp, sampler_LinearClamp and sampler_LinearClampCompare are 0x0, 0x1, 0x54, 0x55 and 0x155.
/// </para>
/// </remarks>
internal static class InlineSamplerNames
{
	private static readonly string[] Filters = ["Point", "Linear", "Trilinear", "Point"];

	private static readonly string[] WrapModes = ["Repeat", "Clamp", "Mirror", "MirrorOnce"];

	/// <summary>
	/// The bit that marks a comparison sampler.
	/// </summary>
	public const uint CompareFlag = 1 << 8;

	/// <summary>
	/// Whether the state describes a comparison sampler.
	/// </summary>
	public static bool IsComparison(uint state)
	{
		return (state & CompareFlag) != 0;
	}

	/// <summary>
	/// The sampler name for <paramref name="state"/>.
	/// </summary>
	public static string GetName(uint state)
	{
		StringBuilder builder = new("sampler_");
		builder.Append(Filters[state & 3]);
		uint wrapU = (state >> 2) & 3;
		uint wrapV = (state >> 4) & 3;
		uint wrapW = (state >> 6) & 3;
		if (wrapU == wrapV && wrapV == wrapW)
		{
			builder.Append(WrapModes[wrapU]);
		}
		else
		{
			builder.Append(WrapModes[wrapU]).Append("U_");
			builder.Append(WrapModes[wrapV]).Append("V_");
			builder.Append(WrapModes[wrapW]).Append('W');
		}
		if (IsComparison(state))
		{
			builder.Append("Compare");
		}
		return builder.ToString();
	}
}
