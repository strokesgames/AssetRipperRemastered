using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What the status flags say when a block starts.
/// </summary>
internal enum ComparisonFlags
{
	/// <summary>Nothing that could be used.</summary>
	None,
	/// <summary>How two integers compare.</summary>
	Integers,
	/// <summary>How two integers compare, except for the carry flag.</summary>
	IntegersWithoutCarry,
	/// <summary>How two floating-point numbers compare.</summary>
	Floats,
	/// <summary>Only the zero flag, because every way has compared something else.</summary>
	Zero,
}
