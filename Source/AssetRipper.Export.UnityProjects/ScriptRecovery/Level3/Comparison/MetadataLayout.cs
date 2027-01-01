using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The leaves of structures in the order of their fields, without real offsets.
/// </summary>
/// <remarks>
/// That is enough where IL is compared with IL, because both sides then number the leaves in the same way.
/// </remarks>
internal sealed class MetadataLayout : ITypeLayout
{
	private readonly ManagedModel model;

	public MetadataLayout(ManagedModel model)
	{
		this.model = model;
	}

	public int? GetSize(ManagedType type)
	{
		return null;
	}

	public ImmutableArray<LayoutLeaf>? GetLeaves(ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return type.Width == 0 ? null : [new LayoutLeaf([], 0, type)];
		}
		if (type.Definition is null || type.HasExplicitLayout)
		{
			return null;
		}
		ImmutableArray<LayoutLeaf>.Builder result = ImmutableArray.CreateBuilder<LayoutLeaf>();
		foreach (FieldDefinition definition in type.Definition!.Fields.Where(f => !f.IsStatic))
		{
			ManagedField field = model.GetManagedField(type, definition);
			if (GetLeaves(field.Type) is not { } inner)
			{
				return null;
			}
			result.AddRange(inner.Select(l => new LayoutLeaf([field, .. l.Path], result.Count, l.Type)));
		}
		return result.ToImmutable();
	}

	public ImmutableArray<LayoutLeaf>? FindInstanceLeaves(ManagedType type, int offset, int size)
	{
		return null;
	}

	public ImmutableArray<LayoutLeaf>? FindStaticLeaves(ManagedType type, int offset, int size)
	{
		return null;
	}
}
