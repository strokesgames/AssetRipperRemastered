using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_64;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// Reverses Unity's static batching.
/// </summary>
/// <remarks>
/// When a game is built, Unity merges the meshes of static GameObjects into combined meshes in world space.
/// Each renderer then references a range of the combined mesh's submeshes.
/// This processor recovers a local space mesh for each of those renderers and points the renderer back at it.
/// <list type="bullet">
/// <item>Renderers are grouped by their cleaned GameObject name, because mesh names are lost during batching.</item>
/// <item>Instances within a group that have the same geometry share one mesh, even across scenes.</item>
/// <item>If the original mesh still exists in the game files, it is used instead of creating a new mesh.</item>
/// <item>Combined meshes that are no longer referenced are removed from the export.</item>
/// </list>
/// </remarks>
public sealed class StaticMeshSeparationProcessor : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		Logger.Info(LogCategory.Processing, "Separate Static Meshes");
		try
		{
			SeparateStaticMeshes(gameData);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			// Separation only improves the export, so a failure must not prevent it.
			gameData.GetSkipReport().Add(new SkippedItem("Static mesh separation", null, SkipSteps.StaticMeshes, ex.Message), ex);
		}
	}

	private static void SeparateStaticMeshes(GameData gameData)
	{
		// Everything is gathered before any change, because the bundle cannot be enumerated while a collection is added to it.
		List<StaticBatchedRenderer> renderers = [];
		List<IMesh> meshes = [];
		Dictionary<IMesh, int> meshReferenceCounts = new(ReferenceEqualityComparer.Instance);
		foreach (IUnityObjectBase asset in gameData.GameBundle.FetchAssets())
		{
			switch (asset)
			{
				case IMesh mesh:
					meshes.Add(mesh);
					break;
				case IMeshFilter meshFilter:
					AddReference(meshReferenceCounts, meshFilter.MeshP);
					break;
				case IMeshCollider meshCollider:
					AddReference(meshReferenceCounts, meshCollider.MeshP);
					break;
				case IRenderer renderer:
					if (TryCreateStaticBatchedRenderer(renderer, out StaticBatchedRenderer? staticBatchedRenderer))
					{
						renderers.Add(staticBatchedRenderer);
					}
					break;
			}
		}

		List<Group> groups = GroupByName(renderers);
		Logger.Info(LogCategory.Processing, $"Found {groups.Count} meshes combined into static batches");
		if (groups.Count == 0)
		{
			return;
		}

		// Each combined mesh is decoded once, and only while its renderers are reconstructed.
		// Afterwards, only one reconstruction per distinct geometry is kept.
		List<(IMesh CombinedMesh, List<GroupMember> Members)> batches = GroupByCombinedMesh(groups);
		int failedCount = 0;
		foreach ((IMesh combinedMesh, List<GroupMember> members) in batches)
		{
			MeshData? combinedData = TryReadMeshData(combinedMesh);
			if (combinedData is null)
			{
				Logger.Warning(LogCategory.Processing, $"The combined mesh '{combinedMesh.Name}' could not be read, so the renderers referencing it cannot be separated.");
				failedCount += members.Count;
				continue;
			}

			foreach (GroupMember member in members)
			{
				if (TryReconstruct(member.Group.Instances[member.Index], combinedData.Value, out ReconstructedMesh? reconstructed))
				{
					member.Group.Add(member.Index, reconstructed);
				}
				else
				{
					failedCount++;
				}
			}
		}

		HashSet<IMesh> combinedMeshes = new(batches.Select(batch => batch.CombinedMesh), ReferenceEqualityComparer.Instance);
		ExistingMeshIndex existingMeshes = new(meshes, combinedMeshes);
		ProcessedAssetCollection processedCollection = gameData.AddNewProcessedCollection("Separated Static Meshes");
		Dictionary<IMesh, int> separatedReferenceCounts = new(ReferenceEqualityComparer.Instance);
		List<IMesh> discardedMeshes = [];
		int separatedCount = 0;
		int createdMeshCount = 0;
		int reusedMeshCount = 0;

		foreach (Group group in groups)
		{
			Logger.Info(LogCategory.Processing, $"Attempting to recreate {group.Name} from {group.Instances.Count} instances");
			group.SortBoxes();
			Logger.Info(LogCategory.Processing, $"Separated instances of {group.Name} into {group.Boxes.Count} boxes");

			foreach (Box box in group.Boxes)
			{
				IMesh? mesh;
				try
				{
					mesh = existingMeshes.FindMatch(group.Name, box.GetMatchingCriteria());
					if (mesh is not null)
					{
						reusedMeshCount++;
					}
					else
					{
						mesh = CreateMesh(processedCollection, group.Name, box.Best.Data, discardedMeshes);
						if (mesh is not null)
						{
							createdMeshCount++;
						}
					}
				}
				catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
				{
					gameData.GetSkipReport().Add(new SkippedItem($"Mesh '{group.Name}'", null, SkipSteps.SeparatedMesh, ex.Message), ex);
					mesh = null;
				}

				if (mesh is null)
				{
					failedCount += box.Members.Count;
					continue;
				}

				box.Members.Sort();
				foreach (int index in box.Members)
				{
					StaticBatchedRenderer instance = group.Instances[index];
					try
					{
						Apply(instance, mesh);
					}
					catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
					{
						gameData.GetSkipReport().Add(instance.Renderer, SkipSteps.SeparatedMesh, ex);
						failedCount++;
						continue;
					}
					separatedReferenceCounts[instance.CombinedMesh] = separatedReferenceCounts.GetValueOrDefault(instance.CombinedMesh) + 1;
					separatedCount++;
				}
			}

			// The recovered geometry is not needed anymore once the group's meshes exist.
			group.ReleaseBoxes();
			existingMeshes.ClearCache();
		}

		int deletedCount = DeleteUnusedMeshes(processedCollection, batches, meshReferenceCounts, separatedReferenceCounts, discardedMeshes);

		Logger.Info(LogCategory.Processing, $"Separated {separatedCount} static batched renderers, using {createdMeshCount} new meshes and {reusedMeshCount} existing meshes. {deletedCount} unused combined meshes were removed.");
		if (failedCount > 0)
		{
			Logger.Warning(LogCategory.Processing, $"{failedCount} static batched renderers could not be separated and still reference their combined mesh.");
		}
	}

	private static void AddReference(Dictionary<IMesh, int> counts, IMesh? mesh)
	{
		if (mesh is not null)
		{
			counts[mesh] = counts.GetValueOrDefault(mesh) + 1;
		}
	}

	private static bool TryCreateStaticBatchedRenderer(IRenderer renderer, [NotNullWhen(true)] out StaticBatchedRenderer? result)
	{
		result = null;

		int[]? subMeshIndices = GetStaticBatchSubMeshIndices(renderer);
		if (subMeshIndices is null)
		{
			return false;
		}

		IGameObject? gameObject = renderer.GameObject_C25P;
		IMeshFilter? meshFilter = gameObject?.TryGetComponent<IMeshFilter>();
		ITransform? transform = gameObject?.TryGetComponent<ITransform>();
		IMesh? combinedMesh = meshFilter?.MeshP;
		if (gameObject is null || meshFilter is null || transform is null || combinedMesh is null)
		{
			Logger.Warning(LogCategory.Processing, $"The static batched renderer on '{gameObject?.Name}' cannot be separated because its GameObject, MeshFilter, Transform or combined mesh is missing.");
			return false;
		}

		string name = GameObjectNameCleaner.CleanName(gameObject.Name);
		if (name.Length == 0)
		{
			// The same fallback the exporter uses for unnamed meshes
			name = "Mesh";
		}

		result = new StaticBatchedRenderer(renderer, meshFilter, transform, combinedMesh, subMeshIndices, name);
		return true;
	}

	/// <summary>
	/// Gets the submeshes of the combined mesh that belong to a renderer.
	/// </summary>
	/// <returns>Null if the renderer is not static batched.</returns>
	internal static int[]? GetStaticBatchSubMeshIndices(IRenderer renderer)
	{
		if (renderer.Has_StaticBatchInfo_C25())
		{
			int first = renderer.StaticBatchInfo_C25.FirstSubMesh;
			int count = renderer.StaticBatchInfo_C25.SubMeshCount;
			return count == 0 ? null : Enumerable.Range(first, count).ToArray();
		}
		else if (renderer.Has_SubsetIndices_C25())
		{
			AssetList<uint> subsetIndices = renderer.SubsetIndices_C25;
			if (subsetIndices.Count == 0 || subsetIndices.Any(i => i > int.MaxValue))
			{
				return null;
			}
			return subsetIndices.Select(i => (int)i).ToArray();
		}
		else
		{
			return null;
		}
	}

	/// <summary>
	/// Groups renderers by name, preserving the order in which names first appear.
	/// </summary>
	private static List<Group> GroupByName(List<StaticBatchedRenderer> renderers)
	{
		List<Group> groups = [];
		Dictionary<string, Group> groupsByName = new(StringComparer.Ordinal);
		foreach (StaticBatchedRenderer renderer in renderers)
		{
			if (!groupsByName.TryGetValue(renderer.GroupName, out Group? group))
			{
				group = new Group(renderer.GroupName);
				groupsByName.Add(renderer.GroupName, group);
				groups.Add(group);
			}
			group.Instances.Add(renderer);
		}
		return groups;
	}

	/// <summary>
	/// Groups renderers by combined mesh, preserving the order in which combined meshes first appear.
	/// </summary>
	private static List<(IMesh CombinedMesh, List<GroupMember> Members)> GroupByCombinedMesh(List<Group> groups)
	{
		List<(IMesh, List<GroupMember>)> batches = [];
		Dictionary<IMesh, List<GroupMember>> batchesByMesh = new(ReferenceEqualityComparer.Instance);
		foreach (Group group in groups)
		{
			for (int i = 0; i < group.Instances.Count; i++)
			{
				IMesh combinedMesh = group.Instances[i].CombinedMesh;
				if (!batchesByMesh.TryGetValue(combinedMesh, out List<GroupMember>? members))
				{
					members = [];
					batchesByMesh.Add(combinedMesh, members);
					batches.Add((combinedMesh, members));
				}
				members.Add(new GroupMember(group, i));
			}
		}
		return batches;
	}

	private static bool TryReconstruct(StaticBatchedRenderer instance, MeshData combinedData, [NotNullWhen(true)] out ReconstructedMesh? reconstructed)
	{
		string? failureReason;
		try
		{
			if (StaticMeshReconstructor.TryReconstruct(instance, combinedData, out reconstructed, out failureReason))
			{
				return true;
			}
		}
		catch (Exception ex)
		{
			reconstructed = null;
			failureReason = ex.Message;
		}
		Logger.Warning(LogCategory.Processing, $"Could not separate the static mesh of '{instance.Renderer.GameObject_C25P?.Name}': {failureReason}");
		return false;
	}

	internal static MeshData? TryReadMeshData(IMesh mesh)
	{
		try
		{
			if (mesh.CheckAssetIntegrity() && MeshData.TryMakeFromMesh(mesh, out MeshData data))
			{
				return data;
			}
		}
		catch (Exception ex)
		{
			Logger.Verbose(LogCategory.Processing, $"Reading mesh '{mesh.Name}' failed: {ex.Message}");
		}
		return null;
	}

	/// <param name="discardedMeshes">Receives the mesh if filling it fails, so that it can be removed from the export.</param>
	private static IMesh? CreateMesh(ProcessedAssetCollection collection, string name, MeshData data, List<IMesh> discardedMeshes)
	{
		if (data.IndexFormat == IndexFormat.UInt32 && !collection.Version.GreaterThanOrEquals(2017, 3))
		{
			// Unity versions before 2017.3 only support 16 bit indices. This cannot happen for meshes Unity was able to batch.
			Logger.Warning(LogCategory.Processing, $"The separated mesh '{name}' has too many vertices for Unity {collection.Version}.");
			return null;
		}

		IMesh mesh = collection.CreateMesh();
		try
		{
			mesh.Name = name;
			mesh.FillWithCompressedMeshData(data);
		}
		catch
		{
			discardedMeshes.Add(mesh);
			throw;
		}
		return mesh;
	}

	private static void Apply(StaticBatchedRenderer instance, IMesh mesh)
	{
		IRenderer renderer = instance.Renderer;
		if (renderer.Has_StaticBatchInfo_C25())
		{
			renderer.StaticBatchInfo_C25.Reset();
		}
		else if (renderer.Has_SubsetIndices_C25())
		{
			renderer.SubsetIndices_C25.Clear();
		}
		renderer.StaticBatchRoot_C25P = null;

		instance.MeshFilter.MeshP = mesh;

		// The GameObject was static. Static batching only applies to GameObjects marked as batching static.
		renderer.MarkGameObjectAsStatic();
	}

	/// <summary>
	/// Removes combined meshes from the export once nothing references them, as well as meshes that could not be created.
	/// </summary>
	/// <returns>The number of removed combined meshes.</returns>
	private static int DeleteUnusedMeshes(
		ProcessedAssetCollection collection,
		List<(IMesh CombinedMesh, List<GroupMember> Members)> batches,
		Dictionary<IMesh, int> referenceCounts,
		Dictionary<IMesh, int> separatedReferenceCounts,
		List<IMesh> discardedMeshes)
	{
		List<IUnityObjectBase> unused = [];
		foreach ((IMesh combinedMesh, _) in batches)
		{
			int separated = separatedReferenceCounts.GetValueOrDefault(combinedMesh);
			if (separated > 0 && separated >= referenceCounts.GetValueOrDefault(combinedMesh) && combinedMesh.MainAsset is null)
			{
				unused.Add(combinedMesh);
			}
		}
		int deletedCombinedMeshCount = unused.Count;
		unused.AddRange(discardedMeshes);

		if (unused.Count > 0)
		{
			DeletedAssetsInformation deletedAssets = collection.CreateAsset(-1, static assetInfo => new DeletedAssetsInformation(assetInfo));
			deletedAssets.DeletedAssets.AddRange(unused);
			deletedAssets.SetMainAsset();
		}
		return deletedCombinedMeshCount;
	}

	/// <summary>
	/// A renderer in a <see cref="Group"/>.
	/// </summary>
	/// <param name="Group">The group of the renderer.</param>
	/// <param name="Index">The index of the renderer in <see cref="Group.Instances"/>.</param>
	private readonly record struct GroupMember(Group Group, int Index);

	/// <summary>
	/// The static batched renderers that share a cleaned GameObject name.
	/// </summary>
	private sealed class Group(string name)
	{
		private readonly Dictionary<(int, int, int, int, int), List<Box>> boxesBySignature = [];

		public string Name { get; } = name;

		/// <summary>
		/// The renderers, in the order they were found.
		/// </summary>
		public List<StaticBatchedRenderer> Instances { get; } = [];

		/// <summary>
		/// The distinct geometries of the instances.
		/// </summary>
		public List<Box> Boxes { get; } = [];

		/// <summary>
		/// Adds an instance to the box with the same geometry, or to a new box.
		/// </summary>
		public void Add(int index, ReconstructedMesh reconstructed)
		{
			(int, int, int, int, int) signature = StaticMeshComparer.GetSignature(reconstructed.Data);
			if (!boxesBySignature.TryGetValue(signature, out List<Box>? candidates))
			{
				candidates = [];
				boxesBySignature.Add(signature, candidates);
			}

			Box? box = candidates.Find(b => StaticMeshComparer.AreEquivalent(b.Representative, reconstructed));
			if (box is null)
			{
				box = new Box(reconstructed);
				candidates.Add(box);
				Boxes.Add(box);
			}
			box.Add(index, reconstructed);
		}

		/// <summary>
		/// Orders the boxes by their first instance, which does not depend on the order the combined meshes were processed in.
		/// </summary>
		public void SortBoxes()
		{
			Boxes.Sort(static (a, b) => a.FirstIndex.CompareTo(b.FirstIndex));
		}

		public void ReleaseBoxes()
		{
			boxesBySignature.Clear();
			Boxes.Clear();
		}
	}

	/// <summary>
	/// Instances of a group that share the same geometry.
	/// </summary>
	private sealed class Box(ReconstructedMesh representative)
	{
		private bool uv1WasCopyOfUV0 = representative.UV1WasCopyOfUV0;
		private bool uv2WasReplaced = representative.UV2WasReplaced;

		/// <summary>
		/// The first instance. Other instances are compared with it.
		/// </summary>
		public ReconstructedMesh Representative { get; } = representative;

		/// <summary>
		/// The instance with the smallest rounding error. Its data is used for the separated mesh.
		/// </summary>
		public ReconstructedMesh Best { get; private set; } = representative;

		/// <summary>
		/// The indices of the instances in <see cref="Group.Instances"/>.
		/// </summary>
		public List<int> Members { get; } = [];

		public int FirstIndex { get; private set; } = int.MaxValue;

		public void Add(int index, ReconstructedMesh reconstructed)
		{
			Members.Add(index);
			FirstIndex = Math.Min(FirstIndex, index);
			uv1WasCopyOfUV0 &= reconstructed.UV1WasCopyOfUV0;
			uv2WasReplaced &= reconstructed.UV2WasReplaced;
			if (reconstructed.PositionTolerance < Best.PositionTolerance)
			{
				Best = reconstructed;
			}
		}

		/// <summary>
		/// Gets the mesh that an existing mesh must match to be used by every member.
		/// </summary>
		/// <remarks>
		/// A channel removed from one member may only be present in the existing mesh if it was removed from every member.
		/// </remarks>
		public ReconstructedMesh GetMatchingCriteria()
		{
			return Best with { UV1WasCopyOfUV0 = uv1WasCopyOfUV0, UV2WasReplaced = uv2WasReplaced };
		}
	}

	/// <summary>
	/// Finds meshes from the game files that a separated instance can use.
	/// </summary>
	private sealed class ExistingMeshIndex
	{
		private readonly Dictionary<string, List<IMesh>> meshesByName = new(StringComparer.Ordinal);
		private readonly Dictionary<(int VertexCount, int IndexCount, int SubMeshCount), List<IMesh>> meshesByStructure = [];
		private readonly Dictionary<IMesh, (MeshData Data, double PositionTolerance)?> dataCache = new(ReferenceEqualityComparer.Instance);

		public ExistingMeshIndex(IEnumerable<IMesh> meshes, HashSet<IMesh> combinedMeshes)
		{
			foreach (IMesh mesh in meshes)
			{
				if (combinedMeshes.Contains(mesh) || mesh.IsCombinedMesh())
				{
					continue;
				}

				string name = mesh.Name.String;
				if (!meshesByName.TryGetValue(name, out List<IMesh>? namedList))
				{
					namedList = [];
					meshesByName.Add(name, namedList);
				}
				namedList.Add(mesh);

				(int, int, int) key = GetStructure(mesh);
				if (!meshesByStructure.TryGetValue(key, out List<IMesh>? structureList))
				{
					structureList = [];
					meshesByStructure.Add(key, structureList);
				}
				structureList.Add(mesh);
			}
		}

		/// <summary>
		/// Meshes with the same name are preferred. Otherwise, any mesh with identical structure and geometry is used.
		/// </summary>
		/// <remarks>
		/// Only a mesh with the same name may have more submeshes or vertices than the instance,
		/// because a mesh with an unrelated name would need a stronger reason to be considered the original.
		/// </remarks>
		public IMesh? FindMatch(string name, ReconstructedMesh instance)
		{
			if (meshesByName.TryGetValue(name, out List<IMesh>? namedMeshes) && FindBestMatch(namedMeshes, instance) is { } namedMatch)
			{
				return namedMatch;
			}

			MeshData data = instance.Data;
			int indexCount = data.SubMeshes.Sum(s => s.IndexCount);
			if (meshesByStructure.TryGetValue((data.Vertices.Length, indexCount, data.SubMeshes.Length), out List<IMesh>? structuralMatches))
			{
				return FindBestMatch(structuralMatches, instance);
			}

			return null;
		}

		/// <summary>
		/// Forgets the decoded meshes, which are only reused within a group.
		/// </summary>
		public void ClearCache()
		{
			dataCache.Clear();
		}

		/// <summary>
		/// Prefers a mesh with exactly the instance's channels over one that also has channels the instance lost in the batch.
		/// </summary>
		private IMesh? FindBestMatch(List<IMesh> candidates, ReconstructedMesh instance)
		{
			IMesh? fallback = null;
			foreach (IMesh mesh in candidates)
			{
				if (Matches(mesh, instance, out bool sameChannels))
				{
					if (sameChannels)
					{
						return mesh;
					}
					fallback ??= mesh;
				}
			}
			return fallback;
		}

		private bool Matches(IMesh mesh, ReconstructedMesh instance, out bool sameChannels)
		{
			sameChannels = false;
			if (!CouldMatch(mesh, instance.Data))
			{
				return false;
			}

			if (!dataCache.TryGetValue(mesh, out (MeshData Data, double PositionTolerance)? existing))
			{
				MeshData? data = TryReadMeshData(mesh);
				existing = data is null ? null : (data.Value, StaticMeshComparer.GetPositionTolerance(data.Value));
				dataCache.Add(mesh, existing);
			}
			return existing is not null && StaticMeshComparer.MatchesExistingMesh(instance, existing.Value.Data, existing.Value.PositionTolerance, out sameChannels);
		}

		/// <summary>
		/// Compares the counts that are available without decoding the mesh.
		/// </summary>
		private static bool CouldMatch(IMesh mesh, MeshData instance)
		{
			AccessListBase<ISubMesh> subMeshes = mesh.SubMeshes;
			if (subMeshes.Count < instance.SubMeshes.Length || GetVertexCount(mesh) < instance.Vertices.Length)
			{
				return false;
			}

			for (int i = 0; i < instance.SubMeshes.Length; i++)
			{
				ISubMesh subMesh = subMeshes[i];
				if (subMesh.IndexCount != (uint)instance.SubMeshes[i].IndexCount || subMesh.GetTopology() != instance.SubMeshes[i].Topology)
				{
					return false;
				}
			}
			return true;
		}

		private static (int, int, int) GetStructure(IMesh mesh)
		{
			long indexCount = 0;
			foreach (ISubMesh subMesh in mesh.SubMeshes)
			{
				indexCount += subMesh.IndexCount;
			}
			return (GetVertexCount(mesh), (int)Math.Min(indexCount, int.MaxValue), mesh.SubMeshes.Count);
		}

		private static int GetVertexCount(IMesh mesh)
		{
			long vertexCount = mesh.VertexData.VertexCount > 0
				? mesh.VertexData.VertexCount
				: mesh.CompressedMesh.Vertices.NumItems / 3;
			return (int)Math.Min(vertexCount, int.MaxValue);
		}
	}
}
