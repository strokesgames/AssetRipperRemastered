using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Combines the offsets that the binary states with the types of the fields.
/// </summary>
/// <remarks>
/// The binary has no offsets for the instances of a generic type. <see cref="InstanceLayout"/> computes them.
/// </remarks>
internal sealed class TypeLayout : ITypeLayout
{
	private const int HeaderSize = 16;
	private const int HeaderAlignment = 8;

	private readonly ConcurrentDictionary<ManagedType, FieldMap?> structures = new();
	private readonly ConcurrentDictionary<ManagedType, ObjectFields> parts = new();
	private readonly ConcurrentDictionary<ManagedType, FieldMap?> objects = new();
	private readonly ConcurrentDictionary<ManagedType, FieldMap?> statics = new();
	private readonly ManagedModel model;
	private readonly IFieldTables tables;
	private readonly bool reusesPadding;

	/// <param name="model">The types.</param>
	/// <param name="tables">The offsets that the binary states.</param>
	/// <param name="reusesPadding">
	/// Whether the fields of a derived class can start in the padding at the end of its base class, as Clang lays them out. MSVC starts behind
	/// it.
	/// </param>
	public TypeLayout(ManagedModel model, IFieldTables tables, bool reusesPadding)
	{
		this.model = model;
		this.tables = tables;
		this.reusesPadding = reusesPadding;
	}

	/// <inheritdoc/>
	public int? GetSize(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Void or ManagedTypeKind.GenericParameter => null,
			ManagedTypeKind.Struct when type.Definition is null => null,
			ManagedTypeKind.Struct when IsGeneric(type) => structures.GetOrAdd(type, MapStructure) is { } map ? InstanceLayout.GetSize(map.Leaves) : null,
			ManagedTypeKind.Struct => tables.GetSize(type.Definition!),
			_ => type.Width / 8,
		};
	}

	/// <inheritdoc/>
	public ImmutableArray<LayoutLeaf>? GetLeaves(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Void or ManagedTypeKind.GenericParameter => null,
			ManagedTypeKind.Struct when type.Definition is null => null,
			ManagedTypeKind.Struct => structures.GetOrAdd(type, MapStructure)?.Leaves,
			_ => [new LayoutLeaf([], 0, type)],
		};
	}

	/// <inheritdoc/>
	public ImmutableArray<LayoutLeaf>? FindInstanceLeaves(ManagedType type, int offset, int size)
	{
		return type.Kind is ManagedTypeKind.Reference && type.ElementType is null && type.Definition is not { IsInterface: true }
			? objects.GetOrAdd(type, MapObject)?.Find(offset, size)
			: null;
	}

	/// <inheritdoc/>
	public ImmutableArray<LayoutLeaf>? FindStaticLeaves(ManagedType type, int offset, int size)
	{
		return type.Definition is not null
			? statics.GetOrAdd(type, MapStatics)?.Find(offset, size)
			: null;
	}

	private FieldMap? MapStructure(ManagedType type)
	{
		if (IsGeneric(type))
		{
			List<LayoutLeaf> computed = [];
			return !type.HasGenericParameters && InstanceLayout.Place(this, computed, [], GetInstanceFields(type), 0) is not null ? FieldMap.Create(computed, true, (0, InstanceLayout.GetSize([.. computed]))) : null;
		}
		if (type.HasExplicitLayout || tables.GetSize(type.Definition!) is not { } size)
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
		ObjectFields fields = GetObjectFields(type);
		return fields.HasOverlaps ? null : FieldMap.Create(fields.Leaves, fields.End is not null, fields.Structures);
	}

	private FieldMap? MapStatics(ManagedType type)
	{
		List<LayoutLeaf> leaves = [];
		List<(int, int)> structureFields = [];
		bool isComplete = IsGeneric(type)
			? !type.HasGenericParameters && InstanceLayout.Place(this, leaves, structureFields, GetStaticFields(type), 0) is not null
			: AddLeaves(leaves, structureFields, type, true, 0);
		return FieldMap.Create(leaves, isComplete, [.. structureFields]);
	}

	/// <summary>
	/// The fields of a class and all classes that it is derived from.
	/// </summary>
	private ObjectFields GetObjectFields(ManagedType type)
	{
		return parts.TryGetValue(type, out ObjectFields? known) ? known : parts.GetOrAdd(type, FindObjectFields(type));
	}

	private ObjectFields FindObjectFields(ManagedType type)
	{
		ManagedType? baseType = model.GetBaseType(type);
		ObjectFields inherited = baseType is null ? new ObjectFields([], [], HeaderSize, false) : GetObjectFields(baseType);
		// A generic parameter has nothing but what its constraints say. There can be more behind that.
		if (type.Definition is null)
		{
			return inherited with { End = null };
		}
		List<LayoutLeaf> leaves = [.. inherited.Leaves];
		List<(int, int)> structures = [.. inherited.Structures];
		int? end;
		if (IsGeneric(type))
		{
			end = inherited.End is { } start && !type.HasGenericParameters ? InstanceLayout.Place(this, leaves, structures, GetInstanceFields(type), start) : null;
		}
		else
		{
			bool isComplete = AddLeaves(leaves, structures, type, false, HeaderSize) && type.Definition.ClassLayout is null;
			end = isComplete && inherited.End is { } start ? int.Max(start, GetEndOfFields(type)) : null;
		}
		return new ObjectFields([.. leaves], [.. structures], reusesPadding ? end : InstanceLayout.Align(end, HeaderAlignment), inherited.HasOverlaps || type.HasExplicitLayout);
	}

	/// <summary>
	/// The offset behind the last field that an ordinary class declares, padding inside of the field included.
	/// </summary>
	private int GetEndOfFields(ManagedType type)
	{
		return type.Definition!.Fields.Where(f => !f.IsStatic).Select(f => tables.GetOffset(f)!.Value + GetSize(model.GetManagedField(type, f).Type)!.Value).DefaultIfEmpty(0).Max();
	}

	/// <summary>
	/// The fields that every object of an instance of a generic type has, in the order of their declaration.
	/// </summary>
	private IEnumerable<ManagedField?> GetInstanceFields(ManagedType type)
	{
		return type.Definition is { ClassLayout: null, IsExplicitLayout: false } definition
			? definition.Fields.Where(f => !f.IsStatic).Select(f => FindField(type, f))
			: [null];
	}

	/// <summary>
	/// The fields in the static storage of an instance of a generic type, in the order of their declaration.
	/// </summary>
	private IEnumerable<ManagedField?> GetStaticFields(ManagedType type)
	{
		return type.Definition!.Fields
			.Where(f => f.IsStatic && !f.IsLiteral && tables.IsThreadLocal(f) is not true)
			.Select(f => tables.IsThreadLocal(f) is null ? null : FindField(type, f));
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

	/// <summary>
	/// The fields of an object.
	/// </summary>
	/// <param name="Leaves">The known leaves.</param>
	/// <param name="Structures">The extents of the fields that are structures.</param>
	/// <param name="End">The offset at which the fields of a derived class can start, or null if not all fields are known.</param>
	/// <param name="HasOverlaps">Whether a class says itself where its fields are, so that they can share memory.</param>
	private sealed record ObjectFields(ImmutableArray<LayoutLeaf> Leaves, ImmutableArray<(int Offset, int Size)> Structures, int? End, bool HasOverlaps);
}
