using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Follows new objects that get their contents by statements of their own, to see whether the source can create each with one expression.
/// </summary>
/// <remarks>
/// The decompiler writes <c>new T { A = 1 }</c> or <c>new T { { "a", 1 } }</c> if statements that fill the object directly follow its
/// creation, and only one thing uses it after that. An object inside of another one is finished before the outer one gets it, so the last
/// object that was created is always the first one to be used. Only then can such statements stand where C# wants an expression.
/// </remarks>
internal sealed class NewObjects
{
	private readonly ManagedModel model;
	private readonly HashSet<Term> all = [];
	private readonly Stack<Term> open = [];

	/// <summary>
	/// Whether something has used every object.
	/// </summary>
	public bool AreUsed => open.Count == 0;

	public NewObjects(ManagedModel model)
	{
		this.model = model;
	}

	/// <summary>
	/// Whether the last effect of a statement creates an object for later ones or fills one of these.
	/// </summary>
	public bool IsPartOfOne(EffectStatement statement)
	{
		return FindCreated(statement) is not null || (FindFilled(statement.Effects[^1]) is { } target && all.Contains(target));
	}

	/// <summary>
	/// Follows a statement.
	/// </summary>
	/// <returns>Whether it is possible inside or before an expression.</returns>
	public bool TryFollow(EffectStatement statement)
	{
		foreach (Effect effect in statement.Effects)
		{
			Term? filled = FindFilled(effect) is { } target && all.Contains(target) ? target : null;
			foreach (Term argument in filled is null ? effect.Arguments.AsSpan() : effect.Arguments.AsSpan()[1..])
			{
				if (!TryUse(argument))
				{
					return false;
				}
			}
			if (filled is not null && (!open.TryPeek(out Term? last) || last != filled))
			{
				return false;
			}
		}
		if (FindCreated(statement) is { } created)
		{
			all.Add(created);
			open.Push(created);
		}
		return true;
	}

	/// <summary>
	/// The object that a statement creates and leaves in a local, or null.
	/// </summary>
	private static Term? FindCreated(EffectStatement statement)
	{
		return statement is { ResultLocal: not null, Effects: [.., { Kind: EffectKind.Allocate, Result: { } created }, { Kind: EffectKind.Call, Method.IsInstanceConstructor: true } constructor] } && constructor.Arguments[0] == created
			? created
			: null;
	}

	/// <summary>
	/// The object of which an effect sets a field or a property, or to which it adds an element. Null if it does something else.
	/// </summary>
	private Term? FindFilled(Effect effect)
	{
		return effect switch
		{
			{ Kind: EffectKind.Store } => TermLeaves.GetHolder(effect.Arguments[0]),
			{ Kind: EffectKind.Call or EffectKind.VirtualCall, Method: { IsStatic: false, IsInstanceConstructor: false } method } when IsSetter(method) || IsAdd(method) => effect.Arguments[0],
			_ => null,
		};
	}

	private static bool IsSetter(ManagedMethod method)
	{
		return method.ArgumentTypes.Length == 2 && method.Definition.DeclaringType!.Properties.Any(p => p.SetMethod == method.Definition);
	}

	/// <summary>
	/// Whether C# calls a method for the elements between the braces.
	/// </summary>
	private bool IsAdd(ManagedMethod method)
	{
		return method.Name == "Add" && method.ArgumentTypes.Length > 1
			&& model.GetInterfaces(method.Owner).Any(i => i.Definition is { Name.Value: "IEnumerable", Namespace.Value: "System.Collections" });
	}

	/// <summary>
	/// Uses a value, which can be the last object but nothing that is made of an object.
	/// </summary>
	private bool TryUse(Term value)
	{
		return all.Contains(value) ? open.TryPeek(out Term? last) && last == value && open.Pop() == value : !all.Any(o => TermSearch.Mentions(value, o));
	}
}
