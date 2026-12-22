using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The instructions on <c>xmm</c> registers: moves, scalar and packed floating-point arithmetic, conversions and shuffles.
/// </summary>
/// <remarks>
/// Only the original SSE encodings are here. Those of AVX have other names, and they also clear the upper halves of the registers.
/// Integers in lanes are in <see cref="X86VectorIntegerSemantics"/>, single lanes and masks in <see cref="X86VectorSelection"/>.
/// </remarks>
internal static class X86VectorSemantics
{
	private const int VectorWidth = 128;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(InstructionContext context)
	{
		if (!IsSupported(context.Instruction))
		{
			return false;
		}
		return TryMove(context) || TryCombine(context) || TryShuffle(context) || TryCompute(context) || TryConvert(context) || TryCompare(context)
			|| X86VectorIntegerSemantics.TryExecute(context) || X86VectorSelection.TryExecute(context);
	}

	/// <summary>
	/// Whether the operands of an instruction are those of SSE. The string instructions <c>movsd</c> and <c>cmpsd</c> and the older
	/// instructions on <c>mm</c> registers share their names with others.
	/// </summary>
	private static bool IsSupported(in Instruction instruction)
	{
		// These read a floating-point number from memory without any vector register.
		bool hasVector = instruction.Mnemonic is Mnemonic.Cvttss2si or Mnemonic.Cvttsd2si or Mnemonic.Cvtss2si or Mnemonic.Cvtsd2si;
		for (int i = 0; i < instruction.OpCount; i++)
		{
			if (instruction.GetOpKind(i) is OpKind.Register)
			{
				Register register = instruction.GetOpRegister(i);
				if (!register.IsGPR() && register is not (>= Register.XMM0 and <= Register.XMM15))
				{
					return false;
				}
				hasVector |= !register.IsGPR();
			}
			else if (instruction.GetOpKind(i) is not (OpKind.Memory or OpKind.Immediate8))
			{
				return false;
			}
		}
		return hasVector;
	}

