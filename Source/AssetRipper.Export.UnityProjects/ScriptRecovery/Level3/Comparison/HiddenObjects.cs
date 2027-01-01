using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Brings what a body does with the objects of the compiler into one form.
/// </summary>
/// <remarks>
/// <para>
/// The source does not say when the object with the variables of a lambda expression is created, or that there is an array or a box for the
/// arguments of a call. Nobody can see such an object before it leaves the method. So it waits, with all that is stored in it, until
/// something gets it. An object that nothing gets is left out.
/// </para>
/// <para>
/// These objects are counted apart from everything else, see <see cref="EffectRecorder.IsCountedApart"/>.
/// </para>
/// </remarks>
internal static class HiddenObjects
{
	/// <summary>
	/// How deep the length of an array is in a condition about an index: a negation, a comparison and the extension of the length.
	/// </summary>
	private const int MaximumDepth = 4;

	/// <summary>
	/// Whether an effect creates such an object.
	/// </summary>
	public static bool IsHidden(EffectKind kind, ManagedType type)
	{
		return kind switch
		{
			EffectKind.Box => true,
			EffectKind.Allocate => type.Definition is { } definition && SourceNames.IsClosure(definition),
			EffectKind.AllocateArray => type.Definition is { Namespace.Value: "System", Name.Value: nameof(String) or nameof(Object) },
			_ => false,
		};
	}

	/// <summary>
	/// Whether an effect has created such an object.
	/// </summary>
	public static bool IsHidden(Effect effect)
	{
		return IsApart(effect.Result);
	}

	/// <summary>
	/// The effects of a path in that form.
	/// </summary>
	/// <param name="effects">The effects.</param>
	/// <param name="result">What the method returns or throws, or null.</param>
	/// <param name="isInvisible">Whether nobody can see what is stored at an address, or null if that is only so for the fields that keep a delegate.</param>
	public static List<Effect> Arrange(IReadOnlyList<Effect> effects, Term? result, Func<Term, bool>? isInvisible)
	{
		List<Effect> output = [];
		Dictionary<Term, List<Effect>> waiting = [];
		Dictionary<Term, List<Term>> known = [];
		foreach (Effect effect in effects)
		{
			if (effect.Kind is EffectKind.Store && (DelegateCaches.IsCache(effect.Arguments[0]) || (isInvisible is not null && isInvisible.Invoke(effect.Arguments[0]))))
			{
				continue;
			}
			if (effect is { Kind: EffectKind.ClassInitialization, Type.Kind: ManagedTypeKind.Integer or ManagedTypeKind.Float })
			{
				// The type of a number only has constants, so nobody can see when it is initialized. A box does not need it, and a call does.
				continue;
			}
			if (IsApart(effect.Result))
			{
				waiting.Add(effect.Result!, [effect]);
				continue;
			}
			if (FindOwner(effect) is { } owner && waiting.TryGetValue(owner, out List<Effect>? own))
			{
				own.Add(effect);
				continue;
			}
			Release(effect);
			output.Add(effect);
		}
		if (result is not null)
		{
			foreach (Term used in FindApart(result, known))
			{
				ReleaseObject(used);
			}
		}
		return output;

		void Release(Effect effect)
		{
			foreach (Term argument in effect.Arguments)
			{
				foreach (Term used in FindApart(argument, known))
				{
					ReleaseObject(used);
				}
			}
		}

		void ReleaseObject(Term used)
		{
			if (waiting.Remove(used, out List<Effect>? own))
			{
				foreach (Effect effect in own)
				{
					Release(effect);
				}
				output.AddRange(own);
			}
		}
	}

	/// <summary>
	/// Counts the objects in the order in which they are left.
	/// </summary>
	public static (List<Effect> Effects, Term? Result) Renumber(TermFactory terms, List<Effect> effects, Term? result)
	{
		Dictionary<Term, Term> names = [];
		bool isInOrder = true;
		foreach (Effect effect in effects.Where(e => IsApart(e.Result)))
		{
			Term name = terms.Result(EffectRecorder.ApartBlock, names.Count, effect.Result!.Type!);
			isInOrder &= name == effect.Result;
			names.Add(effect.Result, name);
		}
		return isInOrder
			? (effects, result)
			: ([.. effects.Select(Rename)], result is null ? null : terms.Substitute(result, names));

		Effect Rename(Effect effect)
		{
			return new Effect(effect.Kind, effect.Origin, [.. effect.Arguments.Select(a => terms.Substitute(a, names))], effect.Type, effect.Method, effect.Exception,
				effect.Result is { } own && names.TryGetValue(own, out Term? name) ? name : effect.Result, effect.Evidence);
		}
	}

	private static bool IsApart(Term? term)
	{
		return term is { Kind: TermKind.Result } && (int)(term.Value >> 32) == EffectRecorder.ApartBlock;
	}

	/// <summary>
	/// The object that an effect fills or checks, without anybody else getting it.
	/// </summary>
	private static Term? FindOwner(Effect effect)
	{
		Term? place = effect.Kind switch
		{
			EffectKind.Store or EffectKind.NullCheck => effect.Arguments[0],
			// The check of an index or of the type of an element.
			EffectKind.ThrowIf => FindArray(effect.Arguments[0], 0),
			_ => null,
		};
		while (place is { Kind: TermKind.FieldAddress or TermKind.ElementAddress, Arguments: [Term container, ..] })
		{
			place = container;
		}
		return IsApart(place) ? place : null;
	}

	/// <summary>
	/// The array that a condition is about. It is near the top. Deeper down are the parts of the index, of which there can be endlessly many.
	/// </summary>
	private static Term? FindArray(Term condition, int depth)
	{
		return condition.Kind switch
		{
			TermKind.ArrayLength => condition.Arguments[0],
			TermKind.FitsArray => condition.Arguments[1],
			_ when depth == MaximumDepth => null,
			_ => condition.Arguments.Select(a => FindArray(a, depth + 1)).FirstOrDefault(a => a is not null),
		};
	}

	/// <summary>
	/// The length of an array in a condition about an index, or null.
	/// </summary>
	/// <param name="condition">The condition.</param>
	/// <param name="depth">Zero.</param>
	public static Term? FindLength(Term condition, int depth)
	{
		return condition.Kind is TermKind.ArrayLength ? condition
			: depth == MaximumDepth ? null
			: condition.Arguments.Select(a => FindLength(a, depth + 1)).FirstOrDefault(a => a is not null);
	}

	/// <summary>
	/// The objects that occur in a value.
	/// </summary>
	private static List<Term> FindApart(Term term, Dictionary<Term, List<Term>> known)
	{
		if (IsApart(term))
		{
			return [term];
		}
		if (term.Arguments.IsEmpty)
		{
			return [];
		}
		if (!known.TryGetValue(term, out List<Term>? result))
		{
			result = [];
			foreach (Term argument in term.Arguments)
			{
				result.AddRange(FindApart(argument, known).Except(result));
			}
			known.Add(term, result);
		}
		return result;
	}
}
