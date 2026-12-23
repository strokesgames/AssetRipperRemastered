namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The conditions of ARM64 with their numbers. The lowest bit turns a condition around, except for the last two.
/// </summary>
internal enum Arm64Condition : byte
{
	/// <summary>The numbers are equal.</summary>
	Equal,
	/// <summary>The numbers are not equal, or one is no number.</summary>
	NotEqual,
	/// <summary>The carry flag is set: greater or equal without a sign.</summary>
	CarrySet,
	/// <summary>The carry flag is clear: less without a sign.</summary>
	CarryClear,
	/// <summary>The result is negative.</summary>
	Negative,
	/// <summary>The result is not negative.</summary>
	NotNegative,
	/// <summary>The overflow flag is set, for floating-point numbers if one is no number.</summary>
	Overflow,
	/// <summary>The overflow flag is clear.</summary>
	NoOverflow,
	/// <summary>Greater without a sign.</summary>
	Higher,
	/// <summary>Less or equal without a sign.</summary>
	LowerOrSame,
	/// <summary>Greater or equal with a sign.</summary>
	GreaterOrEqual,
	/// <summary>Less with a sign.</summary>
	Less,
	/// <summary>Greater with a sign.</summary>
	Greater,
	/// <summary>Less or equal with a sign.</summary>
	LessOrEqual,
	/// <summary>Always.</summary>
	Always,
	/// <summary>Always, too.</summary>
	AlwaysToo,
}
