namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// How a <see cref="NativePath"/> ends.
/// </summary>
internal enum NativePathEnd
{
	/// <summary>The function returns.</summary>
	Returns,
	/// <summary>The function certainly does not return after the last event.</summary>
	NeverReturns,
	/// <summary>The rest of the path is not known: there is a loop, or an instruction that is not followed.</summary>
	Unknown,
}
