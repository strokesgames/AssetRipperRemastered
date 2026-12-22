using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Guesses the arguments of a call from the code that took its place.
/// </summary>
/// <remarks>
/// It lays the values of the callee next to those of the caller. Where the callee uses a parameter, the caller has the argument. Values
/// that look different are skipped, because an argument can make a value simpler. So this is only a guess, which has to be tried.
/// </remarks>
internal sealed class ArgumentFinder
{
	private readonly TermFactory terms;
	private readonly CalleeMeaning callee;
	private readonly Term?[] found;

	/// <summary>
	/// Whether every argument is known.
	/// </summary>
	public bool IsComplete => !found.Contains(null);

	/// <summary>
	/// The arguments. Only meaningful if every one is known.
	/// </summary>
	public ImmutableArray<Term> Arguments => [.. found.Select(a => a!)];

	/// <param name="terms">The factory of the caller.</param>
	/// <param name="callee">The method.</param>
	public ArgumentFinder(TermFactory terms, CalleeMeaning callee)
	{
		this.terms = terms;
		this.callee = callee;
		found = new Term?[callee.Arguments.Length];
	}

	/// <summary>
	/// A finder that knows the same arguments and can learn more without changing this one.
	/// </summary>
	public ArgumentFinder Clone()
	{
		ArgumentFinder clone = new(terms, callee);
		found.CopyTo(clone.found, 0);
		return clone;
	}

	/// <summary>
	/// Notes an argument that is known from elsewhere.
	/// </summary>
	public void Set(int index, Term argument)
	{
		found[index] ??= argument;
	}

	/// <summary>
	/// Compares a value of the callee with one of the caller that should be the same.
	/// </summary>
	public void Compare(Term original, Term value)
	{
		if (original.Kind is TermKind.Argument)
		{
			int index = (int)original.Value;
			int width = callee.Arguments[index].Width;
			if (original.Width == value.Width)
			{
				// A bool is a bit here and has more of them as an argument.
				found[index] ??= width == value.Width ? value : terms.ZeroExtend(value, width);
			}
			return;
		}
		if (!LooksLike(original, value))
		{
			return;
		}
		if (IsWideArgument(original))
		{
			Compare(original.Arguments[0], terms.Truncate(value, original.Arguments[0].Width));
			return;
		}
		if (original.Kind is TermKind.Linear)
		{
			CompareSums(original, value);
			return;
		}
		if (original.Kind is TermKind.Multiply && value.Kind is TermKind.Linear)
		{
			CompareFactors(original, value);
			return;
		}
		if (IsCommutative(original.Kind))
		{
			List<Term> open = [.. value.Arguments];
			foreach (Term operand in original.Arguments.OrderBy(a => a.Kind is TermKind.Argument))
			{
				if (open.FirstOrDefault(v => LooksLike(operand, v)) is { } match)
				{
					open.Remove(match);
					Compare(operand, match);
				}
			}
			return;
		}
		// The memory of a load says nothing about the arguments.
		for (int i = original.Kind is TermKind.Load ? 1 : 0; i < original.Arguments.Length; i++)
		{
			Compare(original.Arguments[i], value.Arguments[i]);
		}
	}

	/// <summary>
	/// Compares two sums. What is left without the parts that look alike is the one argument that is not known yet.
	/// </summary>
	private void CompareSums(Term original, Term value)
	{
		unchecked
		{
			List<(Term Part, UInt128 Factor)> open = GetParts(value);
			List<(Term Part, UInt128 Factor)> parameters = [];
			foreach ((Term part, UInt128 factor) in GetParts(original))
			{
				if (part.Kind is TermKind.Argument)
				{
					parameters.Add((part, factor));
					continue;
				}
				int position = open.FindIndex(o => o.Factor == factor && LooksLike(part, o.Part));
				if (position < 0)
				{
					return;
				}
				Compare(part, open[position].Part);
				open.RemoveAt(position);
			}
			foreach ((Term parameter, UInt128 factor) in parameters.ToList())
			{
				Term? known = found[(int)parameter.Value];
				int position = known is null ? -1 : open.IndexOf((known, factor));
				if (position >= 0)
				{
					open.RemoveAt(position);
					parameters.Remove((parameter, factor));
				}
			}
			UInt128 constant = GetConstant(value) - GetConstant(original);
			while (parameters.Count > 1 && open.Count > 0)
			{
				int position = open.FindIndex(o => o.Factor == parameters[0].Factor);
				if (position < 0)
				{
					return;
				}
				Compare(parameters[0].Part, open[position].Part);
				open.RemoveAt(position);
				parameters.RemoveAt(0);
			}
			if (parameters is not [(Term last, UInt128 lastFactor)])
			{
				return;
			}
			bool isSubtracted = lastFactor == TermFactory.Mask(original.Width);
			if (lastFactor == UInt128.One || isSubtracted)
			{
				LinearSum rest = new(terms, original.Width);
				UInt128 sign = isSubtracted ? UInt128.Zero - UInt128.One : UInt128.One;
				rest.Add(terms.Constant(constant & TermFactory.Mask(original.Width), original.Width), sign);
				foreach ((Term part, UInt128 factor) in open)
				{
					rest.Add(part, factor * sign);
				}
				Compare(last, rest.ToTerm());
			}
		}
	}

