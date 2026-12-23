using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Writes the few ARM64 instructions that handmade functions in the tests need.
/// </summary>
/// <remarks>
/// Registers are numbers. Number 31 is the stack pointer or zero, as in the instructions themselves.
/// </remarks>
internal sealed class Arm64Assembler(ulong start)
{
	private const int Zero = 31;
	private readonly List<uint> words = [];
	private readonly Dictionary<string, int> labels = [];
	private readonly List<(int Position, string Label)> jumps = [];

	/// <summary>
	/// The address of the next instruction.
	/// </summary>
	public ulong Position => start + (ulong)words.Count * 4;

	/// <summary>
	/// The code, once all labels are known.
	/// </summary>
	public byte[] ToArray()
	{
		byte[] bytes = new byte[words.Count * 4];
		foreach ((int position, string label) in jumps)
		{
			words[position] |= Distance(words[position], (labels[label] - position) * 4L);
		}
		for (int i = 0; i < words.Count; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
		}
		return bytes;
	}

	/// <summary>
	/// Writes any instruction.
	/// </summary>
	public Arm64Assembler Word(uint word)
	{
		words.Add(word);
		return this;
	}

	public Arm64Assembler Label(string name)
	{
		labels.Add(name, words.Count);
		return this;
	}

	/// <summary><c>brk #1</c></summary>
	public Arm64Assembler Trap()
	{
		return Word(0xD4200020);
	}

	public Arm64Assembler Ret()
	{
		return Word(0xD65F03C0);
	}

	/// <summary><c>dmb ish</c></summary>
	public Arm64Assembler Barrier()
	{
		return Word(0xD5033BBF);
	}

	public Arm64Assembler Br(int n)
	{
		return Word(0xD61F0000 | Field(n, 5));
	}

	public Arm64Assembler Blr(int n)
	{
		return Word(0xD63F0000 | Field(n, 5));
	}

	public Arm64Assembler Bl(ulong target)
	{
		return Word(0x94000000 | Distance(0x94000000, Relative(target)));
	}

	public Arm64Assembler B(ulong target)
	{
		return Word(0x14000000 | Distance(0x14000000, Relative(target)));
	}

	public Arm64Assembler B(string label)
	{
		return Jump(0x14000000, label);
	}

	/// <summary><c>b.eq</c>, <c>b.ne</c> and so on, by the number of the condition.</summary>
	public Arm64Assembler BIf(int condition, string label)
	{
		return Jump(0x54000000 | (uint)condition, label);
	}

	public Arm64Assembler Cbz(int t, string label, bool isWide = true)
	{
		return Jump((isWide ? 0xB4000000 : 0x34000000) | (uint)t, label);
	}

	public Arm64Assembler Cbnz(int t, string label, bool isWide = true)
	{
		return Jump((isWide ? 0xB5000000 : 0x35000000) | (uint)t, label);
	}

	/// <summary><c>tbz</c> or <c>tbnz</c> for a bit of a <c>w</c> register.</summary>
	public Arm64Assembler TestBit(int t, int bit, bool isSet, string label)
	{
		return Jump(0x36000000 | (isSet ? 0x01000000u : 0) | Field(bit, 19) | (uint)t, label);
	}

	/// <summary><c>mov xd, xm</c></summary>
	public Arm64Assembler Mov(int d, int m)
	{
		return Word(0xAA0003E0 | Field(m, 16) | (uint)d);
	}

	/// <summary><c>mov wd, #value</c></summary>
	public Arm64Assembler MovImmediate(int d, int value)
	{
		return Word(0x52800000 | Field(value, 5) | (uint)d);
	}

	/// <summary><c>add xd|sp, xn|sp, #value</c></summary>
	public Arm64Assembler Add(int d, int n, int value)
	{
		return Word((value < 0 ? 0xD1000000 : 0x91000000) | Field(Math.Abs(value), 10) | Field(n, 5) | (uint)d);
	}

	/// <summary>Writes the address of something in the binary to a register, with two instructions.</summary>
	public Arm64Assembler Address(int d, ulong address)
	{
		return Page(d, address).Add(d, d, (int)(address & 0xFFF));
	}

	public Arm64Assembler Page(int d, ulong address)
	{
		uint pages = unchecked((uint)(((long)(address >> 12) - (long)(Position >> 12)) & 0x1FFFFF));
		return Word(0x90000000 | ((pages & 3) << 29) | ((pages >> 2) << 5) | (uint)d);
	}

	/// <summary><c>ldr xt, [xn, #offset]</c></summary>
	public Arm64Assembler Ldr(int t, int n, int offset = 0)
	{
		return Word(0xF9400000 | Field(offset / 8, 10) | Field(n, 5) | (uint)t);
	}

	/// <summary><c>ldr wt, [xn, #offset]</c></summary>
	public Arm64Assembler LdrW(int t, int n, int offset = 0)
	{
		return Word(0xB9400000 | Field(offset / 4, 10) | Field(n, 5) | (uint)t);
	}

	/// <summary><c>ldrb wt, [xn, #offset]</c></summary>
	public Arm64Assembler Ldrb(int t, int n, int offset = 0)
	{
		return Word(0x39400000 | Field(offset, 10) | Field(n, 5) | (uint)t);
	}

	/// <summary><c>str xt, [xn, #offset]</c></summary>
	public Arm64Assembler Str(int t, int n, int offset = 0)
	{
		return Word(0xF9000000 | Field(offset / 8, 10) | Field(n, 5) | (uint)t);
	}

	/// <summary><c>str wt, [xn, #offset]</c></summary>
	public Arm64Assembler StrW(int t, int n, int offset = 0)
	{
		return Word(0xB9000000 | Field(offset / 4, 10) | Field(n, 5) | (uint)t);
	}

	/// <summary><c>strb wt, [xn, #offset]</c></summary>
	public Arm64Assembler Strb(int t, int n, int offset = 0)
	{
		return Word(0x39000000 | Field(offset, 10) | Field(n, 5) | (uint)t);
	}

	/// <summary><c>stp x30, x19, [sp, #-16]!</c></summary>
	public Arm64Assembler Enter()
	{
		return Word(0xA9BF4FFE);
	}

	/// <summary><c>ldp x30, x19, [sp], #16</c></summary>
	public Arm64Assembler Leave()
	{
		return Word(0xA8C14FFE);
	}

	/// <summary><c>cmp xn, #0</c></summary>
	public Arm64Assembler CompareWithZero(int n)
	{
		return Word(0xF1000000 | Field(n, 5) | Zero);
	}

	private Arm64Assembler Jump(uint word, string label)
	{
		jumps.Add((words.Count, label));
		return Word(word);
	}

	private long Relative(ulong target)
	{
		return (long)target - (long)Position;
	}

	/// <summary>
	/// The bits for the distance of a jump, whose place depends on the instruction.
	/// </summary>
	private static uint Distance(uint word, long distance)
	{
		long count = distance / 4;
		return (word >> 26 & 0x1F) == 5 ? (uint)(count & 0x3FFFFFF)
			: (word >> 25 & 0x3F) == 0x1B ? (uint)(count & 0x3FFF) << 5
			: (uint)(count & 0x7FFFF) << 5;
	}

	private static uint Field(int value, int position)
	{
		return (uint)value << position;
	}
}
