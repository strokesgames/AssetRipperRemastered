using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// One key of one number in a legacy clip.
/// </summary>
/// <param name="Time">The time in seconds.</param>
/// <param name="Value">The value at that time.</param>
/// <param name="InSlope">The slope right before the key.</param>
/// <param name="OutSlope">The slope right after the key. An infinite one makes a step.</param>
/// <param name="InWeight">The length of the tangent before the key, as a share of the time to the key before.</param>
/// <param name="OutWeight">The length of the tangent after the key, as a share of the time to the next key.</param>
/// <param name="WeightedMode">Which of the two weights count. The others are a third.</param>
internal readonly record struct LegacyKey(
	float Time,
	float Value,
	float InSlope,
	float OutSlope,
	float InWeight = LegacyKey.DefaultWeight,
	float OutWeight = LegacyKey.DefaultWeight,
	WeightedMode WeightedMode = WeightedMode.None)
{
	/// <summary>
	/// The weight with which a tangent does the same as one without a weight.
	/// </summary>
	public const float DefaultWeight = 1f / 3;

	/// <summary>
	/// Makes the exact curve through some keys.
	/// </summary>
	/// <param name="keys">The keys in the order of their times.</param>
	/// <param name="negativeInfinityIsJump">
	/// Whether the clip comes from a version in which a slope of minus infinity has a meaning of its own. The value then jumps
	/// right after the key, and not at the next one.
	/// </param>
	public static ScalarCurve CreateCurve(IReadOnlyList<LegacyKey> keys, bool negativeInfinityIsJump)
	{
		List<float> starts = new(keys.Count);
		List<CurvePiece> pieces = new(keys.Count);
		for (int i = 0; i < keys.Count; i++)
		{
			LegacyKey key = keys[i];
			// Of two keys at the same time, only the last one is ever reached.
			if (i == keys.Count - 1)
			{
				starts.Add(key.Time);
				pieces.Add(CubicPiece.Constant(key.Value));
			}
			else if (keys[i + 1].Time != key.Time)
			{
				starts.Add(key.Time);
				pieces.Add(CreatePiece(key, keys[i + 1], negativeInfinityIsJump));
			}
		}
		return new ScalarCurve(starts, pieces);
	}

	private static CurvePiece CreatePiece(LegacyKey from, LegacyKey to, bool negativeInfinityIsJump)
	{
		if (negativeInfinityIsJump && float.IsNegativeInfinity(from.OutSlope))
		{
			return CubicPiece.Constant(to.Value);
		}
		else if (float.IsInfinity(from.OutSlope) || float.IsInfinity(to.InSlope))
		{
			return CubicPiece.Constant(from.Value);
		}

		double length = (double)to.Time - from.Time;
		bool hasOutWeight = (from.WeightedMode & WeightedMode.Out) != 0;
		bool hasInWeight = (to.WeightedMode & WeightedMode.In) != 0;
		return hasOutWeight || hasInWeight
			? new WeightedPiece(from.Value, from.OutSlope, hasOutWeight ? from.OutWeight : DefaultWeight, to.Value, to.InSlope, hasInWeight ? to.InWeight : DefaultWeight, length)
			: new CubicPiece(CubicPolynomial.FromSlopes(from.Value, from.OutSlope, to.Value, to.InSlope, length));
	}
}
