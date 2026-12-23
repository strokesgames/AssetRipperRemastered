using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of extensions, slices and concatenations.
/// </summary>
/// <remarks>
/// Machine code keeps narrow values in wide registers and IL keeps them in 32-bit slots, so the same value passes through different
/// extensions on the two sides. Extensions therefore move outwards and slices inwards until they cancel each other.
/// </remarks>
internal static class SliceRules
{
	public static Term ZeroExtend(TermFactory factory, Term a, int width)
	{
		if (a.Width == width)
		{
			return a;
		}
		if (a.IsConstant)
		{
			return factory.Constant(a.Value, width);
		}
		if (a.Kind is TermKind.ZeroExtend)
		{
			return ZeroExtend(factory, a.Arguments[0], width);
		}
		if (a.Kind is TermKind.Linear && TermFacts.TryGetTwoValues(a, out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return ConditionRules.Choose(factory, condition, whenTrue, whenFalse, width);
		}
		return factory.Intern(TermKind.ZeroExtend, width, [a]);
	}

	public static Term SignExtend(TermFactory factory, Term a, int width)
	{
		if (a.Width == width)
		{
			return a;
		}
		if (a.IsConstant)
		{
			return factory.Constant(Widen(a.Value, a.Width), width);
		}
		if (a.Kind is TermKind.SignExtend)
		{
			return SignExtend(factory, a.Arguments[0], width);
		}
		if (a.Kind is TermKind.ZeroExtend)
		{
			return ZeroExtend(factory, a.Arguments[0], width);
		}
		if (a.Width == 1)
		{
			return factory.Negate(ZeroExtend(factory, a, width));
		}
		if (TermFacts.TryGetTwoValues(a, out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return ConditionRules.Choose(factory, condition, Widen(whenTrue, a.Width), Widen(whenFalse, a.Width), width);
		}
		return factory.Intern(TermKind.SignExtend, width, [a]);
	}

	/// <summary>
	/// Bits of a wider value. The caller has already checked that it is wider, and remembers the result.
	/// </summary>
	public static Term Extract(TermFactory factory, Term a, int low, int width)
	{
		if (a.IsConstant)
		{
			return factory.Constant(a.Value >> low, width);
		}
		if (a.Kind is TermKind.Linear && TermFacts.TryGetTwoValues(a, out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return ConditionRules.Choose(factory, condition, whenTrue >> low, whenFalse >> low, width);
		}
		switch (a.Kind)
		{
			case TermKind.Extract:
				return factory.Extract(a.Arguments[0], low + (int)a.Value, width);
			case TermKind.ZeroExtend:
				return ExtractExtended(factory, a.Arguments[0], low, width, false);
			case TermKind.SignExtend:
				return ExtractExtended(factory, a.Arguments[0], low, width, true);
			case TermKind.Concat:
				return ExtractConcat(factory, a, low, width);
			case TermKind.And:
				return BitwiseRules.And(factory, width, ExtractAll(factory, a, low, width).AsSpan(), (a.Value >> low) & TermFactory.Mask(width));
			case TermKind.Or:
				return BitwiseRules.Or(factory, width, ExtractAll(factory, a, low, width).AsSpan(), (a.Value >> low) & TermFactory.Mask(width));
			case TermKind.Xor:
				return BitwiseRules.Xor(factory, width, ExtractAll(factory, a, low, width).AsSpan(), (a.Value >> low) & TermFactory.Mask(width));
			case TermKind.IfThenElse:
				return factory.IfThenElse(a.Arguments[0], factory.Extract(a.Arguments[1], low, width), factory.Extract(a.Arguments[2], low, width));
			case TermKind.Linear when HasNoLowBits(a.Factors, low):
				return ExtractLinear(factory, a, low, width);
			case TermKind.Multiply when low == 0:
				return ArithmeticRules.Multiply(factory, width, ExtractAll(factory, a, low, width));
			case TermKind.ShiftLeft when low == 0:
				return factory.ShiftLeft(factory.Truncate(a.Arguments[0], width), a.Arguments[1]);
			default:
				return factory.Intern(TermKind.Extract, width, (UInt128)low, null, [a], []);
		}
	}

	/// <summary>
	/// Several values next to each other, the most significant first.
	/// </summary>
	public static Term Concat(TermFactory factory, ImmutableArray<Term> parts)
	{
		if (parts.Length == 1)
		{
			return parts[0];
		}
		int width = 0;
		List<Term> merged = [];
		foreach (Term part in parts)
		{
			width += part.Width;
			Append(factory, merged, part);
		}
		if (merged.Count == 1)
		{
			return merged[0];
		}
		Term first = merged[0];
		if (first.IsConstant && TermFacts.GetUnsignedWidth(first.Value) is int used && (used < first.Width || first.IsZero))
		{
			List<Term> rest = first.IsZero ? merged[1..] : [factory.Constant(first.Value, used), .. merged[1..]];
			return factory.ZeroExtend(Concat(factory, [.. rest]), width);
		}
		return CreateMasked(factory, merged, width) ?? factory.Intern(TermKind.Concat, width, [.. merged]);
	}

	/// <summary>
	/// The bits of a constant with copies of its sign above them.
	/// </summary>
	private static UInt128 Widen(UInt128 value, int width)
	{
		return unchecked((UInt128)TermFactory.ToSigned(value, width));
	}

	private static ImmutableArray<Term> ExtractAll(TermFactory factory, Term a, int low, int width)
	{
		Term[] parts = new Term[a.Arguments.Length];
		for (int i = 0; i < parts.Length; i++)
		{
			parts[i] = factory.Extract(a.Arguments[i], low, width);
		}
		return ImmutableCollectionsMarshal.AsImmutableArray(parts);
	}

	private static bool HasNoLowBits(ImmutableArray<UInt128> factors, int count)
	{
		foreach (UInt128 factor in factors)
		{
			if ((factor & TermFactory.Mask(count)) != UInt128.Zero)
			{
				return false;
			}
		}
		return true;
	}

	private static Term ExtractExtended(TermFactory factory, Term inner, int low, int width, bool isSigned)
	{
		if (low + width <= inner.Width)
		{
			return factory.Extract(inner, low, width);
		}
		if (!isSigned && low >= inner.Width)
		{
			return factory.Constant(UInt128.Zero, width);
		}
		int start = int.Min(low, inner.Width - 1);
		Term rest = factory.Extract(inner, start, inner.Width - start);
		return isSigned ? factory.SignExtend(rest, width) : factory.ZeroExtend(rest, width);
	}

	private static Term ExtractConcat(TermFactory factory, Term a, int low, int width)
	{
		ImmutableArray<Term>.Builder parts = ImmutableArray.CreateBuilder<Term>();
		int end = a.Width;
		foreach (Term part in a.Arguments)
		{
			int start = end - part.Width;
			int from = int.Max(start, low);
			int to = int.Min(end, low + width);
			if (from < to)
			{
				parts.Add(factory.Extract(part, from - start, to - from));
			}
			end = start;
		}
		return factory.Concat(parts.ToImmutable());
	}

	/// <summary>
	/// Every factor is a multiple of 2^low, so the bits below <paramref name="low"/> come from the constant alone and nothing carries.
	/// </summary>
	private static Term ExtractLinear(TermFactory factory, Term a, int low, int width)
	{
		LinearSum sum = new(factory, width);
		sum.Add(factory.Constant(a.Value >> low, width), UInt128.One);
		for (int i = 0; i < a.Arguments.Length; i++)
		{
			sum.Add(factory.Truncate(a.Arguments[i], width), a.Factors[i] >> low);
		}
		return sum.ToTerm();
	}

	/// <summary>
	/// Adds a part below the others and joins it with its neighbor if they belong together.
	/// </summary>
	private static void Append(TermFactory factory, List<Term> merged, Term part)
	{
		if (part.Kind is TermKind.Concat)
		{
			foreach (Term inner in part.Arguments)
			{
				Append(factory, merged, inner);
			}
			return;
		}
		if (part.Kind is TermKind.ZeroExtend)
		{
			Term inner = part.Arguments[0];
			Append(factory, merged, factory.Constant(UInt128.Zero, part.Width - inner.Width));
			Append(factory, merged, inner);
			return;
		}
		if (merged.Count > 0 && TryJoin(factory, merged[^1], part) is { } joined)
		{
			merged.RemoveAt(merged.Count - 1);
			Append(factory, merged, joined);
			return;
		}
		merged.Add(part);
	}

	private static Term? TryJoin(TermFactory factory, Term high, Term low)
	{
		int width = high.Width + low.Width;
		if (high.IsConstant && low.IsConstant)
		{
			return factory.Constant((high.Value << low.Width) | low.Value, width);
		}
		if (high.Kind is TermKind.Extract && (int)high.Value >= low.Width)
		{
			Term source = high.Arguments[0];
			int start = (int)high.Value - low.Width;
			if (factory.Extract(source, start, low.Width) == low)
			{
				return factory.Extract(source, start, width);
			}
		}
		if (high.Width == 1 || high.Kind is TermKind.Linear)
		{
			Term sign = factory.SignExtend(factory.Extract(low, low.Width - 1, 1), high.Width);
			if (sign == high)
			{
				return factory.SignExtend(low, width);
			}
		}
		return null;
	}

	/// <summary>
	/// Recognizes a value of which some bits were cleared or set, which a write to a part of a register does.
	/// </summary>
	private static Term? CreateMasked(TermFactory factory, List<Term> parts, int width)
	{
		Term? source = null;
		int offset = 0;
		int end = width;
		UInt128 constants = UInt128.Zero;
		UInt128 bits = UInt128.Zero;
		foreach (Term part in parts)
		{
			int start = end - part.Width;
			if (part.IsConstant)
			{
				constants |= TermFactory.Mask(part.Width) << start;
				bits |= part.Value << start;
			}
			else if (part.Kind is not TermKind.Extract)
			{
				return null;
			}
			else if (source is null)
			{
				source = part.Arguments[0];
				offset = (int)part.Value - start;
			}
			else if (source != part.Arguments[0] || offset != (int)part.Value - start)
			{
				return null;
			}
			end = start;
		}
		if (source is null || offset < 0 || offset + width > source.Width)
		{
			return null;
		}
		Term whole = factory.Extract(source, offset, width);
		if (bits == UInt128.Zero)
		{
			return BitwiseRules.And(factory, width, [whole], ~constants & TermFactory.Mask(width));
		}
		return bits == constants ? BitwiseRules.Or(factory, width, [whole], constants) : null;
	}
}
