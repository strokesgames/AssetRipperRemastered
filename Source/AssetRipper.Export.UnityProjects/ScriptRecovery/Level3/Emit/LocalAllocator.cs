using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Creates IL locals and remembers which one holds which value.
/// </summary>
/// <remarks>
/// A local is written once and never used for another value, so the decompiler sees one variable for one value.
/// </remarks>
internal sealed class LocalAllocator
{
	private readonly List<ValueLocal> locals = [];
	private readonly Dictionary<Term, ValueLocal> values = [];
	private readonly Dictionary<Term, (ValueLocal, ImmutableArray<ManagedField>)> members = [];

	/// <summary>
	/// The types of the locals.
	/// </summary>
	public ImmutableArray<ManagedType> Types => [.. locals.Select(l => l.Type)];

	/// <summary>
	/// Adds a local.
	/// </summary>
	public ValueLocal Add(ManagedType type)
	{
		ValueLocal local = ValueLocal.Create(locals.Count, type);
		locals.Add(local);
		return local;
	}

	/// <summary>
	/// Remembers that a local holds a value from now on.
	/// </summary>
	public void Keep(Term value, ValueLocal local)
	{
		values.Add(TermLeaves.Unwrap(value), local);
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
				Term part = TermLeaves.Unwrap(value.Arguments[i]);
				if (part.Kind is TermKind.Load or TermKind.Result)
				{
					members.TryAdd(part, (local, leaves[i].Path));
				}
			}
		}
	}

	/// <summary>
	/// The local that has a value in one of its fields, and the way to that field, or null.
	/// </summary>
	public (ValueLocal Local, ImmutableArray<ManagedField> Path)? FindMember(Term value)
	{
		return members.TryGetValue(TermLeaves.Unwrap(value), out (ValueLocal, ImmutableArray<ManagedField>) member) ? member : null;
	}

	/// <summary>
	/// Whether a value can be read from a local.
	/// </summary>
	public bool Holds(Term value)
	{
		Term key = TermLeaves.Unwrap(value);
		return values.ContainsKey(key) || members.ContainsKey(key);
	}

	/// <summary>
	/// The local that holds a value, or null.
	/// </summary>
	public ValueLocal? Find(Term value)
	{
		return values.GetValueOrDefault(TermLeaves.Unwrap(value));
	}
}
