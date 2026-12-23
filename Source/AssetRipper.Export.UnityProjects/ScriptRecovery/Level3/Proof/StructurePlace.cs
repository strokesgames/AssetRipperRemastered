using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A structure that only the method can see that works on it through a managed pointer: the one that a constructor fills, or a local of
/// which the machine code has only the values.
/// </summary>
/// <remarks>
/// No other pointer leads to it. So a store is not an effect, and nothing else changes it.
/// </remarks>
internal sealed class StructurePlace
{
	private readonly TermFactory terms;
	private readonly ManagedType type;
	private readonly ImmutableArray<LayoutLeaf> leaves;
	private readonly Term[] values;
	private readonly Term[]? visible;
	private readonly int start;

	/// <summary>
	/// The structure as it is now.
	/// </summary>
	public Term Value => terms.Aggregate(type, [.. values.AsSpan(start, leaves.Length)]);

	/// <summary>
	/// Whether an exception would show that the local has other values now, wherever this structure is in it. Nobody ever sees a structure whose
	/// constructor throws.
	/// </summary>
	public bool IsVisiblyChanged => visible is not null && !values.SequenceEqual(visible);

	private StructurePlace(TermFactory terms, ManagedType type, ImmutableArray<LayoutLeaf> leaves, Term[] values, Term[]? visible, int start)
	{
		this.terms = terms;
		this.type = type;
		this.leaves = leaves;
		this.values = values;
		this.visible = visible;
		this.start = start;
	}

	/// <summary>
	/// Creates a place that holds a structure.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="layout">The parts of structures.</param>
	/// <param name="type">The type of the structure.</param>
	/// <param name="value">The structure in a local, or null for a new one, whose parts are all zero.</param>
	/// <exception cref="StubException">The parts of the type are not known.</exception>
	public static StructurePlace Create(TermFactory terms, ITypeLayout layout, ManagedType type, Term? value)
	{
		ImmutableArray<LayoutLeaf> leaves = layout.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
		Term[] values = [.. leaves.Select((l, i) => value is null ? terms.Constant(UInt128.Zero, l.Type.Width) : terms.Member(value, i, l.Type))];
		return new StructurePlace(terms, type, leaves, values, value is null ? null : [.. values], 0);
	}

	/// <summary>
	/// The value at the end of a path of fields.
	/// </summary>
	/// <returns>The value, or null if there is no single value.</returns>
	public Term? Load(ImmutableArray<ManagedField> path)
	{
		int index = FindLeaf(path);
		return index < 0 ? null : values[start + index];
	}

	/// <summary>
	/// Changes the value at the end of a path of fields.
	/// </summary>
	/// <returns>False if there is no single value.</returns>
	public bool TryStore(ImmutableArray<ManagedField> path, Term value)
	{
		int index = FindLeaf(path);
		if (index < 0 || value.Width != leaves[index].Type.Width)
		{
			return false;
		}
		values[start + index] = value;
		return true;
	}

	/// <summary>
	/// A structure inside of this one. Both share their values.
	/// </summary>
	/// <param name="path">The fields that lead to it, or an empty array for this structure.</param>
	/// <param name="layout">The parts of structures.</param>
	public bool TryGetPart(ImmutableArray<ManagedField> path, ITypeLayout layout, [NotNullWhen(true)] out StructurePlace? part)
	{
		part = null;
		if (path.IsEmpty)
		{
			part = this;
			return true;
		}
		int first = Enumerable.Range(0, leaves.Length).FirstOrDefault(i => leaves[i].Path.AsSpan().StartsWith(path.AsSpan()), -1);
		if (first < 0 || path[^1].Type.Kind is not ManagedTypeKind.Struct || layout.GetLeaves(path[^1].Type) is not { } inner)
		{
			return false;
		}
		for (int i = 0; i < inner.Length; i++)
		{
			if (first + i >= leaves.Length || !leaves[first + i].Path.SequenceEqual([.. path, .. inner[i].Path]))
			{
				return false;
			}
		}
		part = new StructurePlace(terms, path[^1].Type, inner, values, visible, start + first);
		return true;
	}

	/// <summary>
	/// The way from one term to a location inside the structure that it leads to, or null if the location is somewhere else.
	/// </summary>
	public static ImmutableArray<ManagedField>? FindPath(Term address, Term root)
	{
		Stack<ManagedField> path = new();
		while (address != root)
		{
			if (address is not { Kind: TermKind.FieldAddress, Tag: ManagedField field, Arguments: [Term container] })
			{
				return null;
			}
			path.Push(field);
			address = container;
		}
		return [.. path];
	}

	private int FindLeaf(ImmutableArray<ManagedField> path)
	{
		return Enumerable.Range(0, leaves.Length).FirstOrDefault(i => leaves[i].Path.SequenceEqual(path), -1);
	}
}
