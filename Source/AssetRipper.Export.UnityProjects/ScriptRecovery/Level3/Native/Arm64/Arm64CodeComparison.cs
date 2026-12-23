using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using Iced.Intel;
using System.Buffers.Binary;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Compares two functions in ARM64 code that have blocks at the same places.
/// </summary>
/// <remarks>
/// <para>
/// An address takes two instructions, and copies of a function are at different distances from what they use. So the first instruction,
/// <c>adrp</c>, may differ, and the comparison remembers the two addresses of the register. All other registers have the same values in both
/// functions, because the same instructions have calculated them from the same values.
/// </para>
/// <para>
/// A register with two addresses that are not the same can only be used for one thing: to read or write a variable of one byte that each
/// function has for itself.
/// </para>
/// </remarks>
/// <param name="first">The blocks of one function.</param>
/// <param name="second">The blocks of the other one. Each has as many instructions as the block at the same distance from the start in the first function.</param>
/// <param name="areSameFunctions">Whether two functions that are called do the same.</param>
/// <param name="isSameFlag">Whether two variables of one byte take the place of each other. It is asked about shared ones too.</param>
internal sealed class Arm64CodeComparison(ControlFlowGraph first, ControlFlowGraph second, Func<ulong, ulong, bool> areSameFunctions, Func<ulong, ulong, bool> isSameFlag)
{
	private const uint PageBits = 0x60FFFFE0;
	private const uint LiteralBits = 0x00FFFFE0;
	private const uint CallBits = 0x03FFFFFF;
	private const uint BitTestBits = 0x0007FFE0;
	private const uint OffsetBits = 0x003FFC00;
	private const int RegisterCount = 32;
	private const int FirstTemporary = 8;
	private const int LastTemporary = 18;
	private const int LinkRegister = 30;

	private readonly Dictionary<ulong, Content[]> entries = [];
	private readonly Queue<ulong> pending = new();

