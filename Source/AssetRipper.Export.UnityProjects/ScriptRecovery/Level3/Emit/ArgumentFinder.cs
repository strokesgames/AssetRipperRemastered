using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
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
	private readonly Dictionary<(int Argument, int Leaf), Term> leaves = [];
	private readonly int?[] variables;
	private TermTransfer? simplifier;
	private int simplifiedConstants;

	/// <summary>
	/// Whether to learn nothing from a comparison like <c>a == b</c> or <c>a == null &amp;&amp; b == null</c> as long as both arguments are
	/// open, because it looks the same with the two exchanged. Something else mostly says which one is which.
	/// </summary>
	public bool IsCautious { get; set; }

	/// <summary>
	/// The first comparison of two arguments from which it has learned nothing, and the values that the caller compares.
	/// </summary>
	public (int First, int Second, Term A, Term B)? Exchangeable { get; private set; }

	/// <summary>
	/// Whether every argument and every frame variable is known.
	/// </summary>
	public bool IsComplete => variables.All(v => v is not null) && Enumerable.Range(0, found.Length).All(i => Get(i) is not null);

	/// <summary>
	/// The arguments. Only meaningful if every one is known.
	/// </summary>
	public ImmutableArray<Term> Arguments => [.. Enumerable.Range(0, found.Length).Select(i => Get(i)!)];

	/// <summary>
	/// The variables of the caller that have the place of those of the callee. Only meaningful if every one is known.
	/// </summary>
	public ImmutableArray<int> Variables => [.. variables.Select(v => v!.Value)];

	/// <param name="terms">The factory of the caller.</param>
	/// <param name="callee">The method.</param>
	public ArgumentFinder(TermFactory terms, CalleeMeaning callee)
	{
		this.terms = terms;
		this.callee = callee;
		found = new Term?[callee.Arguments.Length];
		variables = new int?[callee.Variables.Length];
	}

	/// <summary>
	/// A finder that knows the same arguments and can learn more without changing this one.
	/// </summary>
	public ArgumentFinder Clone()
	{
		ArgumentFinder clone = new(terms, callee);
		clone.IsCautious = IsCautious;
		found.CopyTo(clone.found, 0);
		variables.CopyTo(clone.variables, 0);
		foreach (((int, int) key, Term leaf) in leaves)
		{
			clone.leaves.Add(key, leaf);
		}
		return clone;
	}

	/// <summary>
	/// A finder that knows the same arguments, except that one of them is null.
	/// </summary>
	public ArgumentFinder CloneWithNull(int index)
	{
		ArgumentFinder clone = Clone();
		clone.found[index] = terms.Constant(UInt128.Zero, 64);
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
	/// Whether one of some arguments is known to be a constant, so that a condition of the callee that depends on them can be one.
	/// </summary>
	/// <param name="arguments">The arguments, from <see cref="CalleeMeaning.GetExitArguments"/>.</param>
	public bool HasConstant(ulong arguments)
	{
		for (int i = 0; i < found.Length; i++)
		{
			if (found[i] is { IsConstant: true } && (arguments & CalleeMeaning.GetArgumentBit(i)) != 0)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// A value of the callee, simplified with the arguments that are known to be constants. The others keep their place.
	/// </summary>
	public Term Simplify(Term original)
	{
		// An argument is never forgotten, so the number of constants says whether there are new ones.
		int count = CountConstants();
		if (simplifier is null || count != simplifiedConstants)
		{
			simplifier = new TermTransfer(terms, FindPlace);
			simplifiedConstants = count;
		}
		// Without a value for it, there is the result of a call in it.
		return simplifier.TryGet(original) ?? original;
	}

	private int CountConstants()
	{
		int count = 0;
		foreach (Term? argument in found)
		{
			if (argument is { IsConstant: true })
			{
				count++;
			}
		}
		return count;
	}

	/// <summary>
	/// A leaf of the callee in a simplified value.
	/// </summary>
	private Term? FindPlace(Term leaf)
	{
		switch (leaf.Kind)
		{
			case TermKind.Argument:
				int index = (int)leaf.Value;
				Term argument = found[index] is { IsConstant: true } constant ? constant : terms.Argument(index, callee.Method.Method.ArgumentTypes[index]);
				// A bool is a bit here and has more of them as an argument.
				return argument.Width == leaf.Width ? argument : terms.Truncate(argument, leaf.Width);
			case TermKind.VariableAddress:
				return terms.VariableAddress((int)leaf.Value, (ManagedType)leaf.Tag!);
			case TermKind.Memory:
				// Which memory it is makes no difference for the arguments.
				return terms.Memory(0, 0);
			default:
				// It is the result of a call or a parameter of a block.
				return null;
		}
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
		if (original.Kind is TermKind.VariableAddress)
		{
			if (value.Kind is TermKind.VariableAddress && value.Tag == original.Tag)
			{
				variables[(int)original.Value] ??= (int)value.Value;
			}
			return;
		}
		if (IsStructureLeaf(original))
		{
			if (original.Width == value.Width)
			{
				leaves.TryAdd(((int)original.Arguments[0].Value, (int)original.Value), value);
			}
			return;
		}
		if (FindReceiver(original, value) is { } receiver)
		{
			found[receiver.Index] ??= receiver.Structure;
			return;
		}
		if (original.Kind is TermKind.FloatMultiply && value.IsConstant && original.Arguments is [Term first, Term second])
		{
			// The product of a constant argument is one number.
			(Term operand, Term factor) = first.IsConstant ? (second, first) : (first, second);
			if (factor.IsConstant && FindFactor(value, factor) is { } other)
			{
				Compare(operand, other);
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
			if (IsCautious && original.Arguments.Count(a => IsOpen(a) || (FindTested(a) is { } tested && IsOpen(tested))) > 1)
			{
				bool isNullTest = Array.TrueForAll([.. original.Arguments, .. value.Arguments], a => FindTested(a) is not null);
				if ((isNullTest ? [.. original.Arguments.Select(a => FindTested(a)!)] : original.Arguments) is [{ Kind: TermKind.Argument } one, { Kind: TermKind.Argument } other]
					&& (isNullTest ? [.. value.Arguments.Select(a => FindTested(a)!)] : value.Arguments) is [Term a, Term b]
					&& a.Width == one.Width
					&& b.Width == other.Width)
				{
					Exchangeable ??= ((int)one.Value, (int)other.Value, a, b);
				}
				return;
			}
			List<Term> open = [.. value.Arguments];
			foreach (Term operand in original.Arguments.OrderBy(a => !IsParameter(a) ? 0 : GetKnown(a) is null ? 2 : 1))
			{
				Term? known = IsParameter(operand) ? GetKnown(operand) : null;
				if ((known is not null && open.Contains(known) ? known : open.FirstOrDefault(v => LooksLike(operand, v))) is { } match)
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
	/// The number that gives a product with a constant. Division undoes a multiplication, but both round, so the numbers next to the quotient
	/// can be right as well. The source has most likely the one with the fewest digits.
	/// </summary>
	private Term? FindFactor(Term product, Term factor)
	{
		if (!FloatFacts.TryCompute(TermKind.FloatDivide, product, terms.Constant(factor.Value, factor.Width), out UInt128 quotient))
		{
			return null;
		}
		Term? best = null;
		int length = int.MaxValue;
		for (int distance = -2; distance <= 2; distance++)
		{
			Term candidate = terms.Constant(quotient.Equals(UInt128.Zero) ? quotient : (UInt128)((Int128)quotient + distance), product.Width);
			if (FloatFacts.TryCompute(TermKind.FloatMultiply, candidate, terms.Constant(factor.Value, factor.Width), out UInt128 result) && result == product.Value)
			{
				int digits = FloatFacts.GetText(candidate).Length;
				if (digits < length)
				{
					best = candidate;
					length = digits;
				}
			}
		}
		return best;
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
				if (IsParameter(part))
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
				Term? known = GetKnown(parameter);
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
			Compare(operand, IsParameter(operand) ? terms.Constant(value.Factors[0], value.Width) : value.Arguments[0]);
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
	public bool LooksLike(Term original, Term value)
	{
		if (FindReceiver(original, value) is not null)
		{
			return true;
		}
		if (IsParameter(original))
		{
			return original.Width == value.Width;
		}
		if (original.Kind is TermKind.FloatMultiply && value.IsConstant)
		{
			return original.Width == value.Width && original.Arguments.Any(a => a.IsConstant);
		}
		if (IsWideArgument(original))
		{
			return original.Width == value.Width && (value.Kind is TermKind.Constant || value.Kind == original.Kind);
		}
		if (original.Kind is TermKind.Linear)
		{
			return LooksLikeSum(original, value);
		}
		if (original.Kind is TermKind.Multiply && value is { Kind: TermKind.Linear, Arguments: [Term factor] })
		{
			// A constant argument is the factor of a sum with one part.
			return original.Arguments is [Term first, Term second]
				&& original.Width == value.Width
				&& value.Value == UInt128.Zero
				&& (IsParameter(first) ? LooksLike(second, factor) : IsParameter(second) && LooksLike(first, factor));
		}
		return original.Kind == value.Kind
			&& original.Width == value.Width
			&& Equals(original.Tag, value.Tag)
			&& original.Arguments.Length == value.Arguments.Length
			&& (original.Value == value.Value || original.Kind is TermKind.Result or TermKind.Memory or TermKind.Symbol or TermKind.VariableAddress);
	}

	private bool LooksLikeSum(Term original, Term value)
	{
		// A constant argument is a part of the constant of the sum.
		if (original.Width != value.Width || (original.Value != GetConstant(value) && !original.Arguments.Any(IsParameter)))
		{
			return false;
		}
		List<(Term Part, UInt128 Factor)> parts = GetParts(value);
		return GetParts(original).All(o => IsParameter(o.Part) || parts.Any(p => p.Factor == o.Factor && LooksLike(o.Part, p.Part)));
	}

	/// <summary>
	/// The structure of the caller to which a managed pointer of the callee leads, if the caller has the structure in registers.
	/// </summary>
	/// <param name="original">What the callee reads through the pointer.</param>
	/// <param name="value">The part of a structure that the caller has instead.</param>
	private (int Index, Term Structure)? FindReceiver(Term original, Term value)
	{
		if (original.Kind is not TermKind.Load || value.Kind is not TermKind.Member || original.Width != value.Width || callee.Method.Types is not { } types)
		{
			return null;
		}
		return FindReceiver(original, value, types);
	}

	private (int Index, Term Structure)? FindReceiver(Term original, Term value, ITypeLayout types)
	{
		Term root = original.Arguments[1];
		while (root is { Kind: TermKind.FieldAddress, Arguments: [Term container] })
		{
			root = container;
		}
		if (root.Kind is not TermKind.Argument
			|| callee.Method.Method.ArgumentTypes[(int)root.Value] is not { Kind: ManagedTypeKind.ByReference, ElementType: { Kind: ManagedTypeKind.Struct } type }
			|| StructurePlace.FindPath(original.Arguments[1], root) is not { } path
			|| types.GetLeaves(value.Arguments[0].Type!) is not { } outer
			|| types.GetLeaves(type) is not { } inner)
		{
			return null;
		}
		Term structure = value.Arguments[0];
		int first = (int)value.Value - Enumerable.Range(0, inner.Length).FirstOrDefault(i => inner[i].Path.SequenceEqual(path), outer.Length);
		if (first < 0 || first + inner.Length > outer.Length || !outer[(int)value.Value].Path.AsSpan().EndsWith(path.AsSpan()))
		{
			return null;
		}
		return ((int)root.Value, terms.Aggregate(type, [.. inner.Select((l, i) => terms.Member(structure, first + i, l.Type))]));
	}

	/// <summary>
	/// An argument, put together from its parts if it is a structure of which only those are known.
	/// </summary>
	private Term? Get(int index)
	{
		if (found[index] is { } argument)
		{
			return argument;
		}
		ManagedType type = callee.Method.Method.ArgumentTypes[index];
		if (type.Kind is not ManagedTypeKind.Struct || callee.Method.Types?.GetLeaves(type) is not { } parts)
		{
			return null;
		}
		ImmutableArray<Term>.Builder values = ImmutableArray.CreateBuilder<Term>(parts.Length);
		for (int i = 0; i < parts.Length; i++)
		{
			if (!leaves.TryGetValue((index, i), out Term? value))
			{
				return null;
			}
			values.Add(value);
		}
		return terms.Aggregate(type, values.MoveToImmutable());
	}

	/// <summary>
	/// The value of an argument or of a part of one, or null if it is not known.
	/// </summary>
	private Term? GetKnown(Term parameter)
	{
		return parameter.Kind is TermKind.Argument
			? found[(int)parameter.Value]
			: leaves.GetValueOrDefault(((int)parameter.Arguments[0].Value, (int)parameter.Value));
	}

	private bool IsOpen(Term term)
	{
		return IsParameter(term) && GetKnown(term) is null;
	}

	/// <summary>
	/// The value that a condition compares with null or zero, or null if it is something else.
	/// </summary>
	private static Term? FindTested(Term condition)
	{
		return condition is not { Kind: TermKind.Equal, Arguments: [Term a, Term b] } ? null
			: b.IsZero ? a
			: a.IsZero ? b
			: null;
	}

	/// <summary>
	/// Whether a value is an argument or a part of one.
	/// </summary>
	private static bool IsParameter(Term term)
	{
		return term.Kind is TermKind.Argument || IsStructureLeaf(term);
	}

	/// <summary>
	/// Whether a value is a part of an argument that is a structure.
	/// </summary>
	private static bool IsStructureLeaf(Term term)
	{
		return term is { Kind: TermKind.Member, Arguments: [{ Kind: TermKind.Argument }] };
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
