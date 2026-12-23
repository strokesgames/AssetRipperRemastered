using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// An image made of a few pieces of memory.
/// </summary>
internal sealed class SyntheticImage : INativeImage
{
	private readonly List<Segment> segments = [];

	public NativePlatform Platform { get; }

	public ulong BaseAddress { get; }

	public CodeRange? UnwindTable { get; set; }

	public SyntheticImage(NativePlatform platform, ulong baseAddress)
	{
		Platform = platform;
		BaseAddress = baseAddress;
	}

	/// <summary>
	/// Adds memory. The bytes are not copied, so they can still be changed.
	/// </summary>
	public void Add(ulong address, byte[] bytes, bool isExecutable = false, bool isReadOnly = true)
	{
		segments.Add(new Segment(address, bytes, isExecutable, isReadOnly));
	}

	/// <summary>
	/// Adds code, or replaces what was there.
	/// </summary>
	public void Replace(ulong address, byte[] bytes)
	{
		segments.RemoveAll(s => s.Address == address);
		Add(address, bytes, true);
	}

	/// <summary>
	/// Fills memory with zeros.
	/// </summary>
	public void Clear(ulong address, int length)
	{
		Segment segment = Find(address, length) ?? throw new ArgumentOutOfRangeException(nameof(address));
		segment.Bytes.AsSpan((int)(address - segment.Address), length).Clear();
	}

	public bool TryRead(ulong address, Span<byte> destination)
	{
		if (Find(address, destination.Length) is not { } segment)
		{
			return false;
		}
		segment.Bytes.AsSpan((int)(address - segment.Address), destination.Length).CopyTo(destination);
		return true;
	}

	public bool IsExecutable(ulong address)
	{
		return Find(address, 1) is { IsExecutable: true };
	}

	public bool IsReadOnly(ulong address, int length)
	{
		return Find(address, length) is { IsReadOnly: true };
	}

	private Segment? Find(ulong address, int length)
	{
		return segments.FirstOrDefault(s => address >= s.Address && address + (ulong)length <= s.Address + (ulong)s.Bytes.Length);
	}

	private sealed record Segment(ulong Address, byte[] Bytes, bool IsExecutable, bool IsReadOnly);
}
