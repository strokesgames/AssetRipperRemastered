using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The bytes of the game's binary by virtual address.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the runtime part from the binary that Cpp2IL loaded. Consumed by everything that reads code or data.
/// </para>
/// <para>
/// Addresses are the ones the machine code computes: the preferred image base plus the offset. An implementation is immutable and safe
/// to share between threads, and never returns bytes that the loader would change, such as an unresolved relocation.
/// </para>
/// </remarks>
internal interface INativeImage
{
	/// <summary>
	/// The platform the image was built for.
	/// </summary>
	NativePlatform Platform { get; }

	/// <summary>
	/// The address that relative addresses in a PE image count from. For ELF it is the lowest address of the image.
	/// </summary>
	ulong BaseAddress { get; }

	/// <summary>
	/// Where the table is that leads to the unwind information of every function: <c>.pdata</c> or <c>.eh_frame_hdr</c>. Null if the
	/// image has none.
	/// </summary>
	CodeRange? UnwindTable { get; }

	/// <summary>
	/// Reads bytes that come from the file.
	/// </summary>
	/// <returns>Whether all bytes exist in the file. Nothing is said about <paramref name="destination"/> if not.</returns>
	bool TryRead(ulong address, Span<byte> destination);

	/// <summary>
	/// Whether an address is in a section that holds code.
	/// </summary>
	bool IsExecutable(ulong address);

	/// <summary>
	/// Whether the bytes at an address are the same in the file and at every moment while the game runs, so that a constant or a jump
	/// table may be read from there.
	/// </summary>
	bool IsReadOnly(ulong address, int length);

	/// <summary>
	/// Reads a pointer to a place in the image that the loader writes and that nobody can change afterwards.
	/// </summary>
	/// <param name="address">The address of the pointer.</param>
	/// <param name="target">The address that it holds, or 0.</param>
	/// <returns>Whether there certainly is such a pointer. Images for x86-64 never say so.</returns>
	bool TryReadPointer(ulong address, out ulong target)
	{
		target = 0;
		return false;
	}
}
