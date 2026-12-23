using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Which local holds which value at one moment of a block.
/// </summary>
/// <remarks>
/// A value can be in several locals, but a local holds only one value. Storing another value into a local ends the old one there. A
/// local with a structure also holds the values that were read or returned to fill it.
/// </remarks>
internal sealed class LocalValues
{
	private readonly Dictionary<Term, List<(ValueLocal Local, ImmutableArray<ManagedField> Path)>> locals = [];

	/// <summary>
	/// Starts without any value.
	/// </summary>
	/// <summary>
	/// Changes whenever another value is in a local.
	/// </summary>
	public int Version { get; private set; }

	public LocalValues()
	{
	}

	/// <summary>
	/// Starts with the values of another moment.
	/// </summary>
	public LocalValues(LocalValues other)
	{
		foreach ((Term value, List<(ValueLocal, ImmutableArray<ManagedField>)> holders) in other.locals)
		{
			locals.Add(value, [.. holders]);
		}
	}

	/// <summary>
	/// Remembers that a local holds a value from now on, and nothing else any more.
	/// </summary>
	public void Keep(Term value, ValueLocal local)
	{
		foreach (Term old in GetOnlyValues(local))
		{
			locals.Remove(old);
		}
		foreach (List<(ValueLocal Local, ImmutableArray<ManagedField>)> holders in locals.Values)
		{
			holders.RemoveAll(h => h.Local == local);
		}
		Version++;
		Add(value, local, []);
	}

	/// <summary>
	/// Treats a local as if it had no value any more.
	/// </summary>
	public void Forget(ValueLocal local)
	{
		foreach (List<(ValueLocal Local, ImmutableArray<ManagedField>)> holders in locals.Values)
		{
			holders.RemoveAll(h => h.Local == local);
		}
		foreach (Term value in locals.Where(p => p.Value.Count == 0).Select(p => p.Key).ToArray())
		{
			locals.Remove(value);
		}
		Version++;
	}

	/// <summary>
	/// Remembers that a local holds a structure from now on, and with it the values that were read or returned to fill it.
	/// </summary>
	/// <param name="value">The structure.</param>
	/// <param name="local">The local.</param>
	/// <param name="leaves">The leaves of its type.</param>
	public void Keep(Term value, ValueLocal local, ImmutableArray<LayoutLeaf> leaves)
	{
		Keep(value, local);
		if (value.Kind is TermKind.Aggregate)
		{
			for (int i = 0; i < leaves.Length; i++)
			{
				if (TermLeaves.Unwrap(value.Arguments[i]).Kind is TermKind.Load or TermKind.Result)
				{
					Add(value.Arguments[i], local, leaves[i].Path);
				}
			}
		}
	}

	/// <summary>
	/// The local that holds a value and has done so for the longest time, or null.
	/// </summary>
	public ValueLocal? Find(Term value)
	{
		return locals.TryGetValue(TermLeaves.Unwrap(value), out List<(ValueLocal Local, ImmutableArray<ManagedField> Path)>? holders)
			? holders.Find(h => h.Path.IsEmpty).Local
			: null;
	}

	/// <summary>
	/// The local that has a value in one of its fields, and the way to that field, or null.
	/// </summary>
	public (ValueLocal Local, ImmutableArray<ManagedField> Path)? FindMember(Term value)
	{
		return locals.TryGetValue(TermLeaves.Unwrap(value), out List<(ValueLocal Local, ImmutableArray<ManagedField> Path)>? holders)
			&& holders.FindIndex(h => !h.Path.IsEmpty) is >= 0 and int index
				? holders[index]
				: null;
	}

	/// <summary>
	/// Whether a value can be read from a local.
	/// </summary>
	public bool Holds(Term value)
	{
		return locals.ContainsKey(TermLeaves.Unwrap(value));
	}

	/// <summary>
	/// Whether a certain local holds a value.
	/// </summary>
	public bool IsIn(Term value, ValueLocal local)
	{
		return locals.TryGetValue(TermLeaves.Unwrap(value), out List<(ValueLocal Local, ImmutableArray<ManagedField> Path)>? holders)
			&& holders.Exists(h => h.Local == local && h.Path.IsEmpty);
	}

	/// <summary>
	/// The values that are lost if another one is stored into a local.
	/// </summary>
	public Term[] GetOnlyValues(ValueLocal local)
	{
		return [.. locals.Where(p => p.Value.TrueForAll(h => h.Local == local)).Select(p => p.Key)];
	}

	private void Add(Term value, ValueLocal local, ImmutableArray<ManagedField> path)
	{
		Term key = TermLeaves.Unwrap(value);
		if (!locals.TryGetValue(key, out List<(ValueLocal, ImmutableArray<ManagedField>)>? holders))
		{
			holders = [];
			locals.Add(key, holders);
		}
		holders.Add((local, path));
		Version++;
	}
}
