using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// A place where a method uses a member that its source cannot name, or where a constructor is missing.
/// </summary>
/// <param name="Block">The number of the block.</param>
/// <param name="Effect">The number of the effect that uses it, or the number of effects if the exit does.</param>
/// <param name="Owner">The type that declares it.</param>
/// <param name="Member">The field, method or class, or null if a new object has no constructor.</param>
/// <param name="Load">The value that is read from the field, or null if the effect itself uses the member.</param>
/// <param name="Constructed">The object whose constructor is missing, or null.</param>
internal sealed record HiddenMember(int Block, int Effect, ManagedType Owner, object? Member, Term? Load = null, Term? Constructed = null)
{
	/// <summary>
	/// Whether the place creates an object for the states of an iterator that the source has called.
	/// </summary>
	public bool IsIterator { get; init; }

	/// <summary>
	/// The object on which the method has to be called, or null if any object is right.
	/// </summary>
	public Term? Receiver { get; init; }

	/// <summary>
	/// All such places in a method, in the order of the code. A constructor of which the base type is unclear comes last.
	/// </summary>
	public static IEnumerable<HiddenMember> FindAll(ManagedModel model, EmissionRules rules, LiftedMethod method)
	{
		HashSet<Term> visited = [];
		foreach (LiftedBlock block in method.Blocks)
		{
			for (int i = 0; i <= block.Effects.Length; i++)
			{
				StoreGroup? copy = FindCopy(rules, method, block, i);
				if (Find(model, rules, method, block, i, copy, visited) is { } found)
				{
					yield return found;
				}
				if (FindPassedField(model, rules, block, i) is { } passed)
				{
					yield return passed;
				}
				if ((FindIterator(rules, block, i) ?? FindMissingConstructor(model, method, block, i)) is { } missing)
				{
					yield return missing;
				}
				i += copy is null ? 0 : copy.Count - 1;
			}
		}
		if (method.Method is { IsInstanceConstructor: true, Owner.Kind: ManagedTypeKind.Reference }
			&& model.GetBaseType(method.Method.Owner) is { } baseType
			&& !method.Blocks.Any(b => b.Effects.Any(rules.IsConstructorChain)))
		{
			yield return new HiddenMember(0, method.Blocks[0].Effects.Length, baseType, null, null, method.Terms.Argument(0, method.Method.ArgumentTypes[0]));
		}
	}

	/// <summary>
	/// Finds a new object for the states of an iterator. The source has called the iterator, and only the code of that one can create it.
	/// </summary>
	private static HiddenMember? FindIterator(EmissionRules rules, LiftedBlock block, int index)
	{
		return index < block.Effects.Length && block.Effects[index] is { Kind: EffectKind.Allocate, Type: { Definition: { } definition } type }
			&& SourceNames.FindIterators(definition).Any()
			&& !rules.CanCreate(type)
				? new HiddenMember(block.Index, index, type, type) { IsIterator = true }
				: null;
	}

	/// <summary>
	/// Finds a new object that does not go to its constructor, or a constructor that calls none of its base type.
	/// </summary>
	private static HiddenMember? FindMissingConstructor(ManagedModel model, LiftedMethod method, LiftedBlock block, int index)
	{
		if (index == block.Effects.Length)
		{
			return null;
		}
		Effect effect = block.Effects[index];
		if (effect is { Kind: EffectKind.Allocate, Type: { } type, Result: { } created })
		{
			bool isConstructed = index + 1 < block.Effects.Length
				&& block.Effects[index + 1] is { Kind: EffectKind.Call, Method: { IsInstanceConstructor: true } constructor } call
				&& constructor.Owner == type
				&& call.Arguments[0] == created;
			return isConstructed ? null : new HiddenMember(block.Index, index + 1, type, null, null, created);
		}
		bool isChain = method.Method.IsInstanceConstructor
			&& effect is { Kind: EffectKind.Call, Method.IsInstanceConstructor: true }
			&& VirtualMethods.IsThis(method.Method, effect.Arguments[0]);
		if (!isChain || effect.Method!.Owner == method.Method.Owner || model.GetBaseType(method.Method.Owner) is not { } baseType || effect.Method.Owner == baseType)
		{
			return null;
		}
		return new HiddenMember(block.Index, index, baseType, effect.Method, null, effect.Arguments[0]);
	}

