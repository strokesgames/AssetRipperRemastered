using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The instructions on general registers. Shifts and rotations are in <see cref="X86ShiftSemantics"/>.
/// </summary>
internal static class X86IntegerSemantics
{
	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Nop or Mnemonic.Endbr64 or Mnemonic.Prefetchnta or Mnemonic.Prefetcht0 or Mnemonic.Prefetcht1 or Mnemonic.Prefetcht2 or Mnemonic.Prefetchw:
				return true;
			case Mnemonic.Mov:
				context.Write(0, context.Read(1));
				return true;
			case Mnemonic.Movzx:
				context.Write(0, terms.ZeroExtend(context.Read(1), context.GetWidth(0)));
				return true;
			case Mnemonic.Movsx or Mnemonic.Movsxd:
				context.Write(0, terms.SignExtend(context.Read(1), context.GetWidth(0)));
				return true;
			case Mnemonic.Lea:
				context.Write(0, terms.Truncate(context.GetAddress(), context.GetWidth(0)));
				return true;
			case Mnemonic.Xchg:
				Term first = context.Read(0);
				Term second = context.Read(1);
				context.Write(0, second);
				context.Write(1, first);
				return true;
			case Mnemonic.Push when context.GetWidth(0) == 64:
				context.Push(context.Read(0));
				return true;
			case Mnemonic.Pop when context.Instruction.Op0Kind is OpKind.Register && context.GetWidth(0) == 64:
				context.Write(0, context.Pop());
				return true;
			case Mnemonic.Leave when context.Instruction.Code is Code.Leaveq:
				context.State.Write(Register.RSP, context.State.Read(Register.RBP));
				context.State.Write(Register.RBP, context.Pop());
				return true;
			case Mnemonic.Bswap when context.GetWidth(0) > 16:
				SwapBytes(context);
				return true;
			case Mnemonic.Cbw:
				Extend(context, Register.AL, Register.AX);
				return true;
			case Mnemonic.Cwde:
				Extend(context, Register.AX, Register.EAX);
				return true;
			case Mnemonic.Cdqe:
				Extend(context, Register.EAX, Register.RAX);
				return true;
			case Mnemonic.Cwd:
				FillWithSign(context, Register.AX, Register.DX);
				return true;
			case Mnemonic.Cdq:
				FillWithSign(context, Register.EAX, Register.EDX);
				return true;
			case Mnemonic.Cqo:
				FillWithSign(context, Register.RAX, Register.RDX);
				return true;
			case >= Mnemonic.Seta and <= Mnemonic.Sets when context.Instruction.ConditionCode is not ConditionCode.None:
				context.Write(0, terms.ZeroExtend(GetCondition(context), 8));
				return true;
			case >= Mnemonic.Cmova and <= Mnemonic.Cmovs when context.Instruction.ConditionCode is not ConditionCode.None:
				context.Write(0, terms.IfThenElse(GetCondition(context), context.Read(1), context.Read(0)));
				return true;
			default:
				return TryCompute(context) || X86ShiftSemantics.TryExecute(context);
		}
	}

	private static bool TryCompute(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		NativeState state = context.State;
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Add:
			{
				(Term a, Term b) = (context.Read(0), context.Read(1));
				Term sum = terms.Add(a, b);
				Finish(context, sum, NativeFlags.Add(terms, a, b, sum));
				return true;
			}
			case Mnemonic.Adc:
			{
				(Term a, Term b, Term carry) = (context.Read(0), context.Read(1), state.Flags.Carry);
				Term sum = terms.Add(terms.Add(a, b), terms.ZeroExtend(carry, a.Width));
				Finish(context, sum, NativeFlags.AddWithCarry(terms, a, b, carry, sum));
				return true;
			}
			case Mnemonic.Sub:
			{
				(Term a, Term b) = (context.Read(0), context.Read(1));
				Finish(context, terms.Subtract(a, b), NativeFlags.Compare(terms, a, b));
				return true;
			}
			case Mnemonic.Sbb:
			{
				(Term a, Term b, Term carry) = (context.Read(0), context.Read(1), state.Flags.Carry);
				Term difference = terms.Subtract(terms.Subtract(a, b), terms.ZeroExtend(carry, a.Width));
				Finish(context, difference, NativeFlags.SubtractWithBorrow(terms, a, b, carry, difference));
				return true;
			}
			case Mnemonic.Cmp:
				state.Flags = NativeFlags.Compare(terms, context.Read(0), context.Read(1));
				return true;
			case Mnemonic.Test:
				state.Flags = NativeFlags.Logic(terms, terms.And(context.Read(0), context.Read(1)));
				return true;
			case Mnemonic.Inc or Mnemonic.Dec:
			{
				// These keep the carry flag, and the others are those of comparing with the opposite of the number added.
				Term a = context.Read(0);
				Term one = terms.SignedConstant(context.Instruction.Mnemonic is Mnemonic.Dec ? 1 : -1, a.Width);
				NativeFlags old = state.Flags;
				Finish(context, terms.Subtract(a, one), NativeFlags.Compare(terms, a, one).WithCarry(() => old.Carry));
				return true;
			}
			case Mnemonic.Neg:
			{
				Term a = context.Read(0);
				Finish(context, terms.Negate(a), NativeFlags.Compare(terms, terms.Constant(UInt128.Zero, a.Width), a));
				return true;
			}
			case Mnemonic.Not:
				context.Write(0, terms.Complement(context.Read(0)));
				return true;
			case Mnemonic.And:
				FinishLogic(context, terms.And(context.Read(0), context.Read(1)));
				return true;
			case Mnemonic.Or:
				FinishLogic(context, terms.Or(context.Read(0), context.Read(1)));
				return true;
			case Mnemonic.Xor:
				FinishLogic(context, terms.Xor(context.Read(0), context.Read(1)));
				return true;
			case Mnemonic.Imul when context.Instruction.OpCount > 1:
			{
				(Term a, Term b) = context.Instruction.OpCount == 3 ? (context.Read(1), context.Read(2)) : (context.Read(0), context.Read(1));
				Term product = terms.Multiply(a, b);
				int wide = a.Width * 2;
				Finish(context, product, NativeFlags.Multiply(terms, () =>
					terms.Not(terms.Equal(terms.Multiply(terms.SignExtend(a, wide), terms.SignExtend(b, wide)), terms.SignExtend(product, wide)))));
				return true;
			}
			case Mnemonic.Imul or Mnemonic.Mul:
				MultiplyWide(context);
				return true;
			case Mnemonic.Bt or Mnemonic.Bts or Mnemonic.Btr or Mnemonic.Btc:
				TestBit(context);
				return true;
			default:
				return false;
		}
	}

	private static Term GetCondition(InstructionContext context)
	{
		return X86Conditions.Get(context.Terms, context.State.Flags, context.Instruction.ConditionCode);
	}

	private static void Finish(InstructionContext context, Term result, NativeFlags flags)
	{
		context.Write(0, result);
		context.State.Flags = flags;
	}

	private static void FinishLogic(InstructionContext context, Term result)
	{
		Finish(context, result, NativeFlags.Logic(context.Terms, result));
	}

	private static void Extend(InstructionContext context, Register source, Register destination)
	{
		context.State.Write(destination, context.Terms.SignExtend(context.State.Read(source), destination.GetSize() * 8));
	}

	private static void FillWithSign(InstructionContext context, Register source, Register destination)
	{
		Term sign = NativeFlags.GetSign(context.Terms, context.State.Read(source));
		context.State.Write(destination, context.Terms.SignExtend(sign, destination.GetSize() * 8));
	}

	private static void SwapBytes(InstructionContext context)
	{
		Term value = context.Read(0);
		List<Term> parts = [];
		for (int i = 0; i < value.Width; i += 8)
		{
			parts.Add(context.Terms.Extract(value, i, 8));
		}
		context.Write(0, context.Terms.Concat([.. parts]));
	}

	/// <summary>
	/// Multiplies the accumulator and stores the whole product in two registers, or in <c>ax</c> for bytes.
	/// </summary>
	private static void MultiplyWide(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		bool isSigned = context.Instruction.Mnemonic is Mnemonic.Imul;
		Term b = context.Read(0);
		int width = b.Width;
		(Register low, Register high) = GetAccumulator(width);
		Term a = context.State.Read(low);
		Term lowProduct = terms.Multiply(a, b);
		Term highProduct = terms.MultiplyHigh(isSigned, a, b);
		context.State.Write(low, lowProduct);
		context.State.Write(high, highProduct);
		context.State.Flags = NativeFlags.Multiply(terms, () =>
		{
			Term expected = isSigned ? terms.SignExtend(NativeFlags.GetSign(terms, lowProduct), width) : terms.Constant(UInt128.Zero, width);
			return terms.Not(terms.Equal(highProduct, expected));
		});
	}

	/// <summary>
	/// The registers of a wide product or dividend: the lower and the upper half.
	/// </summary>
	public static (Register Low, Register High) GetAccumulator(int width)
	{
		return width switch
		{
			8 => (Register.AL, Register.AH),
			16 => (Register.AX, Register.DX),
			32 => (Register.EAX, Register.EDX),
			64 => (Register.RAX, Register.RDX),
			_ => throw new ArgumentOutOfRangeException(nameof(width), width, null),
		};
	}

	/// <summary>
	/// Copies a bit to the carry flag and maybe changes it.
	/// </summary>
	private static void TestBit(InstructionContext context)
	{
		if (context.Instruction.Op0Kind is OpKind.Memory && context.Instruction.Op1Kind is OpKind.Register)
		{
			// The number of the bit can then be outside the operand.
			throw context.Unsupported();
		}
		TermFactory terms = context.Terms;
		Term value = context.Read(0);
		Term index = terms.And(context.Read(1), terms.Constant((UInt128)(value.Width - 1), value.Width));
		Term bit = terms.Truncate(terms.ShiftRight(value, index), 1);
		Term mask = terms.ShiftLeft(terms.Constant(UInt128.One, value.Width), index);
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Bts:
				context.Write(0, terms.Or(value, mask));
				break;
			case Mnemonic.Btr:
				context.Write(0, terms.And(value, terms.Complement(mask)));
				break;
			case Mnemonic.Btc:
				context.Write(0, terms.Xor(value, mask));
				break;
		}
		NativeFlags old = context.State.Flags;
		context.State.Flags = NativeFlags.Create(terms, bit, old.Zero, terms.Undefined(1), terms.Undefined(1), terms.Undefined(1));
	}
}
