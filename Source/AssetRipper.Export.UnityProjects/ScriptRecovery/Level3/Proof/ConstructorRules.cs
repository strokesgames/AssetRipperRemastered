using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that a constructor calls <c>base(...)</c> or <c>this(...)</c> the way C# does it.
/// </summary>
/// <remarks>
/// C# runs the field initializers and the expressions for the arguments of that call before it, and everything else after it. None of
/// them sees the object, except that the initializers store into its fields, and an initializer does not see the arguments of the
/// constructor either.
/// </remarks>
internal static class ConstructorRules
{
	/// <summary>
	/// Describes what is wrong with the constructor calls on a path, or returns null.
	/// </summary>
	/// <param name="model">The types.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="method">The method, which need not be a constructor.</param>
	/// <param name="isEntry">Whether the path starts at the entry of the method.</param>
	/// <param name="calls">The calls of constructors on existing objects.</param>
	/// <param name="effects">The effects of the path.</param>
	public static string? FindProblem(ManagedModel model, TermFactory terms, ManagedMethod method, bool isEntry, IReadOnlyList<IlConstructorCall> calls, IReadOnlyList<Effect> effects)
	{
		ManagedType? baseType = model.GetBaseType(method.Owner);
		bool isRequired = isEntry && method.IsInstanceConstructor && method.Owner.Kind is ManagedTypeKind.Reference && baseType is not null;
		if (calls.Count != (isRequired ? 1 : 0))
		{
			return $"{calls.Count} constructor calls";
		}
		if (!isRequired)
		{
			return null;
		}
		IlConstructorCall call = calls[0];
		Term self = terms.Argument(0, method.ArgumentTypes[0]);
		if (call.HasBranchBefore)
		{
			return "the constructor call comes after a branch";
		}
		if (call.Arguments[0] != self || call.Arguments.Skip(1).Any(a => Mentions(a, t => t == self)))
		{
			return $"{call.Method} is called on or with {string.Join(", ", call.Arguments)}";
		}
		if (call.Method == method || (call.Method.Owner != method.Owner && call.Method.Owner != baseType))
		{
			return $"{call.Method} is not a constructor to call here";
		}
		Effect[] before = [.. effects.Take(call.EffectCount)];
		if (before.FirstOrDefault(e => !MayComeFirst(method, self, e, before)) is { } effect)
		{
			return $"{effect} comes before the constructor call";
		}
		bool hasInitializers = before.Any(e => e.Kind is EffectKind.Store && GetField(e.Arguments[0], self) is not null);
		return hasInitializers && (call.Method.Owner == method.Owner || !method.Owner.HasSingleConstructor)
			? $"a field gets its value before the constructor call, and {method.Owner} has other constructors"
			: null;
	}

	/// <summary>
	/// Whether the machine code of a constructor shows that the constructor of the base type does nothing, although nobody knows its code.
	/// </summary>
	/// <remarks>
	/// If the base type has a single constructor, every constructor calls that one. If the native compiler has put its code into the caller
	/// and the caller does nothing at all, then the other one does nothing either. That happens for generic base types, of which a game often
	/// has no code for the right arguments. With a second constructor, the source could have called the other one.
	/// </remarks>
	/// <param name="model">The types.</param>
	/// <param name="summaries">What is known about the methods that the machine code does call.</param>
	/// <param name="method">The constructor.</param>
	/// <param name="callee">The constructor that its source calls.</param>
	public static bool ShowsThatBaseIsEmpty(ManagedModel model, ICalleeSummaries summaries, LiftedMethod method, ManagedMethod callee)
	{
		return method.Method is { IsInstanceConstructor: true, Owner.Kind: ManagedTypeKind.Reference }
			&& callee is { IsInstanceConstructor: true, ArgumentTypes.Length: 1 }
			&& callee.Owner == model.GetBaseType(method.Method.Owner)
			&& callee.Owner.HasSingleConstructor
			&& EntryFacts.GetInitializedClasses(callee).IsEmpty
			&& !callee.Owner.HasStaticConstructor
			&& method.Blocks is [{ Exit.Kind: BlockExitKind.Return, Effects: { } effects }]
			&& effects.All(e => e is { Kind: EffectKind.Call, Method.IsInstanceConstructor: true, Arguments: [Term self] } && self == method.Terms.Argument(0, method.Method.ArgumentTypes[0]) && summaries.IsEmpty(e.Method));
	}

	/// <summary>
	/// Whether an effect can come from the initializer of a field or from an argument of the constructor call. Everything else would be
	/// a statement before that call.
	/// </summary>
	private static bool MayComeFirst(ManagedMethod method, Term self, Effect effect, Effect[] before)
	{
		if (effect.Kind is EffectKind.Store && GetField(effect.Arguments[0], self) is { } field)
		{
			return field.Owner == method.Owner && !Mentions(effect.Arguments[1], t => t.Kind is TermKind.Argument);
		}
		if (effect.Arguments.Any(a => Mentions(a, t => t == self)))
		{
			return false;
		}
		bool hasValue = effect is not ({ Kind: EffectKind.Store } or { Kind: EffectKind.Call or EffectKind.VirtualCall, Method: { IsInstanceConstructor: false, ReturnType.Kind: ManagedTypeKind.Void } });
		return hasValue || (!effect.Arguments.IsEmpty && IsInNewObject(effect.Arguments[0], before));
	}

	/// <summary>
	/// Whether an address or a reference belongs to an object that one of the effects creates. Expressions such as
	/// <c>new Unit { health = 5 }</c> store to such an object and call its methods.
	/// </summary>
	private static bool IsInNewObject(Term term, Effect[] effects)
	{
		while (term.Kind is TermKind.FieldAddress or TermKind.ElementAddress && !term.Arguments.IsEmpty)
		{
			term = term.Arguments[0];
		}
		return effects.Any(e => e.Kind is EffectKind.Allocate or EffectKind.AllocateArray && e.Result == term);
	}

	/// <summary>
	/// The field of an object in which an address lies.
	/// </summary>
	private static ManagedField? GetField(Term address, Term container)
	{
		while (address.Kind is TermKind.FieldAddress && !address.Arguments.IsEmpty)
		{
			if (address.Arguments[0] == container)
			{
				return (ManagedField)address.Tag!;
			}
			address = address.Arguments[0];
		}
		return null;
	}

	private static bool Mentions(Term term, Func<Term, bool> predicate)
	{
		HashSet<Term> visited = [];
		return Visit(term);

		bool Visit(Term part)
		{
			return visited.Add(part) && (predicate(part) || part.Arguments.Any(Visit));
		}
	}
}