	private static bool TryMove(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		ref readonly Instruction instruction = ref context.Instruction;
		bool isFromRegister = instruction.Op1Kind is OpKind.Register;
		bool isToRegister = instruction.Op0Kind is OpKind.Register;
		switch (instruction.Mnemonic)
		{
			case Mnemonic.Movups or Mnemonic.Movaps or Mnemonic.Movupd or Mnemonic.Movapd or Mnemonic.Movdqu or Mnemonic.Movdqa or Mnemonic.Lddqu
				or Mnemonic.Movntps or Mnemonic.Movntpd or Mnemonic.Movntdq:
				Move(context, VectorWidth);
				return true;
			case Mnemonic.Movss when isFromRegister && isToRegister:
				context.WriteLow(0, context.Read(1, 32));
				return true;
			case Mnemonic.Movsd when isFromRegister && isToRegister:
				context.WriteLow(0, context.Read(1, 64));
				return true;
			case Mnemonic.Movss or Mnemonic.Movd:
				Move(context, 32);
				return true;
			case Mnemonic.Movsd or Mnemonic.Movq:
				Move(context, 64);
				return true;
			case Mnemonic.Movlps or Mnemonic.Movlpd when isToRegister:
				context.WriteLow(0, context.Read(1, 64));
				return true;
			case Mnemonic.Movlps or Mnemonic.Movlpd:
				context.Write(0, context.Read(1, 64));
				return true;
			case Mnemonic.Movhps or Mnemonic.Movhpd when isToRegister:
				context.Write(0, terms.Concat(context.Read(1, 64), context.Read(0, 64)));
				return true;
			case Mnemonic.Movhps or Mnemonic.Movhpd:
				context.Write(0, terms.Extract(context.Read(1), 64, 64));
				return true;
			case Mnemonic.Movlhps:
				context.Write(0, terms.Concat(context.Read(1, 64), context.Read(0, 64)));
				return true;
			case Mnemonic.Movhlps:
				context.WriteLow(0, terms.Extract(context.Read(1), 64, 64));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Copies the lowest bits between registers or memory and clears the rest of a register.
	/// </summary>
	private static void Move(InstructionContext context, int width)
	{
		Term value = context.Read(1, width);
		context.Write(0, context.Instruction.Op0Kind is OpKind.Register ? context.Terms.ZeroExtend(value, context.GetWidth(0)) : value);
	}

	private static bool TryCombine(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Xorps or Mnemonic.Xorpd or Mnemonic.Pxor:
				context.Write(0, terms.Xor(context.Read(0), context.Read(1, VectorWidth)));
				return true;
			case Mnemonic.Andps or Mnemonic.Andpd or Mnemonic.Pand:
				context.Write(0, terms.And(context.Read(0), context.Read(1, VectorWidth)));
				return true;
			case Mnemonic.Orps or Mnemonic.Orpd or Mnemonic.Por:
				context.Write(0, terms.Or(context.Read(0), context.Read(1, VectorWidth)));
				return true;
			case Mnemonic.Andnps or Mnemonic.Andnpd or Mnemonic.Pandn:
				context.Write(0, terms.And(terms.Complement(context.Read(0)), context.Read(1, VectorWidth)));
				return true;
			case Mnemonic.Psrldq when context.Instruction.Op1Kind is OpKind.Immediate8:
				context.Write(0, terms.ShiftRight(context.Read(0), terms.Constant((UInt128)context.Instruction.Immediate8 * 8, 16)));
				return true;
			case Mnemonic.Pslldq when context.Instruction.Op1Kind is OpKind.Immediate8:
				context.Write(0, terms.ShiftLeft(context.Read(0), terms.Constant((UInt128)context.Instruction.Immediate8 * 8, 16)));
				return true;
			default:
				return false;
		}
	}

	private static bool TryShuffle(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		int order = context.Instruction.OpCount == 3 && context.Instruction.Op2Kind is OpKind.Immediate8 ? context.Instruction.Immediate8 : 0;
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Unpcklps or Mnemonic.Punpckldq:
				Shuffle(context, 32, (0, 0), (1, 0), (0, 1), (1, 1));
				return true;
			case Mnemonic.Unpckhps or Mnemonic.Punpckhdq:
				Shuffle(context, 32, (0, 2), (1, 2), (0, 3), (1, 3));
				return true;
			case Mnemonic.Unpcklpd or Mnemonic.Punpcklqdq:
				Shuffle(context, 64, (0, 0), (1, 0));
				return true;
			case Mnemonic.Unpckhpd or Mnemonic.Punpckhqdq:
				Shuffle(context, 64, (0, 1), (1, 1));
				return true;
			case Mnemonic.Shufps:
				Shuffle(context, 32, (0, order & 3), (0, (order >> 2) & 3), (1, (order >> 4) & 3), (1, (order >> 6) & 3));
				return true;
			case Mnemonic.Shufpd:
				Shuffle(context, 64, (0, order & 1), (1, (order >> 1) & 1));
				return true;
			case Mnemonic.Pshufd:
				Shuffle(context, 32, (1, order & 3), (1, (order >> 2) & 3), (1, (order >> 4) & 3), (1, (order >> 6) & 3));
				return true;
			case Mnemonic.Movshdup:
				Shuffle(context, 32, (1, 1), (1, 1), (1, 3), (1, 3));
				return true;
			case Mnemonic.Movsldup:
				Shuffle(context, 32, (1, 0), (1, 0), (1, 2), (1, 2));
				return true;
			case Mnemonic.Movddup:
				Term low = context.Read(1, 64);
				context.Write(0, terms.Concat(low, low));
				return true;
			default:
				return false;
		}
	}