	/// <summary>
	/// Compares a product with one that has a constant in place of the last argument.
	/// </summary>
	private void CompareFactors(Term original, Term value)
	{
		foreach (Term operand in original.Arguments)
		{
			Compare(operand, operand.Kind is TermKind.Argument ? terms.Constant(value.Factors[0], value.Width) : value.Arguments[0]);
		}
	}

	private static List<(Term Part, UInt128 Factor)> GetParts(Term sum)
	{
		return sum.Kind switch
		{
			TermKind.Linear => [.. sum.Arguments.Zip(sum.Factors)],
			TermKind.Constant => [],
			_ => [(sum, UInt128.One)],
		};
	}

	private static UInt128 GetConstant(Term sum)
	{
		return sum.Kind is TermKind.Linear or TermKind.Constant ? sum.Value : UInt128.Zero;
	}

	/// <summary>
	/// Whether two values do the same thing with some operands.
	/// </summary>
	public static bool LooksLike(Term original, Term value)
	{
		if (original.Kind is TermKind.Argument)
		{
			return original.Width == value.Width;
		}
		if (IsWideArgument(original))
		{
			return original.Width == value.Width && (value.Kind is TermKind.Constant || value.Kind == original.Kind);
		}
		if (original.Kind is TermKind.Linear)
		{
			// A constant argument is a part of the constant of the sum.
			List<(Term Part, UInt128 Factor)> parts = GetParts(value);
			return original.Width == value.Width
				&& (original.Value == GetConstant(value) || original.Arguments.Any(a => a.Kind is TermKind.Argument))
				&& GetParts(original).All(o => o.Part.Kind is TermKind.Argument || parts.Any(p => p.Factor == o.Factor && LooksLike(o.Part, p.Part)));
		}
		if (original.Kind is TermKind.Multiply && value is { Kind: TermKind.Linear, Arguments: [Term factor] })
		{
			// A constant argument is the factor of a sum with one part.
			return original.Arguments is [Term first, Term second]
				&& original.Width == value.Width
				&& value.Value == UInt128.Zero
				&& (first.Kind is TermKind.Argument ? LooksLike(second, factor) : second.Kind is TermKind.Argument && LooksLike(first, factor));
		}
		return original.Kind == value.Kind
			&& original.Width == value.Width
			&& Equals(original.Tag, value.Tag)
			&& original.Arguments.Length == value.Arguments.Length
			&& (original.Value == value.Value || original.Kind is TermKind.Result or TermKind.Memory or TermKind.Symbol);
	}

	/// <summary>
	/// Whether a value is a small argument in a larger register.
	/// </summary>
	private static bool IsWideArgument(Term term)
	{
		return term is { Kind: TermKind.ZeroExtend or TermKind.SignExtend, Arguments: [{ Kind: TermKind.Argument }] };
	}

	private static bool IsCommutative(TermKind kind)
	{
		return kind is TermKind.Multiply or TermKind.And or TermKind.Or or TermKind.Xor or TermKind.Equal
			or TermKind.FloatAdd or TermKind.FloatMultiply or TermKind.FloatEqual or TermKind.FloatEqualOrUnordered or TermKind.FloatUnordered;
	}
}
