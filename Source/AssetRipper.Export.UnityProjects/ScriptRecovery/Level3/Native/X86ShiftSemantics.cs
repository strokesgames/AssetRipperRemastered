using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Shifts and rotations.
/// </summary>
/// <remarks>
/// The processor masks the count by 63 for 64-bit operands and by 31 for all others, so a byte can be shifted by 20. If the masked
/// count is zero, no flag changes.
/// </remarks>
internal static class X86ShiftSemantics
{
	private const int CountWidth = 8;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(InstructionContext context)
	{
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Shl or Mnemonic.Sal or Mnemonic.Shr or Mnemonic.Sar:
				Shift(context);
				return true;
			case Mnemonic.Rol or Mnemonic.Ror:
				Rotate(context);
				return true;
			case Mnemonic.Shld or Mnemonic.Shrd when context.GetWidth(0) > 16:
				ShiftDouble(context);
				return true;
			default:
				return false;
		}
	}

	private static void Shift(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		Term value = context.Read(0);
		int width = value.Width;
		Term count = ReadCount(context, 1);
		bool isRight = context.Instruction.Mnemonic is Mnemonic.Shr or Mnemonic.Sar;
		bool isSigned = context.Instruction.Mnemonic is Mnemonic.Sar;
		Term result = isSigned ? terms.ShiftRightSigned(value, count) : isRight ? terms.ShiftRight(value, count) : terms.ShiftLeft(value, count);
		// The last bit shifted out is found by shifting with one more bit on the side where it leaves.
		Lazy<Term> carry = NativeFlags.Defer(() =>
		{
			Term isDefined = isSigned ? terms.True : terms.Less(false, count, terms.Constant((UInt128)width, CountWidth));
			Term lastBit;
			if (isRight)
			{
				Term wide = terms.Concat(value, terms.False);
				lastBit = terms.Truncate(isSigned ? terms.ShiftRightSigned(wide, count) : terms.ShiftRight(wide, count), 1);
			}
			else
			{
				lastBit = terms.Extract(terms.ShiftLeft(terms.ZeroExtend(value, width + 1), count), width, 1);
			}
			return terms.IfThenElse(isDefined, lastBit, terms.Undefined(1));
		});
		// The overflow flag only has a meaning for a shift by one bit.
		Lazy<Term> overflow = NativeFlags.Defer(() =>
		{
			Term changed = isSigned ? terms.False
				: isRight ? NativeFlags.GetSign(terms, value)
				: terms.Xor(NativeFlags.GetSign(terms, result), NativeFlags.GetSign(terms, value));
			return terms.IfThenElse(IsOne(terms, count), changed, terms.Undefined(1));
		});
		context.Write(0, result);
		context.State.Flags = NativeFlags.Choose(terms, terms.IsZero(count), context.State.Flags, NativeFlags.FromResult(terms, result, carry, overflow));
	}

	private static void Rotate(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		Term value = context.Read(0);
		int width = value.Width;
		Term count = ReadCount(context, 1);
		Term distance = terms.And(count, terms.Constant((UInt128)(width - 1), CountWidth));
		Term rest = terms.Subtract(terms.Constant((UInt128)width, CountWidth), distance);
		bool isRight = context.Instruction.Mnemonic is Mnemonic.Ror;
		// For a distance of zero the second part is shifted out completely.
		Term result = isRight
			? terms.Or(terms.ShiftRight(value, distance), terms.ShiftLeft(value, rest))
			: terms.Or(terms.ShiftLeft(value, distance), terms.ShiftRight(value, rest));
		NativeFlags old = context.State.Flags;
		NativeFlags changed = old.WithCarryAndOverflow(
			() => isRight ? NativeFlags.GetSign(terms, result) : terms.Truncate(result, 1),
			() =>
			{
				Term other = isRight ? terms.Extract(result, width - 2, 1) : terms.Truncate(result, 1);
				return terms.IfThenElse(IsOne(terms, count), terms.Xor(NativeFlags.GetSign(terms, result), other), terms.Undefined(1));
			});
		context.Write(0, result);
		context.State.Flags = NativeFlags.Choose(terms, terms.IsZero(count), old, changed);
	}

	/// <summary>
	/// Shifts and fills the free bits from another register.
	/// </summary>
	private static void ShiftDouble(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		Term value = context.Read(0);
		Term filler = context.Read(1);
		int width = value.Width;
		Term count = ReadCount(context, 2);
		Term rest = terms.Subtract(terms.Constant((UInt128)width, CountWidth), count);
		bool isRight = context.Instruction.Mnemonic is Mnemonic.Shrd;
		Term result = isRight
			? terms.Or(terms.ShiftRight(value, count), terms.ShiftLeft(filler, rest))
			: terms.Or(terms.ShiftLeft(value, count), terms.ShiftRight(filler, rest));
		Lazy<Term> carry = NativeFlags.Defer(() => isRight
			? terms.Truncate(terms.ShiftRight(terms.Concat(value, terms.False), count), 1)
			: terms.Extract(terms.ShiftLeft(terms.ZeroExtend(value, width + 1), count), width, 1));
		Lazy<Term> overflow = NativeFlags.Defer(() => terms.IfThenElse(IsOne(terms, count),
			terms.Xor(NativeFlags.GetSign(terms, result), NativeFlags.GetSign(terms, value)),
			terms.Undefined(1)));
		context.Write(0, result);
		context.State.Flags = NativeFlags.Choose(terms, terms.IsZero(count), context.State.Flags, NativeFlags.FromResult(terms, result, carry, overflow));
	}

	private static Term ReadCount(InstructionContext context, int operand)
	{
		TermFactory terms = context.Terms;
		Term count = context.Instruction.GetOpKind(operand) is OpKind.Register
			? context.Read(operand)
			: terms.Constant(context.Instruction.GetImmediate(operand), CountWidth);
		return terms.And(count, terms.Constant(context.GetWidth(0) == 64 ? 63u : 31u, CountWidth));
	}

	private static Term IsOne(TermFactory terms, Term count)
	{
		return terms.Equal(count, terms.Constant(UInt128.One, CountWidth));
	}
}
