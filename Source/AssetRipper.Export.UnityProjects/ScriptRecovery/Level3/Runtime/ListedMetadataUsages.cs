using Cpp2IL.Core.Model.Contexts;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The metadata slots before metadata version 27, which the metadata lists in a table.
/// </summary>
internal sealed class ListedMetadataUsages : IMetadataUsages
{
	private readonly Dictionary<ulong, MetadataUsageReference> usages = [];

	public ListedMetadataUsages(ApplicationAnalysisContext context)
	{
		foreach ((uint kind, SortedDictionary<uint, uint> table) in context.Metadata.metadataUsageDic ?? [])
		{
			foreach ((uint position, uint index) in table)
			{
				usages.TryAdd(context.Binary.GetRawMetadataUsage(position), new MetadataUsageReference((MetadataUsageKind)kind, index));
			}
		}
	}

	/// <inheritdoc/>
	public MetadataUsageReference? Find(ulong address)
	{
		return usages.TryGetValue(address, out MetadataUsageReference usage) ? usage : null;
	}
}