	/// <summary>
	/// The stores that copy a whole structure from one place to another, starting with an effect, or null. The source does not name the
	/// fields of the structure then.
	/// </summary>
	private static StoreGroup? FindCopy(EmissionRules rules, LiftedMethod method, LiftedBlock block, int index)
	{
		return index < block.Effects.Length && block.Effects[index].Kind is EffectKind.Store
			? StoreGroup.Find(method.Terms, method.Types, block.Effects, index).LastOrDefault(g => g.Type.Kind is ManagedTypeKind.Struct && IsWhole(rules, method, block, g))
			: null;
	}

	/// <summary>
	/// Whether the source has one expression for the structure that some stores write: it comes from somewhere as a whole, it is the default
	/// value, or a constructor makes it.
	/// </summary>
	/// <remarks>
	/// The default value does not need the static constructor of the structure. If that runs right before, a method has cleared the
	/// structure, as in <c>id.Clear()</c>.
	/// </remarks>
	private static bool IsWhole(EmissionRules rules, LiftedMethod method, LiftedBlock block, StoreGroup store)
	{
		if (store.Value.Kind is TermKind.Aggregate && store.Value.Arguments.All(p => p.IsZero))
		{
			return store.First == 0 || block.Effects[store.First - 1] is not { Kind: EffectKind.ClassInitialization, Type: { } type } || type != store.Type;
		}
		return store.Value.Kind is not TermKind.Aggregate
			|| FindLocation(method, store.Value) is not null
			|| (method.Types is { } types && rules.FindConstructors(method.Terms, types, store.Value, store.Type).Any());
	}

	/// <summary>
	/// The address from which a structure is read as a whole, or null.
	/// </summary>
	private static Term? FindLocation(LiftedMethod method, Term value)
	{
		return value is { Kind: TermKind.Aggregate, Type: { } type } && method.Types?.GetLeaves(type) is { } leaves ? StructureExpressions.FindLocation(method.Terms, value, leaves) : null;
	}

	/// <summary>
	/// The base type that overrides a method which is called directly on <c>this</c>, or null if nothing between overrides it.
	/// </summary>
	private static ManagedType? FindOverride(ManagedModel model, ManagedMethod caller, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		if (!method.HasThis || method.Owner.Kind is not ManagedTypeKind.Reference || method.IsInstanceConstructor || !VirtualMethods.IsOverridable(method)
			|| !VirtualMethods.IsThis(caller, arguments[0]) || VirtualMethods.IsBaseCall(model, caller, method))
		{
			return null;
		}
		for (ManagedType? type = model.GetBaseType(caller.Owner); type is not null && type != method.Owner; type = model.GetBaseType(type))
		{
			if (type.Definition is { } definition && VirtualMethods.Hides(definition, method.Definition))
			{
				return type;
			}
		}
		return null;
	}

	/// <summary>
	/// Finds a field of which a method that the source cannot name either gets the address. The method can belong to a helper class, but
	/// only the type of the field can have the address: <c>string.Equals</c> passes the first characters to such a class.
	/// </summary>
	private static HiddenMember? FindPassedField(ManagedModel model, EmissionRules rules, LiftedBlock block, int index)
	{
		return index < block.Effects.Length
			&& block.Effects[index] is { Kind: EffectKind.Call, Method: { IsStatic: true } callee } call
			&& !rules.CanUse(callee, null)
			&& call.Arguments.Select(a => FindField(model, rules, a, false)).FirstOrDefault(f => f is not null) is { } field
				? new HiddenMember(block.Index, index, field.Owner, field)
				: null;
	}

