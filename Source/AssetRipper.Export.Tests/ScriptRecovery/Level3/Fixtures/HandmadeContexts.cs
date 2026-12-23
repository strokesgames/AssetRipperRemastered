using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// Runtime generic contexts whose entries a test writes down.
/// </summary>
internal sealed class HandmadeContexts : IGenericContexts
{
	private readonly Dictionary<(object Owner, int Index), MetadataSlot?> entries = [];

	/// <summary>
	/// Fills the context of an instance of a type or method. Null stands for the method of a constrained call.
	/// </summary>
	public void Set(object owner, params MetadataSlot?[] slots)
	{
		for (int i = 0; i < slots.Length; i++)
		{
			entries.Add((owner, i), slots[i]);
		}
	}

	public MetadataSlot? Find(ManagedType owner, int index)
	{
		return Find((object)owner, index);
	}

	public MetadataSlot? Find(ManagedMethod owner, int index)
	{
		return Find((object)owner, index);
	}

	private MetadataSlot? Find(object owner, int index)
	{
		return entries.TryGetValue((owner, index), out MetadataSlot? slot) ? slot : throw new StubException(StubReason.UnresolvedMetadata, $"entry {index} of {owner}");
	}
}
