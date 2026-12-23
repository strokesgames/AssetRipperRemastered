using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Computes structures and their parts.
/// </summary>
/// <remarks>
/// A structure that comes from somewhere as a whole is used as a whole. Any other one is put together in a local, field by field, and
/// <see cref="Fill"/> writes the statement for that. Whether this is necessary only depends on the value and the locals, so the planner
/// and the writer always agree.
/// </remarks>
internal sealed class StructureExpressions
{
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;
	private readonly MemoryExpressions memory;
	private readonly ITypeLayout? types;
	private readonly Dictionary<Term, ImmutableArray<(ManagedMethod Constructor, ImmutableArray<Term> Arguments)>> constructions = [];
	private readonly Dictionary<Term, (LocalValues Locals, int Version, (ManagedMethod, ImmutableArray<Term>)? Choice)> choices = [];
	private bool isInterrupted;
	private readonly HashSet<Term> constructing = [];

	/// <param name="builder">Computes everything else.</param>
	/// <param name="rules">What the source can name.</param>
	/// <param name="memory">Reads fields.</param>
	/// <param name="types">The leaves of structures, or null if the method has none.</param>
	public StructureExpressions(ExpressionBuilder builder, EmissionRules rules, MemoryExpressions memory, ITypeLayout? types)
	{
		this.builder = builder;
		this.rules = rules;
		this.memory = memory;
		this.types = types;
	}

	/// <summary>
	/// The address of a part of the structure at an address.
	/// </summary>
	public static Term GetAddress(TermFactory terms, Term address, ImmutableArray<ManagedField> path)
	{
		foreach (ManagedField field in path)
		{
			address = terms.FieldAddress(address, field);
		}
		return address;
	}

	/// <summary>
	/// The leaves of a structure.
	/// </summary>
	public ImmutableArray<LayoutLeaf> GetLeaves(ManagedType type)
	{
		return types?.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}

	/// <summary>
	/// Whether an expression gives a structure. Otherwise it needs a local that is filled first.
	/// </summary>
	public bool HasExpression(Term value, ManagedType type)
	{
		return value.Kind is not TermKind.Aggregate || ValueRules.IsMetadataHandle(value, type) || builder.HasLocal(value) || FindPart(value, type) is not null || FindLocation(value, type) is not null || FindConstructor(value, type) is not null;
	}

	/// <summary>
	/// Computes a structure.
	/// </summary>
	/// <exception cref="StubException">There is no such expression.</exception>
	public IlExpression Build(Term value, ManagedType type)
	{
		if (builder.TryBuildLeaf(value, out IlExpression? leaf, out ManagedType? actual))
		{
			return actual == type ? leaf : throw new StubException(StubReason.StructValue, $"{actual} as {type}");
		}
		if (FindPart(value, type) is { } part)
		{
			return BuildFields(part.Structure, part.Path);
		}
		if (FindLocation(value, type) is { } address)
		{
			return memory.BuildLoad(address, type, [.. value.Arguments.Select(TermLeaves.Unwrap)]);
		}
		if (FindConstructor(value, type) is { } construction)
		{
			CilOpCode opCode = construction.Constructor.IsStatic ? CilOpCodes.Call : CilOpCodes.Newobj;
			return new IlExpression(BuildArguments(construction.Constructor, construction.Arguments), new InlinedCall(opCode, MemberReferences.GetOperand(construction.Constructor)));
		}
		throw new StubException(StubReason.StructValue, type.ToString());
	}

	/// <summary>
	/// Whether a structure has to be put together from values that are in different places.
	/// </summary>
	public bool IsAssembled(Term value, ManagedType type)
	{
		return value.Kind is TermKind.Aggregate && !builder.HasLocal(value) && FindPart(value, type) is null && FindLocation(value, type) is null;
	}

