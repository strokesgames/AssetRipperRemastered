namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Instructions from which an exception goes to the same place.
/// </summary>
/// <param name="Start">The first address.</param>
/// <param name="End">The address behind the last one.</param>
/// <param name="Handler">The number of the handler, or one of the constants.</param>
internal readonly record struct ProtectedRange(ulong Start, ulong End, int Handler)
{
	/// <summary>
	/// An exception leaves the function, and nothing happens on the way.
	/// </summary>
	public const int None = -1;

	/// <summary>
	/// An exception does something that is not known, or there should be none.
	/// </summary>
	public const int Unknown = -2;
}
