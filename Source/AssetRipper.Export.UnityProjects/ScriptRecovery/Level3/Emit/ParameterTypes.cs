using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds types for the parameters of blocks, which are the types of the variables in the source.
/// </summary>
/// <remarks>
/// Machine code does not say whether a number is an <see cref="int"/>, a <see cref="uint"/> or an enum. The values that a parameter
/// gets and the places where it goes often do. A wrong guess costs conversions in the source but is never wrong otherwise.
/// </remarks>
internal sealed class ParameterTypes
{
	private readonly ManagedModel model;
	private readonly LiftedMethod method;
	private readonly Dictionary<Term, ManagedType> types = [];

	/// <summary>
	/// Finds the types of some parameters.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <param name="live">The parameters.</param>
	/// <param name="known">Types that are better than those that the parameters have.</param>
	public ParameterTypes(ManagedModel model, LiftedMethod method, IReadOnlySet<Term> live, IReadOnlyDictionary<Term, ManagedType>? known = null)
	{
		this.model = model;
		this.method = method;
		List<Term> open = [];
		foreach (Term parameter in method.Blocks.SelectMany(b => b.Parameters).Where(live.Contains))
		{
			if ((known?.GetValueOrDefault(parameter) ?? parameter.Type) is { } type)
			{
				types.Add(parameter, type);
			}
			else
			{
				open.Add(parameter);
			}
		}
		// First from the values that come in, then from where they go, and a plain number if neither says anything.
		Spread(open, FindIncomingType);
		Dictionary<Term, ManagedType> uses = FindUses(open);
		Spread(open, p => FindIncomingType(p) ?? uses.GetValueOrDefault(p) ?? FindOutgoingType(p));
		while (open is [Term parameter, ..])
		{
			open.RemoveAt(0);
			types.Add(parameter, GetNumberType(parameter.Width, false));
			Spread(open, FindIncomingType);
		}
	}

	/// <summary>
	/// The type of a parameter.
	/// </summary>
	public ManagedType this[Term parameter] => types[parameter];

	/// <summary>
	/// Gives types to parameters until no other one gets one.
	/// </summary>
	private void Spread(List<Term> open, Func<Term, ManagedType?> find)
	{
		bool isChanged = open.Count > 0;
		while (isChanged)
		{
			isChanged = false;
			foreach (Term parameter in open.ToArray())
			{
				if (types.ContainsKey(parameter) || find(parameter) is { } type && types.TryAdd(parameter, type))
				{
					open.Remove(parameter);
					isChanged = true;
				}
			}
		}
	}

	private ManagedType? FindIncomingType(Term parameter)
	{
		(int index, int position) = GetPosition(parameter);
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (BlockEdge edge in block.Exit.Edges)
			{
				if (edge.Target == index && FindType(edge.Arguments[position]) is { } type && type.Width == int.Max(parameter.Width, 8))
				{
					return type;
				}
			}
		}
		return null;
	}

	private ManagedType? FindOutgoingType(Term parameter)
	{
		foreach (BlockEdge edge in method.Blocks[GetPosition(parameter).Block].Exit.Edges)
		{
			for (int i = 0; i < edge.Arguments.Length; i++)
			{
				if (edge.Arguments[i] == parameter && types.TryGetValue(method.Blocks[edge.Target].Parameters[i], out ManagedType? type))
				{
					return type;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// The type of a value on its way into a parameter, or null if it is just a number.
	/// </summary>
	private ManagedType? FindType(Term value)
	{
		if (value.Kind is TermKind.Symbol)
		{
			return types.GetValueOrDefault(value);
		}
		if (value.Width == 1 || value is { Kind: TermKind.ZeroExtend, Width: 8, Arguments: [{ Width: 1 }] })
		{
			return GetNumberType(1, false);
		}
		if (StaticTypes.Find(model, value) is { Kind: ManagedTypeKind.Integer or ManagedTypeKind.Float } type)
		{
			return type;
		}
		return NumberTypes.IsFloat(value.Kind) ? GetNumberType(value.Width, true)
			: value.Kind is TermKind.IfThenElse ? FindType(value.Arguments[1]) ?? FindType(value.Arguments[2])
			: NumberTypes.FindUnsigned(value) is { } number && FindType(number) is { Kind: ManagedTypeKind.Float } unchanged ? unchanged
			: null;
	}

	/// <summary>
	/// The types of the places where some parameters go without a change.
	/// </summary>
	private Dictionary<Term, ManagedType> FindUses(List<Term> parameters)
	{
		Dictionary<Term, ManagedType> uses = [];
		HashSet<Term> wanted = [.. parameters];
		if (wanted.Count == 0)
		{
			return uses;
		}
		HashSet<Term> visited = [];
		HashSet<Term> passed = [];
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (Effect effect in block.Effects)
			{
				for (int i = 0; i < effect.Arguments.Length; i++)
				{
					Visit(effect.Arguments[i], effect.Kind switch
					{
						EffectKind.Store when i == 1 => effect.Type,
						EffectKind.Call or EffectKind.VirtualCall => effect.Method!.ArgumentTypes[i],
						_ => null,
					});
				}
			}
			if (block.Exit.Value is { } value)
			{
				Visit(value, block.Exit.Kind is BlockExitKind.Return ? method.Method.ReturnType : null);
			}
			foreach (Term argument in block.Exit.Edges.SelectMany(e => e.Arguments))
			{
				Visit(argument, null);
			}
		}
		return uses;

		void Visit(Term term, ManagedType? type)
		{
			if (type is not null)
			{
				Add(term, type);
				if (passed.Add(term))
				{
					foreach (Term same in FindSame(term, type))
					{
						Visit(same, type);
					}
				}
			}
			if (visited.Add(term))
			{
				if (term.Kind is TermKind.Aggregate && method.Types?.GetLeaves(term.Type!) is { } leaves)
				{
					for (int i = 0; i < leaves.Length; i++)
					{
						Visit(term.Arguments[i], leaves[i].Type);
					}
					return;
				}
				bool isFloat = NumberTypes.IsFloat(term.Kind) && term.Kind is not TermKind.ConvertSignedToFloat || term.Kind is (>= TermKind.FloatEqual and <= TermKind.FloatUnordered) or TermKind.ConvertFloatToSigned;
				foreach (Term operand in TermLeaves.GetOperands(term))
				{
					Visit(operand, isFloat ? GetNumberType(operand.Width, true) : null);
				}
			}
		}

		// The parts of a value that have the same type as the whole.
		static ReadOnlySpan<Term> FindSame(Term term, ManagedType type)
		{
			return term.Kind is TermKind.IfThenElse ? term.Arguments.AsSpan()[1..]
				: type.Kind is ManagedTypeKind.Float && NumberTypes.FindUnsigned(term) is { } number ? new Term[] { number }
				: [];
		}

		void Add(Term term, ManagedType type)
		{
			Term parameter = term.Kind is TermKind.ZeroExtend && type.IsBoolean ? term.Arguments[0] : term;
			if (wanted.Contains(parameter) && type.Kind is ManagedTypeKind.Integer or ManagedTypeKind.Float && type.Width == int.Max(parameter.Width, 8))
			{
				uses.TryAdd(parameter, type);
			}
		}
	}

	private ManagedType GetNumberType(int width, bool isFloat)
	{
		return NumberTypes.Get(model, width, isFloat) ?? throw new StubException(StubReason.NotExpressible, $"variable with {width} bits");
	}

	private static (int Block, int Position) GetPosition(Term parameter)
	{
		return ((int)(uint)(parameter.Value >> 32), (int)(uint)(parameter.Value & uint.MaxValue));
	}
}
