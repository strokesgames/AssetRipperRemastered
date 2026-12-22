using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Loads, stores and takes apart values of any type, structures leaf by leaf.
/// </summary>
internal sealed class IlMemory
{
	private readonly TermFactory terms;
	private readonly ITypeLayout layout;
	private readonly EffectRecorder recorder;

	public IlMemory(TermFactory terms, ITypeLayout layout, EffectRecorder recorder)
	{
		this.terms = terms;
		this.layout = layout;
		this.recorder = recorder;
	}

	/// <summary>
	/// The value at an address.
	/// </summary>
	public Term Load(Term address, ManagedType type)
	{
		return type.Kind is ManagedTypeKind.Struct
			? terms.Aggregate(type, [.. GetLeaves(type).Select(l => recorder.Load(GetAddress(address, l), l.Type))])
			: recorder.Load(address, type);
	}

	/// <summary>
	/// Stores a value at an address.
	/// </summary>
	public void Store(long origin, Term address, ManagedType type, Term value)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			recorder.Store(origin, address, type, value);
			return;
		}
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		for (int i = 0; i < leaves.Length; i++)
		{
			recorder.Store(origin, GetAddress(address, leaves[i]), leaves[i].Type, terms.Member(value, i, leaves[i].Type));
		}
	}

	/// <summary>
	/// The value whose bits are all zero, which is what a location of a type holds before anything is stored there.
	/// </summary>
	public Term GetZero(ManagedType type)
	{
		return Create(type, width => terms.Constant(UInt128.Zero, width));
	}

	/// <summary>
	/// A value that nothing may depend on.
	/// </summary>
	public Term GetUndefined(ManagedType type)
	{
		return Create(type, terms.Undefined);
	}

	/// <summary>
	/// A field of a structure that is not in memory.
	/// </summary>
	public Term GetField(Term structure, ManagedField field)
	{
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(field.Owner);
		ImmutableArray<Term> parts = [.. Enumerable.Range(0, leaves.Length)
			.Where(i => leaves[i].Path[0] == field)
			.Select(i => terms.Member(structure, i, leaves[i].Type))];
		if (field.Type.Kind is ManagedTypeKind.Struct)
		{
			return terms.Aggregate(field.Type, parts);
		}
		return parts.Length == 1 ? parts[0] : throw new StubException(StubReason.UnknownTypeLayout, field.Owner.ToString());
	}

	/// <summary>
	/// A structure with another value in one of its fields, or in a field of a structure in it.
	/// </summary>
	/// <param name="structure">The structure.</param>
	/// <param name="path">The fields on the way, at least one.</param>
	/// <param name="value">The value.</param>
	public Term SetField(Term structure, ImmutableArray<ManagedField> path, Term value)
	{
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(path[0].Owner);
		ManagedType type = path[^1].Type;
		int count = 0;
		ImmutableArray<Term>.Builder parts = ImmutableArray.CreateBuilder<Term>(leaves.Length);
		for (int i = 0; i < leaves.Length; i++)
		{
			bool isInField = leaves[i].Path.AsSpan().StartsWith(path.AsSpan());
			parts.Add(!isInField ? terms.Member(structure, i, leaves[i].Type) : type.Kind is ManagedTypeKind.Struct ? terms.Member(value, count, leaves[i].Type) : value);
			count += isInField ? 1 : 0;
		}
		return count > 0 ? terms.Aggregate(path[0].Owner, parts.MoveToImmutable()) : throw new StubException(StubReason.UnknownTypeLayout, path[0].Owner.ToString());
	}

	private Term Create(ManagedType type, Func<int, Term> createLeaf)
	{
		return type.Kind is ManagedTypeKind.Struct
			? terms.Aggregate(type, [.. GetLeaves(type).Select(l => createLeaf(l.Type.Width))])
			: createLeaf(type.Width);
	}

	private Term GetAddress(Term address, LayoutLeaf leaf)
	{
		return leaf.Path.Aggregate(address, (container, field) => terms.FieldAddress(container, field));
	}

	private ImmutableArray<LayoutLeaf> GetLeaves(ManagedType type)
	{
		return layout.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}
}
