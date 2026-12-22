using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Combines the offsets that the binary states with the types of the fields.
/// </summary>
/// <remarks>
/// A generic type has no offsets in the binary, so neither its own fields nor what its values contain is known. A class that is
/// derived from one still has known fields, but there may be others before them.
/// </remarks>
internal sealed class TypeLayout : ITypeLayout
{
	private const int HeaderSize = 16;

	private readonly ConcurrentDictionary<ManagedType, FieldMap?> structures = new();
	private readonly ConcurrentDictionary<ManagedType, FieldMap?> objects = new();
	private readonly ConcurrentDictionary<ManagedType, FieldMap?> statics = new();
	private readonly ManagedModel model;
	private readonly IFieldTables tables;

	public TypeLayout(ManagedModel model, IFieldTables tables)
	{
		this.model = model;
		this.tables = tables;
	}

	/// <inheritdoc/>
	public int? GetSize(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Void or ManagedTypeKind.GenericParameter => null,
			ManagedTypeKind.Struct => IsGeneric(type) ? null : tables.GetSize(type.Definition!),
			_ => type.Width / 8,
		};
	}

	/// <inheritdoc/>
	public ImmutableArray<LayoutLeaf>? GetLeaves(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Void or ManagedTypeKind.GenericParameter => null,
			ManagedTypeKind.Struct => structures.GetOrAdd(type, MapStructure)?.Leaves,
			_ => [new LayoutLeaf([], 0, type)],
		};
	}

	/// <inheritdoc/>
	public ImmutableArray<LayoutLeaf>? FindInstanceLeaves(ManagedType type, int offset, int size)
	{
		return type.Kind is ManagedTypeKind.Reference && type.Definition is { IsInterface: false }
			? objects.GetOrAdd(type, MapObject)?.Find(offset, size)
			: null;
	}

	/// <inheritdoc/>
	public ImmutableArray<LayoutLeaf>? FindStaticLeaves(ManagedType type, int offset, int size)
	{
		return type.Definition is not null && !IsGeneric(type)
			? statics.GetOrAdd(type, MapStatics)?.Find(offset, size)
			: null;
	}

	private FieldMap? MapStructure(ManagedType type)
	{
		if (IsGeneric(type) || type.HasExplicitLayout || tables.GetSize(type.Definition!) is not { } size)
		{
			return null;
		}
		List<LayoutLeaf> leaves = [];
		if (!AddLeaves(leaves, [], type, false, 0) || FieldMap.Create(leaves, true, (0, size)) is not { } map)
		{
			return null;
		}
		// If the size is not what the fields add up to, the structure holds more than they say, for example a buffer of fixed size.
		int end = map.Leaves.IsEmpty ? 1 : map.Leaves[^1].Offset + map.Leaves[^1].Size;
		int alignment = map.Leaves.IsEmpty ? 1 : map.Leaves.Max(l => l.Size);
		return (end + alignment - 1) / alignment * alignment == size ? map : null;
	}

	private FieldMap? MapObject(ManagedType type)
	{
		List<LayoutLeaf> leaves = [];
		List<(int, int)> structureFields = [];
		bool isComplete = true;
		for (ManagedType? current = type; current is not null; current = model.GetBaseType(current))
		{
			if (current.HasExplicitLayout)
			{
				return null;
			}
			isComplete &= !IsGeneric(current) && AddLeaves(leaves, structureFields, current, false, HeaderSize);
		}
		return FieldMap.Create(leaves, isComplete, [.. structureFields]);
	}

	private FieldMap? MapStatics(ManagedType type)
	{
		List<LayoutLeaf> leaves = [];
		List<(int, int)> structureFields = [];
		bool isComplete = AddLeaves(leaves, structureFields, type, true, 0);
		return FieldMap.Create(leaves, isComplete, [.. structureFields]);
	}

	/// <summary>
	/// Adds the leaves of the fields that a type declares.
	/// </summary>
	/// <param name="leaves">The list to add to.</param>
	/// <param name="structureFields">Gets the offsets and sizes of the fields that are structures.</param>
	/// <param name="type">The type.</param>
	/// <param name="isStatic">Whether the static fields are wanted, or those of an instance.</param>
	/// <param name="minimum">The smallest offset that a field can have.</param>
	/// <returns>Whether all fields are known. The others are left out.</returns>
	private bool AddLeaves(List<LayoutLeaf> leaves, List<(int Offset, int Size)> structureFields, ManagedType type, bool isStatic, int minimum)
	{
		bool isComplete = true;
		foreach (FieldDefinition definition in type.Definition!.Fields)
		{
			if (definition.IsStatic != isStatic || definition.IsLiteral)
			{
				continue;
			}
			if (tables.GetOffset(definition) is not { } offset || offset < minimum || FindField(type, definition) is not { } field || GetLeaves(field.Type) is not { } inner)
			{
				isComplete = false;
				continue;
			}
			leaves.AddRange(inner.Select(l => new LayoutLeaf([field, .. l.Path], offset + l.Offset, l.Type)));
			if (field.Type.Kind is ManagedTypeKind.Struct && GetSize(field.Type) is { } size)
			{
				structureFields.Add((offset, size));
			}
		}
		return isComplete;
	}

	private ManagedField? FindField(ManagedType type, FieldDefinition definition)
	{
		try
		{
			return model.GetManagedField(type, definition);
		}
		catch (StubException)
		{
			// A type that cannot be expressed takes away this field and not the whole class.
			return null;
		}
	}

	private static bool IsGeneric(ManagedType type)
	{
		return type.HasGenericParameters || !type.GenericArguments.IsEmpty;
	}
}
