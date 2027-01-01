using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Meshes that the browser gets in one answer.
/// </summary>
/// <param name="Meshes">The numbers of the meshes.</param>
/// <param name="Size">About how many bytes the answer has.</param>
/// <param name="IsShown">Whether the game shows any of them. The browser asks for the others only when somebody wants to see them.</param>
internal sealed record class MeshChunk(IReadOnlyList<int> Meshes, long Size, bool IsShown);

/// <summary>
/// Decides which meshes the browser gets first.
/// </summary>
internal static class ChunkPlan
{
	/// <summary>
	/// The first answer is small, so that there is something to see soon.
	/// </summary>
	public const long FirstChunkSize = 2 << 20;
	/// <summary>
	/// The size of the other answers.
	/// </summary>
	public const long ChunkSize = 6 << 20;

	/// <summary>
	/// Puts all meshes into chunks: first what looks largest from the camera, at the end what the game does not show.
	/// </summary>
	/// <param name="meshes">The meshes.</param>
	/// <param name="groups">The groups that use them.</param>
	/// <param name="places">The places of the objects.</param>
	/// <param name="eye">The place of the first camera, or null.</param>
	public static IReadOnlyList<MeshChunk> Create(IReadOnlyList<GeometrySource> meshes, IReadOnlyList<RendererGroup> groups, IReadOnlyList<ScenePlace> places, Vector3? eye)
	{
		float?[] sizes = GetSizesOnScreen(meshes, groups, places, eye);
		IEnumerable<int> shown = Enumerable.Range(0, meshes.Count).Where(i => sizes[i] is not null)
			// Letters need the wall behind them.
			.OrderBy(i => meshes[i] is TextGeometry)
			.ThenByDescending(i => sizes[i]);
		// The others stay in the order of the hierarchy, because somebody who selects one often wants to see its neighbors as well.
		IEnumerable<int> hidden = Enumerable.Range(0, meshes.Count).Where(i => sizes[i] is null);

		List<MeshChunk> result = [];
		Split(shown, true);
		Split(hidden, false);
		return result;

		void Split(IEnumerable<int> numbers, bool isShown)
		{
			List<int> chunk = [];
			long size = 0;
			foreach (int number in numbers)
			{
				long added = meshes[number].EstimatedSize;
				if (chunk.Count > 0 && size + added > (result.Count == 0 ? FirstChunkSize : ChunkSize))
				{
					result.Add(new MeshChunk(chunk, size, isShown));
					chunk = [];
					size = 0;
				}
				chunk.Add(number);
				size += added;
			}
			if (chunk.Count > 0)
			{
				result.Add(new MeshChunk(chunk, size, isShown));
			}
		}
	}

	/// <summary>
	/// Finds out how large each mesh looks at most. A mesh that the game does not show has no size.
	/// </summary>
	private static float?[] GetSizesOnScreen(IReadOnlyList<GeometrySource> meshes, IReadOnlyList<RendererGroup> groups, IReadOnlyList<ScenePlace> places, Vector3? eye)
	{
		float?[] result = new float?[meshes.Count];
		foreach (RendererGroup group in groups)
		{
			if (group.ShownCount == 0)
			{
				continue;
			}
			(Vector3 center, Vector3 extent) = meshes[group.Look.Mesh].EstimatedBounds;
			foreach (RendererInstance instance in group.Instances.Take(group.ShownCount))
			{
				Matrix4x4 world = instance.MatrixObject < 0 ? Matrix4x4.Identity : places[instance.MatrixObject].World;
				float size = GetSizeOnScreen(Vector3.Transform(center, world), Vector3.TransformNormal(extent, world).Length(), eye);
				result[group.Look.Mesh] = Math.Max(result[group.Look.Mesh] ?? 0, size);
			}
		}
		return result;
	}

	private static float GetSizeOnScreen(Vector3 center, float radius, Vector3? eye)
	{
		// Without a camera, the page looks at everything from outside, so only the size matters.
		float size = eye is null ? radius : radius / Math.Max(Vector3.Distance(center, eye.Value), radius);
		// Broken numbers and points come last.
		return float.IsFinite(size) ? size : 0;
	}
}
