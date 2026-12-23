using Cpp2IL.Core.Model.Contexts;
using LibCpp2IL.Metadata;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The metadata slots before metadata version 27, which the metadata lists in a table.
/// </summary>
/// <remarks>
/// Each method that uses slots has the number of a list. A list is a range of pairs, and a pair is the number of a slot and what
/// belongs there.
/// </remarks>
internal sealed class ListedMetadataUsages : IMetadataUsages
{
	private const int PairSize = 8;

	private readonly Dictionary<ulong, MetadataUsageReference> usages = [];
	private readonly ImmutableArray<(uint Start, uint Count)> lists = [];
	private readonly ImmutableArray<ulong> pairs = [];

	/// <inheritdoc/>
	public int? ListPosition { get; }

	public ListedMetadataUsages(ApplicationAnalysisContext context)
	{
		Dictionary<uint, ulong> slots = [];
		foreach ((uint kind, SortedDictionary<uint, uint> table) in context.Metadata.metadataUsageDic ?? [])
		{
			foreach ((uint position, uint index) in table)
			{
				ulong address = context.Binary.GetRawMetadataUsage(position);
				slots.TryAdd(position, address);
				usages.TryAdd(address, new MetadataUsageReference((MetadataUsageKind)kind, index));
			}
		}
		if (context.Metadata.metadataUsageLists is not { Length: > 0 } entries)
		{
			return;
		}
		lists = [.. entries.Select(e => (e.start, e.count))];
		Il2CppGlobalMetadataHeader header = context.Metadata.metadataHeader;
		byte[] bytes = context.Metadata.ReadByteArrayAtRawAddress(header.metadataUsagePairs.Offset, header.metadataUsagePairs.Size);
		pairs = [.. Enumerable.Range(0, bytes.Length / PairSize).Select(i => slots.GetValueOrDefault(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * PairSize))))];
		ListPosition = FindPosition(context.Metadata, header.metadataUsageLists);
	}

	/// <inheritdoc/>
	public MetadataUsageReference? Find(ulong address)
	{
		return usages.TryGetValue(address, out MetadataUsageReference usage) ? usage : null;
	}

	/// <inheritdoc/>
	public ImmutableArray<ulong>? FindList(uint number)
	{
		return number < lists.Length && lists[(int)number] is (uint start, uint count) && start <= pairs.Length && count <= pairs.Length - start
			? pairs.AsSpan((int)start, (int)count).ToImmutableArray()
			: null;
	}

	/// <summary>
	/// Where the header has the offset and the size of a table. The order of the tables depends on the version, and nothing else has both
	/// numbers.
	/// </summary>
	private static int? FindPosition(Il2CppMetadata metadata, Il2CppGlobalMetadataSectionHeader table)
	{
		// The first table comes right behind the header.
		byte[] header = metadata.ReadByteArrayAtRawAddress(0, metadata.metadataHeader.stringLiteral.Offset);
		for (int position = 0; position + PairSize <= header.Length; position += PairSize)
		{
			if (BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(position)) == table.Offset && BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(position + 4)) == table.Size)
			{
				return position;
			}
		}
		return null;
	}
}
