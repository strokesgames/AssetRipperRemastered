using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What the instructions that matter to a <see cref="NativeTracer"/> do to a <see cref="TraceState"/>.
/// </summary>
/// <remarks>
/// Only the moves, sums and comparisons that short functions are made of have a meaning here. Every other instruction makes the
/// registers and the memory that it writes undefined.
/// </remarks>
internal static class NativeTraceSemantics
{
	/// <summary>
	/// Executes an instruction of any processor that is no jump, call or return.
	/// </summary>
	public static void Execute(TraceState state, NativeInstruction instruction)
	{
		if (instruction is Arm64Instruction arm64)
		{
			Arm64TraceSemantics.Execute(state, arm64.Value);
		}
		else
		{
			Execute(state, ((X86Instruction)instruction).Value);
		}
	}

	/// <summary>
	/// The condition of a jump, which is undefined if it is not known.
	/// </summary>
	public static Term GetCondition(TraceState state, NativeInstruction jump)
	{
		return jump is Arm64Instruction arm64 ? Arm64TraceSemantics.GetCondition(state, arm64.Value) : GetCondition(state, ((X86Instruction)jump).Value.ConditionCode);
	}

	private static void Execute(TraceState state, in Instruction instruction)
	{
		TermFactory terms = state.Terms;
		if (instruction.Op0Kind is OpKind.Memory && instruction.HasLockPrefix)
		{
			ExecuteLocked(state, instruction);
			return;
		}
		switch (instruction.Mnemonic)
		{
			case Mnemonic.Nop or Mnemonic.Endbr64 or Mnemonic.Prefetchw or Mnemonic.Prefetchnta or Mnemonic.Prefetcht0:
				return;
			case Mnemonic.Mfence:
				state.Events.Add(new NativeBarrier());
				return;
			case Mnemonic.Mov or Mnemonic.Movups or Mnemonic.Movaps or Mnemonic.Movdqu or Mnemonic.Movdqa or Mnemonic.Movupd or Mnemonic.Movapd:
				Write(state, instruction, 0, Read(state, instruction, 1));
				return;
			case Mnemonic.Movzx:
				Write(state, instruction, 0, terms.ZeroExtend(Read(state, instruction, 1), GetWidth(instruction, 0)));
				return;
			case Mnemonic.Movsx or Mnemonic.Movsxd:
				Write(state, instruction, 0, Extend(terms, Read(state, instruction, 1), GetWidth(instruction, 0)));
				return;
			case Mnemonic.Cdqe:
				state.Set(Register.RAX, terms.SignExtend(state.Get(Register.EAX), 64));
				return;
			case Mnemonic.Lea:
				Write(state, instruction, 0, terms.Truncate(GetAddress(state, instruction), GetWidth(instruction, 0)));
				return;
			case Mnemonic.Push:
				Term pushed = Extend(terms, Read(state, instruction, 0), 64);
				state.Set(Register.RSP, terms.Add(state.Get(Register.RSP), terms.SignedConstant(-8, 64)));
				state.Store(state.Get(Register.RSP), pushed);
				return;
			case Mnemonic.Pop:
				Term popped = state.Load(state.Get(Register.RSP), 8);
				state.Set(Register.RSP, terms.Add(state.Get(Register.RSP), terms.Constant(8, 64)));
				Write(state, instruction, 0, popped);
				return;
			case Mnemonic.Cmp:
				state.Comparison = (Read(state, instruction, 0), Read(state, instruction, 1));
				return;
			case Mnemonic.Test:
				Compare(state, terms.And(Read(state, instruction, 0), Read(state, instruction, 1)));
				return;
			case Mnemonic.Add:
				Combine(state, instruction, terms.Add);
				return;
			case Mnemonic.Sub:
				Term left = Read(state, instruction, 0);
				Term right = Read(state, instruction, 1);
				Write(state, instruction, 0, terms.Subtract(left, right));
				state.Comparison = (left, right);
				return;
			case Mnemonic.And:
				Combine(state, instruction, terms.And);
				return;
			case Mnemonic.Or:
				Combine(state, instruction, terms.Or);
				return;
			case Mnemonic.Xor or Mnemonic.Xorps or Mnemonic.Pxor:
				Combine(state, instruction, terms.Xor);
				return;
			case Mnemonic.Not:
				Write(state, instruction, 0, terms.Complement(Read(state, instruction, 0)));
				return;
			case Mnemonic.Shl when instruction.Op1Kind is OpKind.Immediate8:
				Write(state, instruction, 0, terms.ShiftLeft(Read(state, instruction, 0), GetShiftCount(terms, instruction)));
				state.Comparison = null;
				return;
			case Mnemonic.Shr when instruction.Op1Kind is OpKind.Immediate8:
				Write(state, instruction, 0, terms.ShiftRight(Read(state, instruction, 0), GetShiftCount(terms, instruction)));
				state.Comparison = null;
				return;
			default:
				if (instruction.ConditionCode is not ConditionCode.None && instruction.Op0Kind is OpKind.Register)
				{
					ExecuteConditional(state, instruction);
				}
				else
				{
					Forget(state, instruction);
				}
				return;
		}
	}

