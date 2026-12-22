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
		if (effects.Take(call.EffectCount).FirstOrDefault(e => !MayComeFirst(method, self, e)) is { } effect)
		{
			return $"{effect} comes before the constructor call";
		}
		bool hasInitializers = effects.Take(call.EffectCount).Any(e => e.Kind is EffectKind.Store);
		return hasInitializers && (call.Method.Owner == method.Owner || !method.Owner.HasSingleConstructor)
			? $"a field gets its value before the constructor call, and {method.Owner} has other constructors"
			: null;
	}

	/// <summary>
	/// Whether an effect can come from the initializer of a field or from an argument of the constructor call. Everything else would be
	/// a statement before that call.
	/// </summary>
	private static bool MayComeFirst(ManagedMethod method, Term self, Effect effect)
	{
		if (effect.Kind is EffectKind.Store)
		{
			return GetField(effect.Arguments[0], self) is { } field && field.Owner == method.Owner && !Mentions(effect.Arguments[1], t => t.Kind is TermKind.Argument);
		}
		bool isStatement = effect is { Kind: EffectKind.Call, Method: { IsInstanceConstructor: false, ReturnType.Kind: ManagedTypeKind.Void } };
		return !isStatement && !effect.Arguments.Any(a => Mentions(a, t => t == self));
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
