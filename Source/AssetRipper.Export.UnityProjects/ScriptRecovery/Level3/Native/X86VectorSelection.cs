using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The instructions that move single lanes between registers, choose between lanes, or collect their signs.
/// </summary>
internal static class X86VectorSelection
{
	private const int VectorWidth = 128;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these. The caller has checked that the
	/// operands are those of SSE.
	/// </summary>
	public static bool TryExecute(InstructionContext context)
	{
		return TryInsert(context) || TryExtract(context) || TryBlend(context) || TryShuffle(context) || TryCollect(context);
	}

	private static bool TryInsert(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		int lane = context.Instruction.Mnemonic switch
		{
			Mnemonic.Pinsrb => 8,
			Mnemonic.Pinsrw => 16,
			Mnemonic.Pinsrd => 32,
			Mnemonic.Pinsrq => 64,
			_ => 0,
		};
		if (lane > 0)
		{
			// The lowest bits of a general register are the lane.
			int position = context.Instruction.Immediate8 % (VectorWidth / lane);
			context.Write(0, Replace(terms, context.Read(0), context.Read(1, lane), position));
			return true;
		}
		if (context.Instruction.Mnemonic is not Mnemonic.Insertps)
		{
			return false;
		}
		int control = context.Instruction.Immediate8;
		// The lane of the source is only chosen in a register, because memory holds a single number.
		Term value = context.Instruction.Op1Kind is OpKind.Memory ? context.Read(1, 32) : terms.Extract(context.Read(1), (control >> 6) * 32, 32);
		Term result = Replace(terms, context.Read(0), value, (control >> 4) & 3);
		Term zero = terms.Constant(UInt128.Zero, 32);
		for (int i = 0; i < 4; i++)
		{
			if (((control >> i) & 1) != 0)
			{
				result = Replace(terms, result, zero, i);
			}
		}
		context.Write(0, result);
		return true;
	}

	private static bool TryExtract(InstructionContext context)
	{
		int lane = context.Instruction.Mnemonic switch
		{
			Mnemonic.Pextrb => 8,
			Mnemonic.Pextrw => 16,
			Mnemonic.Pextrd or Mnemonic.Extractps => 32,
			Mnemonic.Pextrq => 64,
			_ => 0,
		};
		if (lane == 0)
		{
			return false;
		}
		TermFactory terms = context.Terms;
		int position = context.Instruction.Immediate8 % (VectorWidth / lane);
		Term value = terms.Extract(context.Read(1), position * lane, lane);
		context.Write(0, context.Instruction.Op0Kind is OpKind.Register ? terms.ZeroExtend(value, context.GetWidth(0)) : value);
		return true;
	}

	/// <summary>
	/// Takes every lane from one of the two operands: by the bits of a constant, or by the signs of the lanes in <c>xmm0</c>.
	/// </summary>
	private static bool TryBlend(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		(int lane, bool isConstant) = context.Instruction.Mnemonic switch
		{
			Mnemonic.Pblendw => (16, true),
			Mnemonic.Blendps => (32, true),
			Mnemonic.Blendpd => (64, true),
			Mnemonic.Pblendvb => (8, false),
			Mnemonic.Blendvps => (32, false),
			Mnemonic.Blendvpd => (64, false),
			_ => default((int, bool)),
		};
		if (lane == 0)
		{
			return false;
		}
		Term first = context.Read(0);
		Term second = context.Read(1, VectorWidth);
		Term? mask = isConstant ? null : context.State.Read(Register.XMM0);
		ImmutableArray<Term>.Builder lanes = ImmutableArray.CreateBuilder<Term>();
		for (int i = (VectorWidth / lane) - 1; i >= 0; i--)
		{
			Term a = terms.Extract(first, i * lane, lane);
			Term b = terms.Extract(second, i * lane, lane);
			Term isSecond = mask is not null
				? terms.Extract(mask, (i * lane) + lane - 1, 1)
				: ((context.Instruction.Immediate8 >> i) & 1) != 0 ? terms.True : terms.False;
			lanes.Add(terms.IfThenElse(isSecond, b, a));
		}
		context.Write(0, terms.Concat(lanes.ToImmutable()));
		return true;
	}