	/// <summary>
	/// The constructor call that makes a structure from its parts, or null if there is none that C# could have here.
	/// </summary>
	private (ManagedMethod Constructor, ImmutableArray<Term> Arguments)? FindConstructor(Term value, ManagedType type)
	{
		if (types is null || value.Arguments.All(p => p.IsZero))
		{
			// The default value needs no constructor.
			return null;
		}
		if (choices.TryGetValue(value, out (LocalValues Locals, int Version, (ManagedMethod, ImmutableArray<Term>)? Choice) known) && known.Locals == builder.Locals && known.Version == builder.Locals.Version)
		{
			return known.Choice;
		}
		if (!constructing.Add(value))
		{
			// The structure would be an argument of its own constructor, for example of one that copies a structure.
			isInterrupted = true;
			return null;
		}
		bool wasInterrupted = isInterrupted;
		isInterrupted = false;
		try
		{
			(ManagedMethod, ImmutableArray<Term>)? choice = ChooseConstructor(value, type, types);
			if (!isInterrupted)
			{
				// Every try writes the operands once, and those try their own operands. Without this, each level would double the work.
				choices[value] = (builder.Locals, builder.Locals.Version, choice);
			}
			return choice;
		}
		finally
		{
			isInterrupted |= wasInterrupted;
			constructing.Remove(value);
		}
	}

	/// <summary>
	/// Whether the source has an expression for a structure that does not put it together from its parts.
	/// </summary>
	private bool IsNatural(Term value, ManagedType type)
	{
		return value.Kind is not TermKind.Aggregate || !IsAssembled(value, type) || FindConstructor(value, type) is { Constructor.IsStatic: true };
	}

	private (ManagedMethod Constructor, ImmutableArray<Term> Arguments)? ChooseConstructor(Term value, ManagedType type, ITypeLayout types)
	{
		if (!constructions.TryGetValue(value, out ImmutableArray<(ManagedMethod Constructor, ImmutableArray<Term> Arguments)> candidates))
		{
			candidates = [.. rules.FindOperators(builder.Terms, value, type, v => IsNatural(v, type)), .. rules.FindConstructors(builder.Terms, types, value, type)];
			constructions.Add(value, candidates);
		}
		foreach ((ManagedMethod constructor, ImmutableArray<Term> arguments) in candidates)
		{
			if (CanBuildArguments(constructor, arguments))
			{
				return (constructor, arguments);
			}
		}
		return null;
	}

	private bool CanBuildArguments(ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		for (int i = 0; i < arguments.Length; i++)
		{
			ManagedType type = GetParameter(constructor, i);
			if (type.Kind is ManagedTypeKind.Struct && !HasExpression(arguments[i], type))
			{
				return false;
			}
		}
		try
		{
			BuildArguments(constructor, arguments);
			return true;
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			return false;
		}
	}

	private ImmutableArray<IlExpression> BuildArguments(ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		return [.. arguments.Select((a, i) => builder.Build(a, GetParameter(constructor, i)))];
	}

	/// <summary>
	/// The type of an argument. That of a constructor does not count the structure itself, and an operator has none.
	/// </summary>
	private static ManagedType GetParameter(ManagedMethod method, int argument)
	{
		return method.ArgumentTypes[method.HasThis ? argument + 1 : argument];
	}

	/// <summary>
	/// Reads a part of a structure that is not in memory.
	/// </summary>
	/// <param name="member">The part, a <see cref="TermKind.Member"/>.</param>
	public IlExpression BuildMember(Term member)
	{
		Term structure = member.Arguments[0];
		return BuildFields(structure, GetLeaves(structure.Type!)[(int)member.Value].Path);
	}

	/// <summary>
	/// Reads a field of a local that is a structure.
	/// </summary>
	public IlExpression BuildLocalMember(ValueLocal local, ImmutableArray<ManagedField> path)
	{
		return AddFields(new IlExpression([], local.Load()), path);
	}

	/// <summary>
	/// Loads the address of a structure of which the machine code only has the value. Whoever gets the address must not change it.
	/// </summary>
	/// <exception cref="StubException">It is not in an argument or a local.</exception>
	public IlExpression BuildAddressOfValue(Term value)
	{
		if (value.Kind is TermKind.Argument)
		{
			return new IlExpression([], builder.LoadArgumentAddress((int)value.Value));
		}
		return builder.Locals.Find(value) is { } local ? new IlExpression([], LoadAddress(local)) : throw ExpressionBuilder.NotExpressible(value);
	}

