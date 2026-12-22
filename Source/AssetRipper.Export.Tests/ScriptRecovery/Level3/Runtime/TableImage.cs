using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// An image that consists of one piece of data, for example an unwind table.
/// </summary>
internal sealed class TableImage : INativeImage
{
	private readonly BinaryBuilder data;

	public NativePlatform Platform { get; }

	public ulong BaseAddress { get; }

	public CodeRange? UnwindTable { get; }

	/// <param name="platform">The platform.</param>
	/// <param name="data">The data, whose first byte is at the base address.</param>
	/// <param name="baseAddress">The base address.</param>
	/// <param name="unwindTable">The place of the unwind table.</param>
	public TableImage(NativePlatform platform, BinaryBuilder data, ulong baseAddress = 0, CodeRange? unwindTable = null)
	{
		this.data = data;
		Platform = platform;
		BaseAddress = baseAddress;
		UnwindTable = unwindTable;
	}

	public bool TryRead(ulong address, Span<byte> destination)
	{
		ReadOnlySpan<byte> content = data.GetContent();
		if (address < BaseAddress || address - BaseAddress + (ulong)destination.Length > (ulong)content.Length)
		{
			return false;
		}
		content.Slice((int)(address - BaseAddress), destination.Length).CopyTo(destination);
		return true;
	}

	public bool IsExecutable(ulong address)
	{
		return false;
	}

	public bool IsReadOnly(ulong address, int length)
	{
		return false;
	}
}