	/// <summary>
	/// Orders lanes in ways that <see cref="X86VectorSemantics"/> does not have.
	/// </summary>
	private static bool TryShuffle(InstructionContext context)
	{
		switch (context.Instruction.Mnemonic)
		{
			case Mnemonic.Pshuflw:
				ShuffleWords(context, 0);
				return true;
			case Mnemonic.Pshufhw:
				ShuffleWords(context, 64);
				return true;
			case Mnemonic.Pshufb:
				ShuffleBytes(context);
				return true;
			case Mnemonic.Palignr:
				ShiftBytes(context);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Orders four words of the second operand, starting at a bit, and copies the other half.
	/// </summary>
	private static void ShuffleWords(InstructionContext context, int start)
	{
		TermFactory terms = context.Terms;
		Term source = context.Read(1, VectorWidth);
		int order = context.Instruction.Immediate8;
		ImmutableArray<Term>.Builder words = ImmutableArray.CreateBuilder<Term>();
		for (int i = 3; i >= 0; i--)
		{
			words.Add(terms.Extract(source, start + (((order >> (2 * i)) & 3) * 16), 16));
		}
		Term half = terms.Concat(words.ToImmutable());
		Term other = terms.Extract(source, 64 - start, 64);
		context.Write(0, start == 0 ? terms.Concat(other, half) : terms.Concat(half, other));
	}

	/// <summary>
	/// Orders the bytes of a register as the second operand says, which has to be constant. Nothing else is needed for the masks that
	/// compilers write.
	/// </summary>
	private static void ShuffleBytes(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		Term source = context.Read(0);
		Term order = context.Read(1, VectorWidth);
		if (!order.IsConstant)
		{
			throw context.Unsupported();
		}
		ImmutableArray<Term>.Builder bytes = ImmutableArray.CreateBuilder<Term>();
		for (int i = 15; i >= 0; i--)
		{
			int choice = (int)((order.Value >> (i * 8)) & 0xFF);
			bytes.Add(choice >= 0x80 ? terms.Constant(UInt128.Zero, 8) : terms.Extract(source, (choice & 15) * 8, 8));
		}
		context.Write(0, terms.Concat(bytes.ToImmutable()));
	}

	/// <summary>
	/// Shifts both operands together to the right by some bytes, the first above the second.
	/// </summary>
	private static void ShiftBytes(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		Term high = context.Read(0);
		Term low = context.Read(1, VectorWidth);
		int count = context.Instruction.Immediate8;
		ImmutableArray<Term>.Builder bytes = ImmutableArray.CreateBuilder<Term>();
		for (int i = 15; i >= 0; i--)
		{
			int position = i + count;
			bytes.Add(position < 16 ? terms.Extract(low, position * 8, 8)
				: position < 32 ? terms.Extract(high, (position - 16) * 8, 8)
				: terms.Constant(UInt128.Zero, 8));
		}
		context.Write(0, terms.Concat(bytes.ToImmutable()));
	}

	/// <summary>
	/// Puts the signs of all lanes next to each other, or tests the bits of two registers.
	/// </summary>
	private static bool TryCollect(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		int lane = context.Instruction.Mnemonic switch
		{
			Mnemonic.Pmovmskb => 8,
			Mnemonic.Movmskps => 32,
			Mnemonic.Movmskpd => 64,
			_ => 0,
		};
		if (lane > 0)
		{
			Term source = context.Read(1);
			ImmutableArray<Term>.Builder signs = ImmutableArray.CreateBuilder<Term>();
			for (int low = VectorWidth - lane; low >= 0; low -= lane)
			{
				signs.Add(terms.Extract(source, low + lane - 1, 1));
			}
			context.Write(0, terms.ZeroExtend(terms.Concat(signs.ToImmutable()), context.GetWidth(0)));
			return true;
		}
		if (context.Instruction.Mnemonic is not Mnemonic.Ptest)
		{
			return false;
		}
		Term a = context.Read(0);
		Term b = context.Read(1, VectorWidth);
		context.State.Flags = NativeFlags.Create(terms, terms.IsZero(terms.And(terms.Complement(a), b)), terms.IsZero(terms.And(a, b)), terms.False, terms.False, terms.False);
		return true;
	}

	/// <summary>
	/// A vector with another value in one of its lanes.
	/// </summary>
	private static Term Replace(TermFactory terms, Term vector, Term value, int position)
	{
		int low = position * value.Width;
		int high = low + value.Width;
		ImmutableArray<Term>.Builder parts = ImmutableArray.CreateBuilder<Term>();
		if (high < VectorWidth)
		{
			parts.Add(terms.Extract(vector, high, VectorWidth - high));
		}
		parts.Add(value);
		if (low > 0)
		{
			parts.Add(terms.Extract(vector, 0, low));
		}
		return terms.Concat(parts.ToImmutable());
	}
}
