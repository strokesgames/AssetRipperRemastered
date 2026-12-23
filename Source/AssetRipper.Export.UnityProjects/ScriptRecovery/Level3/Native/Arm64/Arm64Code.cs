using Iced.Intel;
using System.Numerics;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// An instruction of ARM64: four bytes with the names that the manual gives to the bits.
/// </summary>
/// <remarks>
/// A field only has a meaning for the operations that have it. Nothing here checks that.
/// </remarks>
/// <param name="Address">The address.</param>
/// <param name="Word">The four bytes.</param>
/// <param name="Operation">What <see cref="Arm64Decoder"/> says about them.</param>
internal readonly record struct Arm64Code(ulong Address, uint Word, Arm64Operation Operation)
{
	/// <summary>
	/// The number of bytes of every instruction.
	/// </summary>
	public const int Size = 4;

	/// <summary>
	/// The number of a register that stands for the stack pointer in some places and for zero in all others.
	/// </summary>
	public const int StackPointerOrZero = 31;

	private const ulong PageMask = 0xFFF;

	/// <summary>
	/// The register that gets the result, or the first one that a load or store moves.
	/// </summary>
	public int Rd => Get(0, 5);

	/// <summary>
	/// The first operand, or the register with an address.
	/// </summary>
	public int Rn => Get(5, 5);

	/// <summary>
	/// The third operand, or the second register that a load or store moves.
	/// </summary>
	public int Ra => Get(10, 5);

	/// <summary>
	/// The second operand.
	/// </summary>
	public int Rm => Get(16, 5);

	/// <summary>
	/// Whether an instruction on general registers uses 64 bits of them.
	/// </summary>
	public bool Is64Bit => Has(31);

	/// <summary>
	/// The number of bits that an instruction on general registers uses.
	/// </summary>
	public int Width => Is64Bit ? 64 : 32;

	/// <summary>
	/// The number of bits of the floating-point numbers that an instruction uses.
	/// </summary>
	public int FloatWidth => Has(22) ? 64 : 32;

	/// <summary>
	/// The number of bits that an instruction on lanes uses of its registers.
	/// </summary>
	public int VectorWidth => Has(30) ? 128 : 64;

	/// <summary>
	/// A name for messages. The vector classes say which operation of the class it is.
	/// </summary>
	public string Name => Operation switch
	{
		Arm64Operation.Unknown => $"arm64 {Word:x8}",
		>= Arm64Operation.VectorImmediate => $"{Operation} {Get(29, 1)} {Get(22, 2)} {Get(11, 5):b5}",
		_ => Operation.ToString(),
	};

	/// <summary>
	/// The condition of a jump, or of an instruction that chooses.
	/// </summary>
	public Arm64Condition Condition => (Arm64Condition)(Operation is Arm64Operation.JumpIf ? Get(0, 4) : Get(12, 4));

	/// <summary>
	/// What happens after the instruction.
	/// </summary>
	public FlowControl FlowControl => Operation switch
	{
		Arm64Operation.Jump => FlowControl.UnconditionalBranch,
		Arm64Operation.JumpIf or Arm64Operation.JumpIfZero or Arm64Operation.JumpIfBit => FlowControl.ConditionalBranch,
		Arm64Operation.JumpToRegister => FlowControl.IndirectBranch,
		Arm64Operation.Call => FlowControl.Call,
		Arm64Operation.CallRegister => FlowControl.IndirectCall,
		Arm64Operation.Return => FlowControl.Return,
		Arm64Operation.Trap => FlowControl.Exception,
		Arm64Operation.SystemCall => FlowControl.Interrupt,
		_ => FlowControl.Next,
	};

	/// <summary>
	/// Whether the instruction is a jump or a call to <see cref="Target"/>.
	/// </summary>
	public bool HasTarget => Operation is Arm64Operation.Jump or Arm64Operation.Call or Arm64Operation.JumpIf or Arm64Operation.JumpIfZero or Arm64Operation.JumpIfBit;

	/// <summary>
	/// The address that a jump, a call, <c>adr</c>, <c>adrp</c> or a load with a literal means.
	/// </summary>
	public ulong Target => Operation switch
	{
		Arm64Operation.Jump or Arm64Operation.Call => Move(Address, GetSigned(0, 26) * Size),
		Arm64Operation.JumpIfBit => Move(Address, GetSigned(5, 14) * Size),
		Arm64Operation.Address => Move(Address, (GetSigned(5, 19) << 2) | (long)Get(29, 2)),
		Arm64Operation.PageAddress => Move(Address & ~PageMask, ((GetSigned(5, 19) << 2) | (long)Get(29, 2)) * (long)(PageMask + 1)),
		_ => Move(Address, GetSigned(5, 19) * Size),
	};

	/// <summary>
	/// The number of a hint.
	/// </summary>
	public int HintNumber => Get(5, 7);

	/// <summary>
	/// The number that an addition or subtraction adds, without its sign.
	/// </summary>
	public uint AddedImmediate => (uint)Get(10, 12) << (Has(22) ? 12 : 0);

	/// <summary>
	/// The mask of a logical operation, repeated over 64 bits.
	/// </summary>
	public ulong Mask => TryDecodeMask(Word, out ulong mask) ? mask : throw new InvalidOperationException("The instruction has no mask.");

	/// <summary>
	/// Whether a load or a store moves vector registers.
	/// </summary>
	public bool IsVectorAccess => Has(26);

	/// <summary>
	/// The number of bytes that a load or a store moves for each register.
	/// </summary>
	public int AccessSize => Operation switch
	{
		Arm64Operation.LoadPair or Arm64Operation.StorePair => (Has(26) ? 4 : Is64Bit ? 8 : 4) << (Has(26) ? Get(30, 2) : 0),
		Arm64Operation.LoadSignedPair or Arm64Operation.LoadSignedLiteral => 4,
		Arm64Operation.LoadLiteral => 4 << Get(30, 2),
		_ when Has(26) && Has(23) && Operation is Arm64Operation.Load or Arm64Operation.Store => 16,
		_ => 1 << Get(30, 2),
	};

	/// <summary>
	/// The number of bits that a load with a sign fills. The rest of the register becomes zero.
	/// </summary>
	public int SignedLoadWidth => Operation is Arm64Operation.LoadSigned && Has(22) ? 32 : 64;

	/// <summary>
	/// How a load or a store finds its address.
	/// </summary>
	public Arm64Addressing Addressing
	{
		get
		{
			if (Operation is Arm64Operation.LoadPair or Arm64Operation.StorePair or Arm64Operation.LoadSignedPair)
			{
				return Get(23, 2) switch
				{
					1 => Arm64Addressing.PostIndexed,
					3 => Arm64Addressing.PreIndexed,
					_ => Arm64Addressing.Offset,
				};
			}
			if (Operation is not (Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.Store or Arm64Operation.Prefetch) || Has(24))
			{
				return Arm64Addressing.Offset;
			}
			return Has(21) ? Arm64Addressing.Register : Get(10, 2) switch
			{
				1 => Arm64Addressing.PostIndexed,
				3 => Arm64Addressing.PreIndexed,
				_ => Arm64Addressing.Offset,
			};
		}
	}

	/// <summary>
	/// The number that a load or a store adds to the register with the address.
	/// </summary>
	public int Offset => Operation switch
	{
		Arm64Operation.LoadPair or Arm64Operation.StorePair or Arm64Operation.LoadSignedPair => (int)GetSigned(15, 7) * AccessSize,
		Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.Store => Has(24) ? Get(10, 12) * AccessSize : (int)GetSigned(12, 9),
		_ => 0,
	};

	/// <summary>
	/// How the second register is extended before it is added: the lowest two bits say the size, the highest one whether it has a sign.
	/// </summary>
	public int Extension => Get(13, 3);

	/// <summary>
	/// The number of bits by which a load or a store shifts the second register of its address.
	/// </summary>
	public int IndexShift => Has(12) ? BitOperations.Log2((uint)AccessSize) : 0;

	/// <summary>
	/// Reads an instruction.
	/// </summary>
	public static Arm64Code Decode(ulong address, uint word)
	{
		return new Arm64Code(address, word, Arm64Decoder.Classify(word));
	}

	/// <summary>
	/// Some bits as a number without a sign.
	/// </summary>
	public int Get(int low, int count)
	{
		return (int)((Word >> low) & ((1u << count) - 1));
	}

	/// <summary>
	/// Some bits as a number with a sign.
	/// </summary>
	public long GetSigned(int low, int count)
	{
		return ((long)Word << (64 - low - count)) >> (64 - count);
	}

	/// <summary>
	/// Whether a bit is set.
	/// </summary>
	public bool Has(int bit)
	{
		return ((Word >> bit) & 1) != 0;
	}

	/// <summary>
	/// Reads the mask of a logical operation with an immediate: a run of ones in 2 to 64 bits, rotated to the right and repeated.
	/// </summary>
	/// <param name="word">The instruction.</param>
	/// <param name="mask">The mask over 64 bits.</param>
	/// <returns>Whether the bits stand for a mask.</returns>
	public static bool TryDecodeMask(uint word, out ulong mask)
	{
		mask = 0;
		uint isWide = (word >> 22) & 1;
		uint rotation = (word >> 16) & 0x3F;
		uint ones = (word >> 10) & 0x3F;
		uint pattern = (isWide << 6) | (~ones & 0x3F);
		if (pattern < 2 || (isWide != 0 && word >> 31 == 0))
		{
			return false;
		}
		int size = 1 << BitOperations.Log2(pattern);
		uint levels = (uint)size - 1;
		if ((ones & levels) == levels)
		{
			return false;
		}
		int count = (int)(ones & levels) + 1;
		int distance = (int)(rotation & levels);
		ulong element = (1UL << count) - 1;
		ulong all = size == 64 ? ulong.MaxValue : (1UL << size) - 1;
		element = distance == 0 ? element : ((element >> distance) | (element << (size - distance))) & all;
		for (int i = 0; i < 64; i += size)
		{
			mask |= element << i;
		}
		return true;
	}

	private static ulong Move(ulong address, long distance)
	{
		return unchecked(address + (ulong)distance);
	}
}
