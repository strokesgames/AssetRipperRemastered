using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export.UnityProjects;

/// <summary>
/// Assigns every asset to one export collection, also when several collections contain it.
/// </summary>
/// <remarks>
/// References to an asset can lead to only one exported file. Which one that is depends only on the assets in the collections,
/// and not on the order in which the files of the game were loaded, so it is the same in every export.
/// </remarks>
/// <param name="owners">Receives the collection of every asset.</param>
internal sealed class AssetClaims(Dictionary<IUnityObjectBase, IExportCollection> owners)
{
	/// <summary>
	/// The owners of what two collections have in common. Every pair is reported once.
	/// </summary>
	private readonly Dictionary<(IExportCollection, IExportCollection), IExportCollection> decisions = new();

	/// <summary>
	/// Assigns an asset to a collection that contains it.
	/// </summary>
	public void Add(IUnityObjectBase asset, IExportCollection collection)
	{
		if (owners.TryAdd(asset, collection))
		{
			return;
		}
		IExportCollection other = owners[asset];
		if (!ReferenceEquals(other, collection))
		{
			owners[asset] = Decide(asset, other, collection);
		}
	}

	private IExportCollection Decide(IUnityObjectBase asset, IExportCollection first, IExportCollection second)
	{
		if (!decisions.TryGetValue((first, second), out IExportCollection? owner))
		{
			owner = Compare(first, second) <= 0 ? first : second;
			decisions.Add((first, second), owner);
			SkipStep step = new("is part of two exported files", $"References to it lead to '{owner.Name}'.");
			SkipReport.ForExport(asset).Add(new SkippedItem(SkippedName.Of(asset), SkippedName.OfFile(asset), step, $"'{first.Name}' and '{second.Name}'"));
		}
		return owner;
	}

	private static int Compare(IExportCollection first, IExportCollection second)
	{
		HashSet<IUnityObjectBase> shared = first.Assets.ToHashSet();
		shared.IntersectWith(second.Assets);
		(string firstFile, long firstPathID) = GetPosition(first, shared);
		(string secondFile, long secondPathID) = GetPosition(second, shared);
		int order = string.CompareOrdinal(firstFile, secondFile);
		if (order == 0)
		{
			order = firstPathID.CompareTo(secondPathID);
		}
		return order != 0 ? order : string.CompareOrdinal(first.GetType().Name, second.GetType().Name);
	}

	/// <summary>
	/// The position of the collection in the game's files, which is that of the first asset that only this collection contains. Assets that
	/// were created while the game was processed are numbered in the order in which the files were loaded, so they do not count.
	/// </summary>
	private static (string File, long PathID) GetPosition(IExportCollection collection, HashSet<IUnityObjectBase> shared)
	{
		return collection.Assets
			.Where(asset => !shared.Contains(asset) && asset.Collection is SerializedAssetCollection)
			.Select(asset => (asset.Collection.Name, asset.PathID))
			.Order(PositionComparer.Instance)
			.FirstOrDefault(("", 0));
	}

	private sealed class PositionComparer : IComparer<(string File, long PathID)>
	{
		public static PositionComparer Instance { get; } = new();

		public int Compare((string File, long PathID) x, (string File, long PathID) y)
		{
			int order = string.CompareOrdinal(x.File, y.File);
			return order != 0 ? order : x.PathID.CompareTo(y.PathID);
		}
	}
}
