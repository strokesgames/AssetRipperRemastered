using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The instructions that compute with the integers in the lanes of an <c>xmm</c> register, and those that widen or narrow lanes.
/// </summary>
/// <remarks>
/// SSE has most operations only for some widths, so every instruction is listed with its lane. Compilers use them for structures of
/// several numbers, for conversions, and to choose between two values without a branch.
/// </remarks>
internal static class X86VectorIntegerSemantics
{
	private const int VectorWidth = 128;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these. The caller has checked that the
	/// operands are those of SSE.
	/// </summary>
	public static bool TryExecute(InstructionContext context)
	{
		return TryCombine(context) || TryChoose(context) || TryShift(context) || TryWiden(context) || TryNarrow(context) || TryInterleave(context);
	}

	private static bool TryCombine(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		(int lane, Func<Term, Term, Term>? operation) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Paddb => (8, terms.Add),
			Mnemonic.Paddw => (16, terms.Add),
			Mnemonic.Paddd => (32, terms.Add),
			Mnemonic.Paddq => (64, terms.Add),
			Mnemonic.Psubb => (8, terms.Subtract),
			Mnemonic.Psubw => (16, terms.Subtract),
			Mnemonic.Psubd => (32, terms.Subtract),
			Mnemonic.Psubq => (64, terms.Subtract),
			Mnemonic.Pmullw => (16, terms.Multiply),
			Mnemonic.Pmulld => (32, terms.Multiply),
			Mnemonic.Pmulhw => (16, (a, b) => terms.MultiplyHigh(true, a, b)),
			Mnemonic.Pmulhuw => (16, (a, b) => terms.MultiplyHigh(false, a, b)),
			// These two multiply the lower half of each lane.
			Mnemonic.Pmuludq => (64, (a, b) => terms.Multiply(terms.ZeroExtend(terms.Truncate(a, 32), 64), terms.ZeroExtend(terms.Truncate(b, 32), 64))),
			Mnemonic.Pmuldq => (64, (a, b) => terms.Multiply(terms.SignExtend(terms.Truncate(a, 32), 64), terms.SignExtend(terms.Truncate(b, 32), 64))),
			_ => default((int, Func<Term, Term, Term>?)),
		};
		if (operation is null)
		{
			return false;
		}
		X86VectorSemantics.ForEachLane(context, lane, operation);
		return true;
	}

	/// <summary>
	/// Comparisons, whose result has all bits set or none, and the lesser or greater of two numbers.
	/// </summary>
	private static bool TryChoose(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		(int lane, Func<Term, Term, Term>? operation) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Pcmpeqb => (8, IsEqual),
			Mnemonic.Pcmpeqw => (16, IsEqual),
			Mnemonic.Pcmpeqd => (32, IsEqual),
			Mnemonic.Pcmpeqq => (64, IsEqual),
			Mnemonic.Pcmpgtb => (8, IsGreater),
			Mnemonic.Pcmpgtw => (16, IsGreater),
			Mnemonic.Pcmpgtd => (32, IsGreater),
			Mnemonic.Pcmpgtq => (64, IsGreater),
			Mnemonic.Pminsb => (8, (a, b) => Minimum(true, a, b)),
			Mnemonic.Pminsw => (16, (a, b) => Minimum(true, a, b)),
			Mnemonic.Pminsd => (32, (a, b) => Minimum(true, a, b)),
			Mnemonic.Pminub => (8, (a, b) => Minimum(false, a, b)),
			Mnemonic.Pminuw => (16, (a, b) => Minimum(false, a, b)),
			Mnemonic.Pminud => (32, (a, b) => Minimum(false, a, b)),
			Mnemonic.Pmaxsb => (8, (a, b) => Maximum(true, a, b)),
			Mnemonic.Pmaxsw => (16, (a, b) => Maximum(true, a, b)),
			Mnemonic.Pmaxsd => (32, (a, b) => Maximum(true, a, b)),
			Mnemonic.Pmaxub => (8, (a, b) => Maximum(false, a, b)),
			Mnemonic.Pmaxuw => (16, (a, b) => Maximum(false, a, b)),
			Mnemonic.Pmaxud => (32, (a, b) => Maximum(false, a, b)),
			_ => default((int, Func<Term, Term, Term>?)),
		};
		if (operation is null)
		{
			return false;
		}
		X86VectorSemantics.ForEachLane(context, lane, operation);
		return true;

		Term IsEqual(Term a, Term b)
		{
			return terms.SignExtend(terms.Equal(a, b), a.Width);
		}

		Term IsGreater(Term a, Term b)
		{
			return terms.SignExtend(terms.Less(true, b, a), a.Width);
		}

		Term Minimum(bool isSigned, Term a, Term b)
		{
			return terms.IfThenElse(terms.Less(isSigned, a, b), a, b);
		}

		Term Maximum(bool isSigned, Term a, Term b)
		{
			return terms.IfThenElse(terms.Less(isSigned, b, a), a, b);
		}
	}

	/// <summary>
	/// Shifts every lane by the same count, which is a constant or the lower half of a register and is not masked.
	/// </summary>
	private static bool TryShift(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		(int lane, Func<Term, Term, Term>? operation) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Psllw => (16, terms.ShiftLeft),
			Mnemonic.Pslld => (32, terms.ShiftLeft),
			Mnemonic.Psllq => (64, terms.ShiftLeft),
			Mnemonic.Psrlw => (16, terms.ShiftRight),
			Mnemonic.Psrld => (32, terms.ShiftRight),
			Mnemonic.Psrlq => (64, terms.ShiftRight),
			Mnemonic.Psraw => (16, terms.ShiftRightSigned),
			Mnemonic.Psrad => (32, terms.ShiftRightSigned),
			_ => default((int, Func<Term, Term, Term>?)),
		};
		if (operation is null)
		{
			return false;
		}
		// A count in memory has 128 bits like one in a register, and the upper half is ignored in both.
		Term count = context.Instruction.Op1Kind is OpKind.Immediate8
			? terms.Constant(context.Instruction.Immediate8, 8)
			: terms.Truncate(context.Read(1, VectorWidth), 64);
		Term value = context.Read(0);
		context.Write(0, Map(terms, value, lane, a => operation(a, count)));
		return true;
	}

	/// <summary>
	/// Widens the lowest lanes of the second operand.
	/// </summary>
	private static bool TryWiden(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		(int from, int to, bool isSigned) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Pmovzxbw => (8, 16, false),
			Mnemonic.Pmovzxbd => (8, 32, false),
			Mnemonic.Pmovzxbq => (8, 64, false),
			Mnemonic.Pmovzxwd => (16, 32, false),
			Mnemonic.Pmovzxwq => (16, 64, false),
			Mnemonic.Pmovzxdq => (32, 64, false),
			Mnemonic.Pmovsxbw => (8, 16, true),
			Mnemonic.Pmovsxbd => (8, 32, true),
			Mnemonic.Pmovsxbq => (8, 64, true),
			Mnemonic.Pmovsxwd => (16, 32, true),
			Mnemonic.Pmovsxwq => (16, 64, true),
			Mnemonic.Pmovsxdq => (32, 64, true),
			_ => default((int, int, bool)),
		};
		if (from == 0)
		{
			return false;
		}
		Term source = context.Read(1, VectorWidth / to * from);
		context.Write(0, Map(terms, source, from, a => isSigned ? terms.SignExtend(a, to) : terms.ZeroExtend(a, to)));
		return true;
	}

	/// <summary>
	/// Narrows the signed lanes of both operands to half their width. What does not fit becomes the nearest number that does.
	/// </summary>
	private static bool TryNarrow(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		(int from, bool isSigned) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Packsswb => (16, true),
			Mnemonic.Packssdw => (32, true),
			Mnemonic.Packuswb => (16, false),
			Mnemonic.Packusdw => (32, false),
			_ => default((int, bool)),
		};
		if (from == 0)
		{
			return false;
		}
		int to = from / 2;
		Term maximum = terms.Constant(TermFactory.Mask(isSigned ? to - 1 : to), from);
		Term minimum = isSigned ? terms.Complement(maximum) : terms.Constant(UInt128.Zero, from);
		Term low = context.Read(0);
		Term high = context.Read(1, VectorWidth);
		context.Write(0, terms.Concat(Map(terms, high, from, Narrow), Map(terms, low, from, Narrow)));
		return true;

		Term Narrow(Term a)
		{
			Term result = terms.IfThenElse(terms.Less(true, a, minimum), minimum, terms.IfThenElse(terms.Less(true, maximum, a), maximum, a));
			return terms.Truncate(result, to);
		}
	}

	/// <summary>
	/// Takes lanes from both operands in turn, from the lower or the upper halves.
	/// </summary>
	private static bool TryInterleave(InstructionContext context)
	{
		(int lane, bool isHigh) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Punpcklbw => (8, false),
			Mnemonic.Punpckhbw => (8, true),
			Mnemonic.Punpcklwd => (16, false),
			Mnemonic.Punpckhwd => (16, true),
			_ => default((int, bool)),
		};
		if (lane == 0)
		{
			return false;
		}
		TermFactory terms = context.Terms;
		Term first = context.Read(0);
		Term second = context.Read(1, VectorWidth);
		int count = VectorWidth / lane / 2;
		int start = isHigh ? VectorWidth / 2 : 0;
		ImmutableArray<Term>.Builder lanes = ImmutableArray.CreateBuilder<Term>();
		for (int i = count - 1; i >= 0; i--)
		{
			lanes.Add(terms.Extract(second, start + (i * lane), lane));
			lanes.Add(terms.Extract(first, start + (i * lane), lane));
		}
		context.Write(0, terms.Concat(lanes.ToImmutable()));
		return true;
	}

	/// <summary>
	/// Applies an operation to every lane of a value and puts the results next to each other.
	/// </summary>
	private static Term Map(TermFactory terms, Term value, int lane, Func<Term, Term> operation)
	{
		ImmutableArray<Term>.Builder lanes = ImmutableArray.CreateBuilder<Term>();
		for (int low = value.Width - lane; low >= 0; low -= lane)
		{
			lanes.Add(operation(terms.Extract(value, low, lane)));
		}
		return terms.Concat(lanes.ToImmutable());
	}
}