	private static HiddenMember? Find(ManagedModel model, EmissionRules rules, LiftedMethod method, LiftedBlock block, int index, StoreGroup? copy, HashSet<Term> visited)
	{
		if (index == block.Effects.Length)
		{
			IEnumerable<Term> values = block.Exit.Edges.SelectMany(e => e.Arguments);
			return FindLoads(block.Exit.Value is null ? values : values.Prepend(block.Exit.Value));
		}
		Effect effect = block.Effects[index];
		if (FindLoads(copy is null ? effect.Arguments : [copy.Value]) is { } inside)
		{
			return inside;
		}
		switch (effect.Kind)
		{
			case EffectKind.Store when FindField(model, rules, copy?.Address ?? effect.Arguments[0], true) is { } field:
				return new HiddenMember(block.Index, index, field.Owner, field);
			case EffectKind.Call or EffectKind.VirtualCall when effect.Method is { } callee
				&& !rules.CanUse(callee, callee.IsStatic ? null : StaticTypes.Find(model, effect.Arguments[0]) ?? callee.Owner):
				return new HiddenMember(block.Index, index, callee.Owner, callee);
			case EffectKind.Call when effect.Method is { } overridden && FindOverride(model, method.Method, overridden, effect.Arguments) is { } nearest:
				return new HiddenMember(block.Index, index, nearest, overridden);
			default:
				return null;
		}

		HiddenMember? FindLoads(IEnumerable<Term> values)
		{
			return values.Select(FindLoad).FirstOrDefault(m => m is not null);
		}

		HiddenMember? FindLoad(Term term)
		{
			if (!visited.Add(term))
			{
				return null;
			}
			if (FindLocation(method, term) is { } location)
			{
				return FindField(model, rules, location, false) is { } structure ? new HiddenMember(block.Index, index, structure.Owner, structure, TermLeaves.Unwrap(term.Arguments[0])) : null;
			}
			if (term is { Kind: TermKind.Aggregate, Type: { } type } && method.Types is { } types && StructureExpressions.FindPart(method.Terms, types, term, type) is { } part)
			{
				// The source only names the fields that lead to the inner structure.
				return FindLoad(part.Structure) ?? (FindHidden(part.Path) is { } inner ? new HiddenMember(block.Index, index, inner.Owner, inner, TermLeaves.Unwrap(term.Arguments[0])) : null);
			}
			foreach (Term operand in TermLeaves.GetOperands(term))
			{
				if (FindLoad(operand) is { } inside)
				{
					return inside;
				}
			}
			if (term.Kind is TermKind.Member)
			{
				return method.Types?.GetLeaves(term.Arguments[0].Type!) is { } leaves && FindHidden(leaves[(int)term.Value].Path) is { } leaf
					? new HiddenMember(block.Index, index, leaf.Owner, leaf, term)
					: null;
			}
			return term.Kind is TermKind.Load && FindField(model, rules, term.Arguments[1], false) is { } field
				? new HiddenMember(block.Index, index, field.Owner, field, term)
				: null;
		}

		// The innermost field on the way to a part of a structure that the source cannot name. A property has to be called, even if it
		// only returns its field, because that needs a local.
		ManagedField? FindHidden(ImmutableArray<ManagedField> path)
		{
			return path.LastOrDefault(f => !rules.CanUse(f, f.Owner, false, null) || rules.FindAccessor(f, false) is not null);
		}
	}

	/// <summary>
	/// The outermost field on the way to a location that the source cannot name, or null. Whatever is inside of it needs its value first.
	/// </summary>
	/// <remarks>
	/// A property returns a copy of a structure. If something inside of it has no name, a method has to read it from that copy, so the
	/// property comes first: <c>Target.HasValue</c>.
	/// </remarks>
	private static ManagedField? FindField(ManagedModel model, EmissionRules rules, Term address, bool isWritten)
	{
		ManagedField? hidden = null;
		for (Term current = address; current is { Kind: TermKind.FieldAddress, Tag: ManagedField field }; current = current.Arguments[0])
		{
			bool isInObject = field.Owner.Kind is ManagedTypeKind.Reference;
			ManagedType? receiver = field.IsStatic ? null : isInObject ? StaticTypes.Find(model, current.Arguments[0]) ?? field.Owner : field.Owner;
			if (!rules.CanUse(field, receiver, isWritten, current.Arguments.IsEmpty ? null : current.Arguments[0])
				|| (hidden is not null && !isWritten && rules.FindAccessor(field, false) is not null))
			{
				hidden = field;
			}
			if (field.IsStatic || isInObject)
			{
				break;
			}
		}
		return hidden;
	}
}
