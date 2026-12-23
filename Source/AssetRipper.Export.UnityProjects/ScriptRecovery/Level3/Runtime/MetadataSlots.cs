using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using LibCpp2IL;
using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Resolves the metadata slots of a game.
/// </summary>
internal sealed class MetadataSlots : IMetadataSlots
{
	private readonly ConcurrentDictionary<ulong, Entry> entries = new();
	private readonly Lock resolution = new();
	private readonly GameMetadata metadata;
	private readonly IMetadataUsages usages;

	public MetadataSlots(GameMetadata metadata, IMetadataUsages usages)
	{
		this.metadata = metadata;
		this.usages = usages;
	}

	/// <inheritdoc/>
	public MetadataSlot? Find(ulong address)
	{
		if (!entries.TryGetValue(address, out Entry entry))
		{
			if (usages.Find(address) is not { } usage)
			{
				return null;
			}
			entry = entries.GetOrAdd(address, Resolve(usage));
		}
		return entry.Slot ?? throw new StubException(entry.Reason, entry.Detail);
	}

	/// <summary>
	/// The class in the slot at an address, or null if there is anything else or it does not resolve.
	/// </summary>
	public ManagedType? FindClass(ulong address)
	{
		if (usages.Find(address) is not { Kind: MetadataUsageKind.Class } usage || usage.Index >= metadata.Context.Binary.NumTypes)
		{
			return null;
		}
		try
		{
			lock (resolution)
			{
				return metadata.GetManagedType(metadata.Context.Binary.AllTypes[usage.Index]);
			}
		}
		catch (StubException)
		{
			return null;
		}
	}

	/// <inheritdoc/>
	public ImmutableArray<ulong>? FindList(uint number)
	{
		return usages.FindList(number);
	}

	/// <summary>
	/// Whether a text of the metadata is certainly the one that the code was written with.
	/// </summary>
	/// <remarks>
	/// The metadata has all texts in UTF-8, which has no form for half of a surrogate pair. Each half became U+FFFD when the game was built,
	/// and so a text with this character can be the original or not.
	/// </remarks>
	public static bool IsCertain(string text)
	{
		return !text.Contains('\uFFFD');
	}

	private Entry Resolve(MetadataUsageReference usage)
	{
		try
		{
			// Cpp2IL fills caches while it resolves, and nothing says that several threads may do so.
			lock (resolution)
			{
				return Check(Read(usage));
			}
		}
		catch (StubException exception)
		{
			return new Entry(null, exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			// An index that is out of range is a wrong guess about the slot or damaged metadata.
			return new Entry(null, StubReason.UnresolvedMetadata, usage.Kind.ToString());
		}
	}

	private object Read(MetadataUsageReference usage)
	{
		Il2CppMetadata tables = metadata.Context.Metadata;
		Il2CppBinary binary = metadata.Context.Binary;
		int index = (int)usage.Index;
		switch (usage.Kind)
		{
			case MetadataUsageKind.Class or MetadataUsageKind.Type:
				ManagedType type = metadata.GetManagedType(binary.AllTypes[index]);
				return usage.Kind is MetadataUsageKind.Class ? new ClassReference(type) : type;
			case MetadataUsageKind.Method:
				Il2CppMethodDefinition method = tables.GetMethodDefinitionFromIndex(Il2CppVariableWidthIndex<Il2CppMethodDefinition>.MakeTemporaryForFixedWidthUsage(index));
				return metadata.GetManagedMethod(metadata.Context.ResolveContextForMethod(method) ?? throw new StubException(StubReason.UnresolvedMetadata));
			case MetadataUsageKind.GenericMethod:
				return metadata.GetManagedMethod(tables.AllGenericMethodSpecs[index]);
			case MetadataUsageKind.Field:
				Il2CppFieldRef field = tables.fieldRefs[index];
				return metadata.GetManagedField(binary.GetType(field.typeIndex), field.fieldIndex.Value);
			case MetadataUsageKind.String:
				string text = tables.GetStringLiteralFromIndex(usage.Index);
				return IsCertain(text) ? text : throw new StubException(StubReason.UnresolvedMetadata, "A text has a character that stands for one that could not be stored.");
			default:
				throw new StubException(StubReason.UnresolvedMetadata, usage.Kind.ToString());
		}
	}

	/// <summary>
	/// Refuses everything that still has generic parameters, because the machine code of an ordinary method never uses it.
	/// </summary>
	private static Entry Check(object target)
	{
		(MetadataSlot slot, bool isOpen) = target switch
		{
			ClassReference { Type: { } type } => (MetadataSlot.ForClass(type), type.HasGenericParameters),
			ManagedType type => (MetadataSlot.ForType(type), type.HasGenericParameters),
			ManagedMethod method => (MetadataSlot.ForMethod(method), method.Owner.HasGenericParameters || method.GenericArguments.Any(a => a.HasGenericParameters)),
			ManagedField field => (MetadataSlot.ForField(field), field.Owner.HasGenericParameters),
			_ => (MetadataSlot.ForString((string)target), false),
		};
		return isOpen ? new Entry(null, StubReason.GenericCode, target.ToString()) : new Entry(slot, default, null);
	}

	/// <summary>
	/// A class, in contrast to the type object of the same type.
	/// </summary>
	private sealed record ClassReference(ManagedType Type);

	/// <summary>
	/// A slot, or the reason why it does not resolve.
	/// </summary>
	private readonly record struct Entry(MetadataSlot? Slot, StubReason Reason, string? Detail);
}
