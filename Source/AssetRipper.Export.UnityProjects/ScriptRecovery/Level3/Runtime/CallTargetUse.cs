namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// How generated code calls one native function.
/// </summary>
/// <remarks>
/// Only what is certain at a call is counted, so most calls add to <see cref="Calls"/> alone.
/// </remarks>
internal sealed class CallTargetUse
{
	/// <summary>
	/// The number of calls.
	/// </summary>
	public int Calls { get; set; }

	/// <summary>
	/// The number of calls whose first argument is the address of a metadata slot.
	/// </summary>
	public int SlotAddresses { get; set; }

	/// <summary>
	/// The number of calls whose first argument is a constant that is no metadata slot, or an address in the image of something else.
	/// </summary>
	public int OtherConstants { get; set; }

	/// <summary>
	/// The number of calls whose first argument is a class from a metadata slot.
	/// </summary>
	public int Classes { get; set; }

	/// <summary>
	/// The number of calls whose first argument is a string, method, field or type from a metadata slot.
	/// </summary>
	public int OtherMetadata { get; set; }

	/// <summary>
	/// The number of calls whose first argument is the address to which the caller has just stored eight bytes.
	/// </summary>
	public int StoredAddresses { get; set; }

	/// <summary>
	/// The number of calls that a caller skips if a number in the structure in the first argument is not zero, by the offset of the
	/// number.
	/// </summary>
	public Dictionary<int, int> SkippedByOffset { get; } = [];

	/// <summary>
	/// The number of the same calls before which the caller has tested a single bit of the structure, by the number of the bit.
	/// </summary>
	public Dictionary<int, int> TestedBits { get; } = [];

	/// <summary>
	/// The number of calls that a caller skips if a pointer in the structure in the first argument is not null, by the offset of the
	/// pointer.
	/// </summary>
	public Dictionary<int, int> SkippedByPointer { get; } = [];

	/// <summary>
	/// The part of <see cref="SkippedByPointer"/> for which the structure is certainly a <c>MethodInfo</c>.
	/// </summary>
	public Dictionary<int, int> SkippedByPointerOfMethod { get; } = [];

	/// <summary>
	/// Adds the numbers of another part of the code.
	/// </summary>
	public void Add(CallTargetUse other)
	{
		Calls += other.Calls;
		SlotAddresses += other.SlotAddresses;
		OtherConstants += other.OtherConstants;
		Classes += other.Classes;
		OtherMetadata += other.OtherMetadata;
		StoredAddresses += other.StoredAddresses;
		foreach ((int offset, int count) in other.SkippedByOffset)
		{
			SkippedByOffset[offset] = SkippedByOffset.GetValueOrDefault(offset) + count;
		}
		foreach ((int bit, int count) in other.TestedBits)
		{
			TestedBits[bit] = TestedBits.GetValueOrDefault(bit) + count;
		}
		foreach ((int offset, int count) in other.SkippedByPointer)
		{
			SkippedByPointer[offset] = SkippedByPointer.GetValueOrDefault(offset) + count;
		}
		foreach ((int offset, int count) in other.SkippedByPointerOfMethod)
		{
			SkippedByPointerOfMethod[offset] = SkippedByPointerOfMethod.GetValueOrDefault(offset) + count;
		}
	}
}
