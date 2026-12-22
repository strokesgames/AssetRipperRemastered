namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The ways to round a floating-point number to an integer that stays a floating-point number.
/// </summary>
/// <remarks>
/// Zero, infinity and what is not a number stay as they are, and a result of zero keeps the sign of the number.
/// </remarks>
internal enum FloatRounding
{
	/// <summary>The greatest integer that is not greater.</summary>
	Floor,
	/// <summary>The smallest integer that is not less.</summary>
	Ceiling,
	/// <summary>The integer without the fraction.</summary>
	TowardsZero,
	/// <summary>The nearest integer, and of two that are equally near the even one.</summary>
	ToEven,
}
