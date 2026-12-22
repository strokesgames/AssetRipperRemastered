namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What a <see cref="StateLocation"/> is a place in.
/// </summary>
internal enum StateLocationKind
{
	/// <summary>A general register.</summary>
	General,
	/// <summary>A vector register.</summary>
	Vector,
	/// <summary>One of the two numbers whose comparison the status flags describe.</summary>
	Flag,
	/// <summary>Bytes on the stack.</summary>
	Stack,
}