	/// <summary>
	/// Whether the address of a structure can be loaded now.
	/// </summary>
	public bool HasAddress(Term value)
	{
		return value.Kind is TermKind.Argument || builder.Locals.Find(value) is not null;
	}

	/// <summary>
	/// Whether a term is a structure and not the address of one.
	/// </summary>
	public static bool IsValue(Term term)
	{
		return term is { Width: 0, Type.Kind: ManagedTypeKind.Struct };
	}

	/// <summary>
	/// Puts a structure together in a local, where it stays: clears the local and stores everything that is not zero.
	/// </summary>
	public IlExpression Fill(Term value, ValueLocal local)
	{
		List<IlExpression> steps = [new IlExpression([], LoadAddress(local), new CilInstruction(CilOpCodes.Initobj, MemberReferences.GetOperand(local.Type)))];
		AddStores(steps, value, local.Type, local, []);
		return new IlExpression([.. steps]);
	}

	/// <summary>
	/// The smallest structure in memory around a value that was read, if it is needed as a whole, if another part of it is needed, too, or if
	/// the source cannot name the field.
	/// </summary>
	/// <param name="load">The value.</param>
	/// <param name="position">The position at which it would be read.</param>
	/// <param name="isNeeded">Whether a value is needed later.</param>
	/// <param name="isWholeNeeded">Whether a structure is needed later.</param>
	public Term? FindStructureAround(Term load, int position, Predicate<Term> isNeeded, Predicate<Term> isWholeNeeded)
	{
		if (load.Kind is not TermKind.Load)
		{
			return null;
		}
		for (Term address = load.Arguments[1]; address is { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: false, Owner: { Kind: ManagedTypeKind.Struct } structure } field };)
		{
			address = address.Arguments[0];
			if (types?.GetLeaves(structure) is not { } leaves)
			{
				return null;
			}
			ImmutableArray<Term> values = [.. leaves.Select(l => builder.Timeline.Read(GetAddress(builder.Terms, address, l.Path), l.Type, position))];
			Term whole = builder.Terms.Aggregate(structure, values);
			if (values.Count(v => isNeeded(TermLeaves.Unwrap(v))) > 1 || !rules.CanRead(field, structure) || isWholeNeeded(whole))
			{
				return whole;
			}
		}
		return null;
	}

	private void AddStores(List<IlExpression> steps, Term value, ManagedType type, ValueLocal local, ImmutableArray<ManagedField> path)
	{
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		for (int i = 0; i < leaves.Length;)
		{
			ManagedField field = leaves[i].Path[0];
			int start = i;
			while (i < leaves.Length && leaves[i].Path[0] == field)
			{
				i++;
			}
			ImmutableArray<Term> parts = [.. Enumerable.Range(start, i - start).Select(n => builder.Terms.Member(value, n, leaves[n].Type))];
			if (parts.All(p => p.IsZero))
			{
				continue;
			}
			Term part = field.Type.Kind is ManagedTypeKind.Struct ? builder.Terms.Aggregate(field.Type, parts) : parts[0];
			ManagedMethod? setter = rules.FindAccessor(field, true);
			if (setter is null)
			{
				rules.CheckWrite(field, null, field.Owner);
			}
			else
			{
				rules.CheckCall(setter, field.Owner);
			}
			if (field.Type.Kind is ManagedTypeKind.Struct && !HasExpression(part, field.Type))
			{
				if (setter is not null)
				{
					// The property gives a copy of the structure, so the source could not fill it.
					throw new StubException(StubReason.CompilerGeneratedMember, field.ToString());
				}
				AddStores(steps, part, field.Type, local, path.Add(field));
				continue;
			}
			ImmutableArray<CilInstruction> target = [LoadAddress(local), .. path.Select(f => new CilInstruction(CilOpCodes.Ldflda, MemberReferences.GetOperand(f)))];
			if (setter is not null)
			{
				steps.Add(new IlExpression([new IlExpression([], target), builder.Build(part, field.Type)], new InlinedCall(CilOpCodes.Call, MemberReferences.GetOperand(setter))));
				continue;
			}
			steps.Add(new IlExpression([new IlExpression([], target), builder.Build(part, field.Type)], new CilInstruction(CilOpCodes.Stfld, MemberReferences.GetOperand(field))));
		}
	}

	private IlExpression BuildFields(Term structure, ImmutableArray<ManagedField> path)
	{
		return builder.TryBuildLeaf(structure, out IlExpression? leaf, out _)
			? AddFields(leaf, path)
			: throw ExpressionBuilder.NotExpressible(structure);
	}

	private IlExpression AddFields(IlExpression structure, ImmutableArray<ManagedField> path)
	{
		foreach (ManagedField field in path)
		{
			rules.CheckRead(field, field.Owner);
			structure = structure.Then(new CilInstruction(CilOpCodes.Ldfld, MemberReferences.GetOperand(field)));
		}
		return structure;
	}

	/// <summary>
	/// The structure of which a value is a field, and the way to the field.
	/// </summary>
	private (Term Structure, ImmutableArray<ManagedField> Path)? FindPart(Term value, ManagedType type)
	{
		return types is null ? null : FindPart(builder.Terms, types, value, type);
	}

	/// <inheritdoc cref="FindPart(Term, ManagedType)"/>
	public static (Term Structure, ImmutableArray<ManagedField> Path)? FindPart(TermFactory terms, ITypeLayout types, Term value, ManagedType type)
	{
		if (value.Arguments.IsEmpty || TermLeaves.Unwrap(value.Arguments[0]) is not { Kind: TermKind.Member } first)
		{
			return null;
		}
		Term structure = first.Arguments[0];
		if (types.GetLeaves(structure.Type!) is not { } outer || types.GetLeaves(type) is not { } inner)
		{
			return null;
		}
		int start = (int)first.Value;
		int depth = outer[start].Path.Length - inner[0].Path.Length;
		if (depth <= 0 || start + inner.Length > outer.Length || outer[start].Path[depth - 1].Type != type)
		{
			return null;
		}
		ImmutableArray<ManagedField> path = outer[start].Path[..depth];
		for (int i = 0; i < inner.Length; i++)
		{
			if (terms.Member(structure, start + i, inner[i].Type) != value.Arguments[i] || !outer[start + i].Path.SequenceEqual([.. path, .. inner[i].Path]))
			{
				return null;
			}
		}
		return (structure, path);
	}

	private Term? FindLocation(Term value, ManagedType type)
	{
		// A part that is in a local already was put there because it could not be read again.
		return value.Arguments.Any(a => builder.Locals.Find(a) is not null) ? null : FindLocation(builder.Terms, value, GetLeaves(type));
	}

	/// <summary>
	/// The address from which all parts of a structure were read, or null.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="value">The structure.</param>
	/// <param name="leaves">The leaves of its type.</param>
	public static Term? FindLocation(TermFactory terms, Term value, ImmutableArray<LayoutLeaf> leaves)
	{
		if (value.Arguments.IsEmpty || TermLeaves.Unwrap(value.Arguments[0]) is not { Kind: TermKind.Load } first)
		{
			return null;
		}
		Term address = first.Arguments[1];
		foreach (ManagedField _ in leaves[0].Path)
		{
			if (address.Kind is not TermKind.FieldAddress || address.Arguments.IsEmpty)
			{
				return null;
			}
			address = address.Arguments[0];
		}
		for (int i = 0; i < leaves.Length; i++)
		{
			if (TermLeaves.Unwrap(value.Arguments[i]) is not { Kind: TermKind.Load } load || load.Arguments[1] != GetAddress(terms, address, leaves[i].Path))
			{
				return null;
			}
		}
		return address;
	}

	private static CilInstruction LoadAddress(ValueLocal local)
	{
		return new CilInstruction(local.Index <= byte.MaxValue ? CilOpCodes.Ldloca_S : CilOpCodes.Ldloca, local.Variable);
	}
}
