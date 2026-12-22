namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A range of addresses in the image.
/// </summary>
/// <param name="Start">The first address.</param>
/// <param name="Length">The number of bytes.</param>
internal readonly record struct CodeRange(ulong Start, uint Length)
{
	/// <summary>
	/// The address after the last byte.
	/// </summary>
	public ulong End => Start + Length;

	/// <summary>
	/// Whether an address is in the range.
	/// </summary>
	public bool Contains(ulong address)
	{
		return address >= Start && address < End;
	}
}
