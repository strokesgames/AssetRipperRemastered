using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Layout;

/// <summary>
/// The offsets and sizes that a test gives to fields and structures.
/// </summary>
internal sealed class HandmadeFieldTables : IFieldTables
{
	private readonly Dictionary<FieldDefinition, int> offsets = [];
	private readonly Dictionary<TypeDefinition, int> sizes = [];
	private readonly HashSet<FieldDefinition> threadLocal = [];

	/// <summary>
	/// Gives the fields of a type their offsets, in the order of the fields. A negative number stands for none.
	/// </summary>
	public HandmadeFieldTables Set(TypeDefinition type, params int[] fieldOffsets)
	{
		for (int i = 0; i < fieldOffsets.Length; i++)
		{
			if (fieldOffsets[i] >= 0)
			{
				offsets.Add(type.Fields[i], fieldOffsets[i]);
			}
		}
		return this;
	}

	/// <summary>
	/// Gives a structure its size.
	/// </summary>
	public HandmadeFieldTables SetSize(TypeDefinition type, int size)
	{
		sizes.Add(type, size);
		return this;
	}

	/// <summary>
	/// Puts a static field into thread-local storage.
	/// </summary>
	public void SetThreadLocal(FieldDefinition field)
	{
		threadLocal.Add(field);
	}

	public int? GetOffset(FieldDefinition field)
	{
		return offsets.TryGetValue(field, out int offset) ? offset : null;
	}

	public bool? IsThreadLocal(FieldDefinition field)
	{
		return threadLocal.Contains(field);
	}

	public int? GetSize(TypeDefinition structure)
	{
		return sizes.TryGetValue(structure, out int size) ? size : null;
	}
}
