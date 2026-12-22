namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// A part of an image that is loaded from the file.
/// </summary>
/// <param name="Start">The address of the first byte.</param>
/// <param name="Length">The number of bytes that come from the file. The part can be longer in memory, filled with zeros.</param>
/// <param name="FileOffset">Where the bytes are in the file.</param>
/// <param name="IsExecutable">Whether the part holds code.</param>
/// <param name="IsWritable">Whether the program can change the bytes.</param>
internal readonly record struct ImageSection(ulong Start, uint Length, uint FileOffset, bool IsExecutable, bool IsWritable)
{
	/// <summary>
	/// Whether all bytes of a range come from the file.
	/// </summary>
	public bool Contains(ulong address, int length)
	{
		return address >= Start && address - Start <= Length && (uint)length <= Length - (address - Start);
	}
}