	/// <summary>
	/// The condition that a jump tests, which is undefined if the flags are not known.
	/// </summary>
	private static Term GetCondition(TraceState state, ConditionCode code)
	{
		TermFactory terms = state.Terms;
		if (state.Comparison is not { } comparison)
		{
			return terms.Undefined(1);
		}
		(Term a, Term b) = comparison;
		return code switch
		{
			ConditionCode.e => terms.Equal(a, b),
			ConditionCode.ne => terms.Not(terms.Equal(a, b)),
			ConditionCode.b => terms.Less(false, a, b),
			ConditionCode.ae => terms.Not(terms.Less(false, a, b)),
			ConditionCode.a => terms.Less(false, b, a),
			ConditionCode.be => terms.Not(terms.Less(false, b, a)),
			ConditionCode.l => terms.Less(true, a, b),
			ConditionCode.ge => terms.Not(terms.Less(true, a, b)),
			ConditionCode.g => terms.Less(true, b, a),
			ConditionCode.le => terms.Not(terms.Less(true, b, a)),
			ConditionCode.s => terms.Less(true, terms.Subtract(a, b), terms.Constant(UInt128.Zero, a.Width)),
			ConditionCode.ns => terms.Not(terms.Less(true, terms.Subtract(a, b), terms.Constant(UInt128.Zero, a.Width))),
			_ => terms.Undefined(1),
		};
	}

	/// <summary>
	/// The address of the memory operand.
	/// </summary>
	private static Term GetAddress(TraceState state, in Instruction instruction)
	{
		TermFactory terms = state.Terms;
		if (instruction.IsIPRelativeMemoryOperand)
		{
			return terms.Constant(instruction.IPRelativeMemoryAddress, 64);
		}
		Term result = terms.Constant(instruction.MemoryDisplacement64, 64);
		if (instruction.MemoryBase is not Register.None)
		{
			result = terms.Add(result, Widen(terms, state.Get(instruction.MemoryBase)));
		}
		if (instruction.MemoryIndex is not Register.None)
		{
			result = terms.Add(result, terms.Scale(Widen(terms, state.Get(instruction.MemoryIndex)), (UInt128)instruction.MemoryIndexScale));
		}
		return result;
	}

	private static Term Read(TraceState state, in Instruction instruction, int operand)
	{
		int width = GetWidth(instruction, operand);
		switch (instruction.GetOpKind(operand))
		{
			case OpKind.Register:
				return state.Get(instruction.GetOpRegister(operand));
			case OpKind.Memory:
				// Thread-local memory is somewhere else.
				return instruction.HasSegmentPrefix() ? state.Terms.Undefined(width) : state.Load(GetAddress(state, instruction), width / 8);
			default:
				return state.Terms.Constant(instruction.GetImmediate(operand), width);
		}
	}

	private static void Write(TraceState state, in Instruction instruction, int operand, Term value)
	{
		if (instruction.GetOpKind(operand) is OpKind.Register)
		{
			state.Set(instruction.GetOpRegister(operand), value);
		}
		else
		{
			state.Store(instruction.HasSegmentPrefix() ? state.Terms.Undefined(64) : GetAddress(state, instruction), value);
		}
	}

	private static void Combine(TraceState state, in Instruction instruction, Func<Term, Term, Term> operation)
	{
		bool isClearing = instruction is { Op0Kind: OpKind.Register, Op1Kind: OpKind.Register } && instruction.Op0Register == instruction.Op1Register
			&& instruction.Mnemonic is Mnemonic.Xor or Mnemonic.Xorps or Mnemonic.Pxor;
		Term result = isClearing
			? state.Terms.Constant(UInt128.Zero, GetWidth(instruction, 0))
			: operation(Read(state, instruction, 0), Read(state, instruction, 1));
		Write(state, instruction, 0, result);
		if (instruction.Mnemonic is Mnemonic.And or Mnemonic.Or or Mnemonic.Xor)
		{
			Compare(state, result);
		}
		else if (instruction.Mnemonic is Mnemonic.Add)
		{
			state.Comparison = null;
		}
	}

