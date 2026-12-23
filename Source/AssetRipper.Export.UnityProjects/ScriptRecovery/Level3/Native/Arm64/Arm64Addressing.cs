namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// How a load or a store finds its address from a register.
/// </summary>
internal enum Arm64Addressing : byte
{
	/// <summary>The register and a number.</summary>
	Offset,
	/// <summary>The register and a number, and the register keeps the sum.</summary>
	PreIndexed,
	/// <summary>The register, to which a number is added afterwards.</summary>
	PostIndexed,
	/// <summary>The sum of two registers.</summary>
	Register,
}
