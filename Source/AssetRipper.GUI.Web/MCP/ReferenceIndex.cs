using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Metadata;
using System.Diagnostics;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The incoming references of every asset: which assets point to it, and through which field.
/// </summary>
/// <remarks>
/// Built once per game from <see cref="IUnityObjectBase.FetchDependencies"/>, the same data the web interface's
/// Dependencies tab shows for outgoing references. Only references that resolve to a loaded asset are kept.
/// </remarks>
internal sealed class ReferenceIndex
{
	/// <summary>
	/// The most references read from one asset.
	/// </summary>
	/// <remarks>
	/// The dependency enumeration of some engine settings assets, such as NavMeshSettings and PhysicsManager, does not
	/// end, so every enumeration is capped.
	/// </remarks>
	public const int MaxReferencesPerAsset = 50_000;

	private readonly Dictionary<IUnityObjectBase, List<Edge>> incoming = new(ReferenceEqualityComparer.Instance);

	private ReferenceIndex()
	{
	}

	/// <summary>
	/// The number of resolved references in the game.
	/// </summary>
	public int EdgeCount { get; private set; }

	/// <summary>
	/// The number of assets whose dependencies could not be read.
	/// </summary>
	public int FailedAssets { get; private set; }

	/// <summary>
	/// How long building the index took.
	/// </summary>
	public long BuildMilliseconds { get; private set; }

	/// <summary>
	/// The references to <paramref name="target"/>, in load order.
	/// </summary>
	public IReadOnlyList<Edge> GetIncoming(IUnityObjectBase target)
	{
		return incoming.TryGetValue(target, out List<Edge>? edges) ? edges : [];
	}

	/// <summary>
	/// Builds the index of every asset in <paramref name="bundle"/>.
	/// </summary>
	public static ReferenceIndex Create(GameBundle bundle)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		ReferenceIndex index = new();
		foreach (IUnityObjectBase asset in bundle.FetchAssets())
		{
			try
			{
				foreach ((string field, PPtr pptr) in FetchDependencies(asset))
				{
					if (pptr.IsNull || asset.Collection.TryGetAsset(pptr) is not { } target)
					{
						continue;
					}
					if (!index.incoming.TryGetValue(target, out List<Edge>? edges))
					{
						edges = [];
						index.incoming.Add(target, edges);
					}
					edges.Add(new Edge(asset, field));
					index.EdgeCount++;
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				// One asset with unreadable references must not hide the references of all the others.
				index.FailedAssets++;
			}
		}
		index.BuildMilliseconds = stopwatch.ElapsedMilliseconds;
		return index;
	}

	/// <summary>
	/// The references of <paramref name="asset"/>, at most <see cref="MaxReferencesPerAsset"/>.
	/// </summary>
	public static IEnumerable<(string Field, PPtr Pointer)> FetchDependencies(IUnityObjectBase asset)
	{
		return asset.FetchDependencies().Take(MaxReferencesPerAsset);
	}

	/// <summary>
	/// A reference from <paramref name="Source"/> through <paramref name="Field"/>.
	/// </summary>
	internal readonly record struct Edge(IUnityObjectBase Source, string Field);
}
