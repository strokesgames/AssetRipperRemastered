using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// The memory layout of the <see cref="SampleGame"/>: fields in order, each aligned to its size, after an object header of 16 bytes.
/// </summary>
internal sealed class SampleTypeLayout : ITypeLayout
{
	private const int HeaderSize = 16;
	private readonly ManagedModel model;

	public SampleTypeLayout(ManagedModel model)
	{
		this.model = model;
	}

	public int? GetSize(ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return type.Width == 0 ? null : type.Width / 8;
		}
		if (GetLeaves(type) is not { IsEmpty: false } leaves)
		{
			return null;
		}
		return Align(leaves[^1].Offset + leaves[^1].Size, leaves.Max(l => l.Size));
	}

	public ImmutableArray<LayoutLeaf>? GetLeaves(ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return type.Width == 0 ? null : [new LayoutLeaf([], 0, type)];
		}
		return type.HasExplicitLayout ? null : Place(type, false, 0, out _);
	}

	public ImmutableArray<LayoutLeaf>? FindInstanceLeaves(ManagedType type, int offset, int size)
	{
		return Find(PlaceObject(type, out _), offset, size);
	}

	public ImmutableArray<LayoutLeaf>? FindStaticLeaves(ManagedType type, int offset, int size)
	{
		return Find(Place(type, true, 0, out _), offset, size);
	}

	private static ImmutableArray<LayoutLeaf>? Find(ImmutableArray<LayoutLeaf> leaves, int offset, int size)
	{
		ImmutableArray<LayoutLeaf> found = [.. leaves.Where(l => l.Offset < offset + size && offset < l.Offset + l.Size)];
		return found.IsEmpty || offset + size > leaves[^1].Offset + leaves[^1].Size ? null : found;
	}

	private ImmutableArray<LayoutLeaf> PlaceObject(ManagedType type, out int end)
	{
		if (model.GetBaseType(type) is not { } baseType)
		{
			end = HeaderSize;
			return [];
		}
		ImmutableArray<LayoutLeaf> inherited = PlaceObject(baseType, out int start);
		return [.. inherited, .. Place(type, false, start, out end)];
	}

	private ImmutableArray<LayoutLeaf> Place(ManagedType type, bool isStatic, int start, out int end)
	{
		ImmutableArray<LayoutLeaf>.Builder result = ImmutableArray.CreateBuilder<LayoutLeaf>();
		end = start;
		foreach (FieldDefinition definition in type.Definition!.Fields.Where(f => f.IsStatic == isStatic))
		{
			ManagedField field = model.GetManagedField(type, definition);
			ImmutableArray<LayoutLeaf> inner = GetLeaves(field.Type)!.Value;
			end = Align(end, inner.Max(l => l.Size));
			foreach (LayoutLeaf leaf in inner)
			{
				result.Add(new LayoutLeaf([field, .. leaf.Path], end + leaf.Offset, leaf.Type));
			}
			end += GetSize(field.Type)!.Value;
		}
		return result.ToImmutable();
	}

	private static int Align(int offset, int alignment)
	{
		return (offset + alignment - 1) / alignment * alignment;
	}
}