	private static bool TryCompute(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Addss or Mnemonic.Addsd or Mnemonic.Addps or Mnemonic.Addpd:
				Compute(context, (a, b) => terms.FloatOperation(TermKind.FloatAdd, a, b));
				return true;
			case Mnemonic.Subss or Mnemonic.Subsd or Mnemonic.Subps or Mnemonic.Subpd:
				Compute(context, (a, b) => terms.FloatOperation(TermKind.FloatSubtract, a, b));
				return true;
			case Mnemonic.Mulss or Mnemonic.Mulsd or Mnemonic.Mulps or Mnemonic.Mulpd:
				Compute(context, (a, b) => terms.FloatOperation(TermKind.FloatMultiply, a, b));
				return true;
			case Mnemonic.Divss or Mnemonic.Divsd or Mnemonic.Divps or Mnemonic.Divpd:
				Compute(context, (a, b) => terms.FloatOperation(TermKind.FloatDivide, a, b));
				return true;
			case Mnemonic.Minss or Mnemonic.Minsd or Mnemonic.Minps or Mnemonic.Minpd:
				Compute(context, terms.FloatMinimum);
				return true;
			case Mnemonic.Maxss or Mnemonic.Maxsd or Mnemonic.Maxps or Mnemonic.Maxpd:
				Compute(context, terms.FloatMaximum);
				return true;
			case Mnemonic.Sqrtss or Mnemonic.Sqrtsd or Mnemonic.Sqrtps or Mnemonic.Sqrtpd:
				Compute(context, (_, b) => terms.FloatOperation(TermKind.FloatSquareRoot, b));
				return true;
			case Mnemonic.Roundss or Mnemonic.Roundsd or Mnemonic.Roundps or Mnemonic.Roundpd:
				FloatRounding rounding = GetRounding(context.Instruction.Immediate8);
				Compute(context, (_, b) => terms.FloatRound(rounding, b));
				return true;
			case Mnemonic.Haddps:
				AddNeighbors(context, 32);
				return true;
			case Mnemonic.Haddpd:
				AddNeighbors(context, 64);
				return true;
			case Mnemonic.Cmpss or Mnemonic.Cmpsd or Mnemonic.Cmpps or Mnemonic.Cmppd when context.Instruction.Immediate8 < 8:
				int predicate = context.Instruction.Immediate8;
				Compute(context, (a, b) => terms.SignExtend(Compare(terms, a, b, predicate), a.Width));
				return true;
			default:
				return false;
		}
	}

	private static bool TryConvert(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Cvtsi2ss:
				context.WriteLow(0, terms.ConvertIntegerToFloat(true, context.Read(1), 32));
				return true;
			case Mnemonic.Cvtsi2sd:
				context.WriteLow(0, terms.ConvertIntegerToFloat(true, context.Read(1), 64));
				return true;
			case Mnemonic.Cvttss2si:
				context.Write(0, terms.ConvertFloatToSigned(context.Read(1, 32), context.GetWidth(0)));
				return true;
			case Mnemonic.Cvttsd2si:
				context.Write(0, terms.ConvertFloatToSigned(context.Read(1, 64), context.GetWidth(0)));
				return true;
			case Mnemonic.Cvtss2si:
				context.Write(0, terms.ConvertFloatToSigned(terms.FloatRound(FloatRounding.ToEven, context.Read(1, 32)), context.GetWidth(0)));
				return true;
			case Mnemonic.Cvtsd2si:
				context.Write(0, terms.ConvertFloatToSigned(terms.FloatRound(FloatRounding.ToEven, context.Read(1, 64)), context.GetWidth(0)));
				return true;
			case Mnemonic.Cvtss2sd:
				context.WriteLow(0, terms.ConvertFloat(context.Read(1, 32), 64));
				return true;
			case Mnemonic.Cvtsd2ss:
				context.WriteLow(0, terms.ConvertFloat(context.Read(1, 64), 32));
				return true;
			case Mnemonic.Cvtps2pd:
				ConvertLanes(context, 2, 32, a => terms.ConvertFloat(a, 64));
				return true;
			case Mnemonic.Cvtpd2ps:
				ConvertLanes(context, 2, 64, a => terms.ConvertFloat(a, 32));
				return true;
			case Mnemonic.Cvtdq2ps:
				ConvertLanes(context, 4, 32, a => terms.ConvertIntegerToFloat(true, a, 32));
				return true;
			case Mnemonic.Cvtdq2pd:
				ConvertLanes(context, 2, 32, a => terms.ConvertIntegerToFloat(true, a, 64));
				return true;
			case Mnemonic.Cvttps2dq:
				ConvertLanes(context, 4, 32, a => terms.ConvertFloatToSigned(a, 32));
				return true;
			case Mnemonic.Cvttpd2dq:
				ConvertLanes(context, 2, 64, a => terms.ConvertFloatToSigned(a, 32));
				return true;
			case Mnemonic.Cvtps2dq:
				ConvertLanes(context, 4, 32, a => terms.ConvertFloatToSigned(terms.FloatRound(FloatRounding.ToEven, a), 32));
				return true;
			case Mnemonic.Cvtpd2dq:
				ConvertLanes(context, 2, 64, a => terms.ConvertFloatToSigned(terms.FloatRound(FloatRounding.ToEven, a), 32));
				return true;
			default:
				return false;
		}
	}

	private static bool TryCompare(InstructionContext context)
	{
		int width = context.Instruction.Mnemonic switch
		{
			Mnemonic.Ucomiss or Mnemonic.Comiss => 32,
			Mnemonic.Ucomisd or Mnemonic.Comisd => 64,
			_ => 0,
		};
		if (width == 0)
		{
			return false;
		}
		context.State.Flags = NativeFlags.CompareFloats(context.Terms, context.Read(0, width), context.Read(1, width));
		return true;
	}

	/// <summary>
	/// Applies an operation to the lowest lane or to all lanes, depending on the last letters of the instruction.
	/// </summary>
	private static void Compute(InstructionContext context, Func<Term, Term, Term> operation)
	{
		(int lane, bool isScalar) = GetFormat(context.Instruction.Mnemonic);
		if (isScalar)
		{
			context.WriteLow(0, operation(context.Read(0, lane), context.Read(1, lane)));
		}
		else
		{
			ForEachLane(context, lane, operation);
		}
	}

	private static (int Lane, bool IsScalar) GetFormat(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Addss or Mnemonic.Subss or Mnemonic.Mulss or Mnemonic.Divss or Mnemonic.Minss or Mnemonic.Maxss or Mnemonic.Sqrtss or Mnemonic.Cmpss or Mnemonic.Roundss => (32, true),
			Mnemonic.Addsd or Mnemonic.Subsd or Mnemonic.Mulsd or Mnemonic.Divsd or Mnemonic.Minsd or Mnemonic.Maxsd or Mnemonic.Sqrtsd or Mnemonic.Cmpsd or Mnemonic.Roundsd => (64, true),
			Mnemonic.Addps or Mnemonic.Subps or Mnemonic.Mulps or Mnemonic.Divps or Mnemonic.Minps or Mnemonic.Maxps or Mnemonic.Sqrtps or Mnemonic.Cmpps or Mnemonic.Roundps => (32, false),
			Mnemonic.Addpd or Mnemonic.Subpd or Mnemonic.Mulpd or Mnemonic.Divpd or Mnemonic.Minpd or Mnemonic.Maxpd or Mnemonic.Sqrtpd or Mnemonic.Cmppd or Mnemonic.Roundpd => (64, false),
			_ => throw new ArgumentOutOfRangeException(nameof(mnemonic), mnemonic, null),
		};
	}

	/// <summary>
	/// The rounding that the constant of a <c>round</c> instruction asks for. If it leaves the choice to the control register, that is
	/// the nearest number, which is also what all arithmetic uses.
	/// </summary>
	private static FloatRounding GetRounding(int control)
	{
		return (control & 7) switch
		{
			1 => FloatRounding.Floor,
			2 => FloatRounding.Ceiling,
			3 => FloatRounding.TowardsZero,
			_ => FloatRounding.ToEven,
		};
	}

	/// <summary>
	/// Adds the two lanes of each pair, first those of the first operand.
	/// </summary>
	private static void AddNeighbors(InstructionContext context, int lane)
	{
		TermFactory terms = context.Terms;
		Term first = context.Read(0);
		Term second = context.Read(1, VectorWidth);
		List<Term> lanes = [];
		foreach (Term source in new[] { second, first })
		{
			for (int low = VectorWidth - (2 * lane); low >= 0; low -= 2 * lane)
			{
				lanes.Add(terms.FloatOperation(TermKind.FloatAdd, terms.Extract(source, low, lane), terms.Extract(source, low + lane, lane)));
			}
		}
		context.Write(0, terms.Concat([.. lanes]));
	}

	/// <summary>
	/// Combines each lane of the two operands and writes the results to the first one.
	/// </summary>
	internal static void ForEachLane(InstructionContext context, int lane, Func<Term, Term, Term> operation)
	{
		TermFactory terms = context.Terms;
		Term a = context.Read(0);
		Term b = context.Read(1, VectorWidth);
		List<Term> lanes = [];
		for (int low = VectorWidth - lane; low >= 0; low -= lane)
		{
			lanes.Add(operation(terms.Extract(a, low, lane), terms.Extract(b, low, lane)));
		}
		context.Write(0, terms.Concat([.. lanes]));
	}

	/// <summary>
	/// Converts the lowest lanes of the second operand and clears what the results do not fill.
	/// </summary>
	private static void ConvertLanes(InstructionContext context, int count, int lane, Func<Term, Term> convert)
	{
		TermFactory terms = context.Terms;
		Term source = context.Read(1, count * lane);
		List<Term> lanes = [];
		for (int i = count - 1; i >= 0; i--)
		{
			lanes.Add(convert(terms.Extract(source, i * lane, lane)));
		}
		context.Write(0, terms.ZeroExtend(terms.Concat([.. lanes]), VectorWidth));
	}

	/// <summary>
	/// Builds the result from lanes of the two operands, the lowest first.
	/// </summary>
	private static void Shuffle(InstructionContext context, int lane, params ReadOnlySpan<(int Operand, int Lane)> sources)
	{
		TermFactory terms = context.Terms;
		Term first = context.Read(0);
		Term second = context.Read(1, VectorWidth);
		ImmutableArray<Term>.Builder lanes = ImmutableArray.CreateBuilder<Term>();
		for (int i = sources.Length - 1; i >= 0; i--)
		{
			lanes.Add(terms.Extract(sources[i].Operand == 0 ? first : second, sources[i].Lane * lane, lane));
		}
		context.Write(0, terms.Concat(lanes.ToImmutable()));
	}

	/// <summary>
	/// One of the eight comparisons of the <c>cmp</c> instructions. The last four are the opposites of the first four.
	/// </summary>
	private static Term Compare(TermFactory terms, Term a, Term b, int predicate)
	{
		Term condition = (predicate & 3) switch
		{
			0 => terms.FloatCompare(TermKind.FloatEqual, a, b),
			1 => terms.FloatCompare(TermKind.FloatGreater, b, a),
			2 => terms.FloatCompare(TermKind.FloatGreaterOrEqual, b, a),
			_ => terms.FloatCompare(TermKind.FloatUnordered, a, b),
		};
		return predicate < 4 ? condition : terms.Not(condition);
	}
}