	/// <summary>
	/// Sets the flags as a comparison of a value with zero does, which is also how logical operations set them.
	/// </summary>
	private static void Compare(TraceState state, Term value)
	{
		state.Comparison = (value, state.Terms.Constant(UInt128.Zero, value.Width));
	}

	private static void ExecuteConditional(TraceState state, in Instruction instruction)
	{
		Term condition = GetCondition(state, instruction.ConditionCode);
		Term result = instruction.OpCount == 1
			? state.Terms.ZeroExtend(condition, 8)
			: state.Terms.IfThenElse(condition, Read(state, instruction, 1), Read(state, instruction, 0));
		Write(state, instruction, 0, result);
	}

	private static void ExecuteLocked(TraceState state, in Instruction instruction)
	{
		// Changing nothing on the stack is the fastest way to order memory accesses.
		if (instruction.Mnemonic is Mnemonic.Or && instruction.Op1Kind is OpKind.Immediate8to32 or OpKind.Immediate8 && instruction.GetImmediate(1) == 0
			&& instruction.MemoryBase is Register.RSP)
		{
			state.Events.Add(new NativeBarrier());
			state.Comparison = null;
			return;
		}
		// Adding zero is a way to read.
		if (instruction.Mnemonic is Mnemonic.Xadd && Read(state, instruction, 1).IsZero)
		{
			Term value = Read(state, instruction, 0);
			state.Set(instruction.Op1Register, value);
			Compare(state, value);
			return;
		}
		Forget(state, instruction);
	}

	/// <summary>
	/// Makes everything undefined that an instruction writes.
	/// </summary>
	private static void Forget(TraceState state, in Instruction instruction)
	{
		InstructionInfoFactory factory = new();
		InstructionInfo info = factory.GetInfo(instruction);
		Term address = instruction.MemoryBase is Register.None && instruction.MemoryIndex is Register.None && !instruction.IsIPRelativeMemoryOperand
			? state.Terms.Undefined(64)
			: GetAddress(state, instruction);
		foreach (UsedRegister used in info.GetUsedRegisters())
		{
			if (IsWrite(used.Access) && (used.Register.IsGPR() || used.Register.IsVectorRegister()))
			{
				state.Set(used.Register.GetFullRegister(), state.Terms.Undefined(used.Register.IsGPR() ? 64 : 128));
			}
		}
		bool isFirst = true;
		foreach (UsedMemory used in info.GetUsedMemory())
		{
			if (IsWrite(used.Access))
			{
				int size = used.MemorySize.GetSize();
				// Only the first location is the operand. String instructions and the like write elsewhere too.
				state.Store(isFirst && !instruction.HasSegmentPrefix() && size > 0 ? address : state.Terms.Undefined(64), state.Terms.Undefined(int.Clamp(size, 1, 16) * 8));
			}
			isFirst = false;
		}
		if (instruction.RflagsModified != RflagsBits.None)
		{
			state.Comparison = null;
		}
	}

	private static bool IsWrite(OpAccess access)
	{
		return access is OpAccess.Write or OpAccess.CondWrite or OpAccess.ReadWrite or OpAccess.ReadCondWrite;
	}

	private static Term Widen(TermFactory terms, Term value)
	{
		return value.Width == 64 ? value : terms.ZeroExtend(value, 64);
	}

	private static Term Extend(TermFactory terms, Term value, int width)
	{
		return value.Width == width ? value : terms.SignExtend(value, width);
	}

	private static Term GetShiftCount(TermFactory terms, in Instruction instruction)
	{
		int mask = GetWidth(instruction, 0) == 64 ? 63 : 31;
		return terms.Constant((UInt128)(instruction.Immediate8 & mask), 8);
	}

	/// <summary>
	/// The number of bits of an operand. An immediate has the width of the first operand.
	/// </summary>
	private static int GetWidth(in Instruction instruction, int operand)
	{
		return instruction.GetOpKind(operand) switch
		{
			OpKind.Register => instruction.GetOpRegister(operand).GetSize() * 8,
			OpKind.Memory => instruction.MemorySize.GetSize() * 8,
			_ when operand > 0 => GetWidth(instruction, 0),
			_ => 64,
		};
	}

	/// <summary>
	/// Whether an operand is in the memory of the thread.
	/// </summary>
	private static bool HasSegmentPrefix(this in Instruction instruction)
	{
		return instruction.SegmentPrefix is Register.FS or Register.GS;
	}
}
