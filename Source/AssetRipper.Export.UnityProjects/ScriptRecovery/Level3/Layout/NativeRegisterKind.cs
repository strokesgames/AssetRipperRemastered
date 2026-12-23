namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The kinds of registers that keep values.
/// </summary>
internal enum NativeRegisterKind : byte
{
	/// <summary>No register.</summary>
	None,
	/// <summary>A register of 64 bits for integers and addresses.</summary>
	General,
	/// <summary>A register of 128 bits for floating-point numbers and vectors.</summary>
	Vector,
}
