namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The registers, flags and memory before or after some instructions.
/// </summary>
internal sealed class HostValues
{
	public const int RegisterCount = 16;

	/// <summary>
	/// The general registers in the order of their numbers, which is <c>rax</c>, <c>rcx</c>, <c>rdx</c>, <c>rbx</c>, <c>rsp</c>,
	/// <c>rbp</c>, <c>rsi</c>, <c>rdi</c> and then <c>r8</c> to <c>r15</c>.
	/// </summary>
	public ulong[] General { get; } = new ulong[RegisterCount];

	/// <summary>
	/// The <c>xmm</c> registers.
	/// </summary>
	public UInt128[] Vectors { get; } = new UInt128[RegisterCount];

	/// <summary>
	/// The status flags at their positions in the flags register.
	/// </summary>
	public ulong Flags { get; set; }

	/// <summary>
	/// The memory that <c>r14</c> points to.
	/// </summary>
	public byte[] Memory { get; } = new byte[HostProcessor.MemorySize];
}
