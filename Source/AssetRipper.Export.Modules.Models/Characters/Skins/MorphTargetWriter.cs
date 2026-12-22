using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using System.Text.Json.Nodes;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Writes the blend shapes of one mesh into the primitives that are made from it.
/// </summary>
/// <remarks>
/// SharpGLTF stores equal vertices only once, so the vertices of a primitive are not those of the mesh. Its own way to find them
/// is by position and normal, which would also move the vertices of other parts at the same place.
/// </remarks>
internal sealed class MorphTargetWriter(BlendShapes shapes)
{
	/// <summary>
	/// Such vertices are stored once, and only one of the movements is kept.
	/// </summary>
	private const string LostMovement = "some vertices are equal at rest but move differently";

	private readonly Dictionary<IPrimitiveBuilder, HashSet<uint>> verticesByPrimitive = new();

	/// <summary>
	/// What the blend shapes in the file lack, as the end of a sentence that starts with "because", or null.
	/// </summary>
	public string? Problem { get; private set; }

	/// <summary>
	/// Writes the shapes for one submesh whose vertices are already in the primitive.
	/// </summary>
	/// <param name="primitive">The primitive, which can also hold other submeshes with the same material.</param>
	/// <param name="preprocessor">What the mesh does with every vertex before it stores it.</param>
	/// <param name="vertices">The indices of the submesh.</param>
	/// <param name="getVertex">Makes the vertex for an index, in the same way as for the primitive.</param>
	public void Write<TvG, TvM, TvS>(
		PrimitiveBuilder<MaterialBuilder, TvG, TvM, TvS> primitive,
		VertexPreprocessor<TvG, TvM, TvS> preprocessor,
		IEnumerable<uint> vertices,
		Func<uint, VertexBuilder<TvG, TvM, TvS>> getVertex)
		where TvG : unmanaged, IVertexGeometry
		where TvM : unmanaged, IVertexMaterial
		where TvS : unmanaged, IVertexSkinning
	{
		if (!verticesByPrimitive.TryGetValue(primitive, out HashSet<uint>? used))
		{
			used = [];
			verticesByPrimitive.Add(primitive, used);
		}
		used.UnionWith(vertices);

		Dictionary<VertexBuilder<TvG, TvM, TvS>, int> stored = new(primitive.Vertices.Count);
		for (int i = 0; i < primitive.Vertices.Count; i++)
		{
			stored.TryAdd(primitive.Vertices[i], i);
		}

		Dictionary<int, int> storedByVertex = new(used.Count);
		int[] shareCounts = new int[primitive.Vertices.Count];
		foreach (uint index in used)
		{
			VertexBuilder<TvG, TvM, TvS> vertex = getVertex(index);
			if (preprocessor.PreprocessVertex(ref vertex) && stored.TryGetValue(vertex, out int storedIndex))
			{
				storedByVertex.Add((int)index, storedIndex);
				shareCounts[storedIndex]++;
			}
		}

		for (int i = 0; i < shapes.Targets.Count; i++)
		{
			WriteTarget(primitive, i, storedByVertex, shareCounts);
		}
	}

	/// <summary>
	/// Makes the targets complete and writes their names, when all submeshes are written.
	/// </summary>
	/// <returns>False when nothing moves, see <see cref="MorphTargetCounts.TryEqualize"/>.</returns>
	public bool TryFinish(IMeshBuilder<MaterialBuilder> mesh)
	{
		if (!MorphTargetCounts.TryEqualize(mesh, shapes.Layout.TargetCount))
		{
			Problem = "the shapes do not move anything";
			return false;
		}

		JsonArray names = [];
		foreach (string name in shapes.Layout.TargetNames)
		{
			names.Add((JsonNode)JsonValue.Create(name));
		}
		JsonObject extras = new();
		extras.Add("targetNames", names);
		mesh.Extras = extras;
		return true;
	}

	private void WriteTarget(IPrimitiveBuilder primitive, int target, Dictionary<int, int> storedByVertex, int[] shareCounts)
	{
		Dictionary<int, (BlendShapeDelta Delta, int Count)> written = new();
		foreach (BlendShapeDelta delta in shapes.Targets[target])
		{
			if (!storedByVertex.TryGetValue(delta.Vertex, out int storedIndex))
			{
				continue;
			}
			if (written.TryGetValue(storedIndex, out (BlendShapeDelta Delta, int Count) first))
			{
				if (first.Delta.Position != delta.Position || first.Delta.Normal != delta.Normal)
				{
					Problem = LostMovement;
				}
				written[storedIndex] = (first.Delta, first.Count + 1);
				continue;
			}

			written.Add(storedIndex, (delta, 1));
			VertexGeometryDelta geometry = new(
				GlbCoordinateConversion.ToGltfVector3Convert(delta.Position),
				GlbCoordinateConversion.ToGltfVector3Convert(delta.Normal),
				default);
			primitive.SetVertexDelta(target, storedIndex, geometry, default);
		}

		// A vertex that shares its place but is not in the list does not move at all.
		if (written.Any(pair => pair.Value.Count != shareCounts[pair.Key]))
		{
			Problem = LostMovement;
		}
	}
}
