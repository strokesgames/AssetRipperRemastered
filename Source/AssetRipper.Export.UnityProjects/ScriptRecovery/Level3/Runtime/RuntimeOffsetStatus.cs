namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What is known about one <see cref="RuntimeOffset"/> in a binary.
/// </summary>
internal enum RuntimeOffsetStatus
{
	/// <summary>Code whose meaning is known without the offset reads the field there, and nothing contradicts it.</summary>
	Proven,
	/// <summary>There is not enough such code in the binary to tell.</summary>
	Unproven,
	/// <summary>Code in the binary contradicts the expected offset.</summary>
	Contradicted,
}