	/// <summary>
	/// A number that is the same for all copies of a function, made from its first instructions.
	/// </summary>
	/// <param name="address">Where the function starts.</param>
	/// <param name="bytes">Its first bytes.</param>
	/// <param name="count">The number of instructions that matter at most.</param>
	public static int GetKey(ulong address, ReadOnlySpan<byte> bytes, int count)
	{
		HashCode key = new();
		for (int i = 0; i < count && (i + 1) * Arm64Code.Size <= bytes.Length; i++)
		{
			Arm64Code code = Arm64Code.Decode(address + (ulong)(i * Arm64Code.Size), BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i * Arm64Code.Size)..]));
			key.Add(GetFixedBits(code));
			if (code.FlowControl is FlowControl.Return or FlowControl.UnconditionalBranch or FlowControl.IndirectBranch)
			{
				break;
			}
		}
		return key.ToHashCode();
	}

	/// <summary>
	/// Whether the functions do the same.
	/// </summary>
	public bool AreSame()
	{
		Content[] start = new Content[RegisterCount];
		entries.Add(0, start);
		pending.Enqueue(0);
		// Every pass over a block that changes what is known about the next one makes that less precise, so this ends.
		while (pending.TryDequeue(out ulong distance))
		{
			if (first.FindBlock(first.Address + distance) is not { } block || second.FindBlock(second.Address + distance) is not { } other)
			{
				return false;
			}
			Content[] registers = [.. entries[distance]];
			for (int i = 0; i < block.Instructions.Length; i++)
			{
				if (block.Instructions[i] is not Arm64Instruction a || other.Instructions[i] is not Arm64Instruction b || !AreSame(a, b, registers))
				{
					return false;
				}
			}
			if (first.TryGetInnerTarget(block.Last, out ulong target))
			{
				Enter(target - first.Address, registers);
			}
			if (!first.IsEnd(block.Last))
			{
				Enter(block.End - first.Address, registers);
			}
		}
		return true;
	}

	/// <summary>
	/// The bits of an instruction that do not say where something is.
	/// </summary>
	private static uint GetFixedBits(in Arm64Code code)
	{
		return code.Word & ~(code.Operation switch
		{
			Arm64Operation.Address or Arm64Operation.PageAddress => PageBits,
			Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral or Arm64Operation.JumpIf or Arm64Operation.JumpIfZero => LiteralBits,
			Arm64Operation.Jump or Arm64Operation.Call => CallBits,
			Arm64Operation.JumpIfBit => BitTestBits,
			_ => IsByteAccess(code) ? OffsetBits : 0,
		});
	}

	/// <summary>
	/// Whether an instruction reads or writes one byte at a register and a number.
	/// </summary>
	private static bool IsByteAccess(in Arm64Code code)
	{
		return code.Operation is Arm64Operation.Load or Arm64Operation.Store && !code.IsVectorAccess && code.AccessSize == 1 && code.Has(24);
	}

	private void Enter(ulong distance, Content[] registers)
	{
		if (!entries.TryGetValue(distance, out Content[]? known))
		{
			entries.Add(distance, [.. registers]);
			pending.Enqueue(distance);
			return;
		}
		bool hasChanged = false;
		for (int i = 0; i < RegisterCount; i++)
		{
			Content merged = known[i].Merge(registers[i]);
			hasChanged |= merged != known[i];
			known[i] = merged;
		}
		if (hasChanged)
		{
			pending.Enqueue(distance);
		}
	}

	private bool AreSame(Arm64Instruction firstInstruction, Arm64Instruction secondInstruction, Content[] registers)
	{
		Arm64Code a = firstInstruction.Value;
		Arm64Code b = secondInstruction.Value;
		if (a.Operation != b.Operation || a.Operation is Arm64Operation.Unknown || GetFixedBits(a) != GetFixedBits(b))
		{
			return false;
		}
		if (a.Operation is Arm64Operation.PageAddress)
		{
			Set(registers, a.Rd, new Content(ContentKind.Addresses, a.Target, b.Target));
			return true;
		}
		if (a.HasTarget && !IsSameTarget(firstInstruction, secondInstruction))
		{
			return false;
		}
		bool leaves = a.FlowControl is FlowControl.Call or FlowControl.IndirectCall or FlowControl.Return or FlowControl.IndirectBranch
			|| (a.HasTarget && !first.TryGetInnerTarget(firstInstruction, out _));
		if (leaves && registers.Take(FirstTemporary).Any(r => !r.IsSame))
		{
			// Another function can see these as arguments or as the result.
			return false;
		}
		if (a.Operation is Arm64Operation.Address or Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral && a.Target != b.Target)
		{
			return false;
		}
		if (IsByteAccess(a) && registers[a.Rn] is { Kind: ContentKind.Addresses } content)
		{
			if (!isSameFlag(content.First + (ulong)a.Offset, content.Second + (ulong)b.Offset) || (a.Operation is Arm64Operation.Store && !registers[a.Rd].IsSame))
			{
				return false;
			}
		}
		else if ((!a.HasTarget && a.Operation is not (Arm64Operation.Address or Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral) && a.Word != b.Word)
			|| GetRead(a).Any(r => !registers[r].IsSame))
		{
			return false;
		}
		foreach (NativeRegister register in Arm64Registers.GetWritten(a))
		{
			if (!register.IsVector)
			{
				Set(registers, register.Index, default);
			}
		}
		if (a.FlowControl is FlowControl.Call or FlowControl.IndirectCall)
		{
			// The results are the same. What else the call leaves behind belongs to nobody, and the address to return to is that of the caller.
			registers.AsSpan(0, FirstTemporary).Clear();
			registers.AsSpan(FirstTemporary, LastTemporary - FirstTemporary + 1).Fill(new Content(ContentKind.Unknown, 0, 0));
			registers[LinkRegister] = new Content(ContentKind.Unknown, 0, 0);
		}
		return true;
	}

	private bool IsSameTarget(Arm64Instruction a, Arm64Instruction b)
	{
		bool isInner = first.TryGetInnerTarget(a, out ulong inner);
		if (isInner != second.TryGetInnerTarget(b, out ulong otherInner))
		{
			return false;
		}
		return isInner ? inner - first.Address == otherInner - second.Address : areSameFunctions(a.NearBranchTarget, b.NearBranchTarget);
	}

	/// <summary>
	/// The general registers that an instruction reads, and perhaps some that it does not read.
	/// </summary>
	private static IEnumerable<int> GetRead(Arm64Code code)
	{
		IEnumerable<int> read = code.Operation switch
		{
			Arm64Operation.Address or Arm64Operation.PageAddress or Arm64Operation.MoveZero or Arm64Operation.MoveInverted
				or Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral
				or Arm64Operation.Jump or Arm64Operation.JumpIf or Arm64Operation.Call
				or Arm64Operation.Hint or Arm64Operation.Barrier or Arm64Operation.ReadSystemRegister or Arm64Operation.Trap => [],
			Arm64Operation.JumpIfZero or Arm64Operation.JumpIfBit => [code.Rd],
			Arm64Operation.JumpToRegister or Arm64Operation.CallRegister or Arm64Operation.Return => [code.Rn],
			Arm64Operation.Load or Arm64Operation.LoadSigned => code.Addressing is Arm64Addressing.Register ? [code.Rn, code.Rm] : [code.Rn],
			Arm64Operation.LoadPair or Arm64Operation.LoadSignedPair => [code.Rn],
			Arm64Operation.Store => [code.Rn, .. code.IsVectorAccess ? (int[])[] : [code.Rd], .. code.Addressing is Arm64Addressing.Register ? (int[])[code.Rm] : []],
			Arm64Operation.StorePair => code.IsVectorAccess ? [code.Rn] : [code.Rn, code.Rd, code.Ra],
			Arm64Operation.AddImmediate or Arm64Operation.AndImmediate or Arm64Operation.OrImmediate or Arm64Operation.XorImmediate or Arm64Operation.AndFlagsImmediate
				or Arm64Operation.SignedBitfield or Arm64Operation.UnsignedBitfield => [code.Rn],
			Arm64Operation.And or Arm64Operation.Or or Arm64Operation.Xor or Arm64Operation.AddShifted or Arm64Operation.AddExtended
				or Arm64Operation.Select or Arm64Operation.SelectIncrement or Arm64Operation.SelectInvert or Arm64Operation.SelectNegate => [code.Rn, code.Rm],
			Arm64Operation.FloatFromBits or Arm64Operation.FloatFromBitsHigh or Arm64Operation.FloatFromInteger or Arm64Operation.FloatFromFixed or Arm64Operation.VectorCopy => [code.Rn],
			>= Arm64Operation.FloatMove => [],
			_ => [code.Rd, code.Rn, code.Ra, code.Rm],
		};
		return read.Where(r => r != Arm64Code.StackPointerOrZero);
	}

	private static void Set(Content[] registers, int register, Content content)
	{
		if (register != Arm64Code.StackPointerOrZero)
		{
			registers[register] = content;
		}
	}

	/// <summary>
	/// What is known about a register in the two functions.
	/// </summary>
	private enum ContentKind : byte
	{
		/// <summary>It has the same value in both.</summary>
		Same,
		/// <summary>It has a known address in each.</summary>
		Addresses,
		/// <summary>It can have different values.</summary>
		Unknown,
	}

	/// <param name="Kind">What is known.</param>
	/// <param name="First">The address in the first function.</param>
	/// <param name="Second">The address in the second function.</param>
	private readonly record struct Content(ContentKind Kind, ulong First, ulong Second)
	{
		/// <summary>
		/// Whether both functions certainly have the same value.
		/// </summary>
		public bool IsSame => Kind is ContentKind.Same || (Kind is ContentKind.Addresses && First == Second);

		/// <summary>
		/// What is known if either this or another content is there.
		/// </summary>
		public Content Merge(Content other)
		{
			return this == other ? this : IsSame && other.IsSame ? default : new Content(ContentKind.Unknown, 0, 0);
		}
	}
}
