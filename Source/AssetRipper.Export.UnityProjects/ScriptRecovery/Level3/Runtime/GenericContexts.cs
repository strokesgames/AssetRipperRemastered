using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using LibCpp2IL.BinaryStructures;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Resolves the entries of the runtime generic contexts of a game.
/// </summary>
internal sealed class GenericContexts : IGenericContexts
{
	private readonly ConcurrentDictionary<(object Owner, int Index), Entry> entries = new();
	private readonly GameMetadata metadata;

	public GenericContexts(GameMetadata metadata)
	{
		this.metadata = metadata;
	}

	/// <inheritdoc/>
	public MetadataSlot? Find(ManagedType owner, int index)
	{
		return Find(owner, owner, [], index, () => owner.Definition is { } type ? metadata.Find(type)?.Definition?.RgctXs : null);
	}

	/// <inheritdoc/>
	public MetadataSlot? Find(ManagedMethod owner, int index)
	{
		return Find(owner, owner.Owner, owner.GenericArguments, index, () => metadata.Find(owner.Definition)?.Definition?.RgctXs);
	}

	private MetadataSlot? Find(object key, ManagedType type, ImmutableArray<ManagedType> methodArguments, int index, Func<Il2CppRGCTXDefinition[]?> getTable)
	{
		if (!entries.TryGetValue((key, index), out Entry entry))
		{
			entry = entries.GetOrAdd((key, index), Resolve(type, methodArguments, index, getTable));
		}
		return entry.IsConstrained ? null : entry.Slot ?? throw new StubException(entry.Reason, entry.Detail);
	}

	private Entry Resolve(ManagedType type, ImmutableArray<ManagedType> methodArguments, int index, Func<Il2CppRGCTXDefinition[]?> getTable)
	{
		try
		{
			// Cpp2IL fills caches while it resolves, and nothing says that several threads may do so.
			lock (metadata.Resolution)
			{
				Il2CppRGCTXDefinition[] table = getTable() ?? [];
				if (index >= 0 && index < table.Length && table[index].type is Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_CONSTRAINED)
				{
					return new Entry(null, default, null, true);
				}
				return index >= 0 && index < table.Length
					? new Entry(Read(table[index], type, methodArguments), default, null)
					: new Entry(null, StubReason.UnresolvedMetadata, "entry behind the end of a generic context");
			}
		}
		catch (StubException exception)
		{
			return new Entry(null, exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			// An index that is out of range is damaged metadata.
			return new Entry(null, StubReason.UnresolvedMetadata, "generic context");
		}
	}

	private MetadataSlot Read(Il2CppRGCTXDefinition entry, ManagedType type, ImmutableArray<ManagedType> methodArguments)
	{
		return entry.type switch
		{
			Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_TYPE => MetadataSlot.ForType(metadata.GetManagedType(entry.Type, type, methodArguments)),
			Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_CLASS => MetadataSlot.ForClass(metadata.GetManagedType(entry.Type, type, methodArguments)),
			Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_METHOD => MetadataSlot.ForMethod(metadata.GetManagedMethod(entry.MethodSpec, type, methodArguments)),
			_ => throw new StubException(StubReason.UnresolvedMetadata, "unknown entry of a generic context"),
		};
	}

	/// <summary>
	/// An entry, or the reason why it does not resolve.
	/// </summary>
	private readonly record struct Entry(MetadataSlot? Slot, StubReason Reason, string? Detail, bool IsConstrained = false);
}
