using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// Decides whether two meshes have the same geometry, allowing for the rounding error introduced by static batching.
/// </summary>
/// <remarks>
/// Topology must match exactly: submesh structure, every index and the set of vertex channels.
/// Vertex attributes are compared with tolerances. Those cover single precision world space positions and
/// half precision normals and UVs, and are still far tighter than any visible difference.
/// Values that are NaN in both meshes are considered equal.
/// </remarks>
internal static class StaticMeshComparer
{
	/// <summary>
	/// Normals and tangents are unit vectors. 0.02 is about one degree, and covers 8-bit normals.
	/// </summary>
	private const double DirectionTolerance = 0.02;

	/// <summary>
	/// Undoing a non-uniform scale amplifies the rounding error of stored normals and tangents.
	/// This much tolerance is allowed per unit of amplification, which covers half precision directions.
	/// </summary>
	private const double DirectionToleranceGrowth = 0.002;

	/// <summary>
	/// Covers 8-bit vertex colors.
	/// </summary>
	private const double ColorTolerance = 0.01;

	/// <summary>
	/// Relative tolerance for UVs, which covers half precision.
	/// </summary>
	private const double UVTolerance = 0.002;

	/// <summary>
	/// The number of vertices compared before everything else, so that most different meshes are rejected quickly.
	/// </summary>
	private const int SampleCount = 16;

	/// <summary>
	/// Two separated instances belong to the same mesh.
	/// </summary>
	public static bool AreEquivalent(ReconstructedMesh a, ReconstructedMesh b)
	{
		MeshData dataA = a.Data;
		MeshData dataB = b.Data;
		if (dataA.Vertices.Length != dataB.Vertices.Length
			|| dataA.SubMeshes.Length != dataB.SubMeshes.Length
			|| GetChannelMask(dataA) != GetChannelMask(dataB))
		{
			return false;
		}

		Tolerances tolerances = new(
			a.PositionTolerance + b.PositionTolerance,
			GetDirectionTolerance(a.DirectionErrorAmplification + b.DirectionErrorAmplification),
			Math.Max(a.LightmapUVScale, b.LightmapUVScale),
			CompareColors: true,
			CompareUV0WithLightmapUV: false);

		if (!AreVerticesEqual(dataA, dataB, null, tolerances, GetSampleStep(dataA)))
		{
			return false;
		}

		for (int i = 0; i < dataA.SubMeshes.Length; i++)
		{
			if (!AreSubMeshesEqual(dataA, dataA.SubMeshes[i], dataB, dataB.SubMeshes[i]))
			{
				return false;
			}
		}

		return AreVerticesEqual(dataA, dataB, null, tolerances, 1);
	}

	/// <summary>
	/// A separated instance can use an existing mesh from the game files.
	/// </summary>
	/// <remarks>
	/// The existing mesh may have more submeshes and more vertices. Static batching only includes the submeshes that have a material,
	/// and the reconstruction only recovers the vertices those submeshes use, so vertices are matched through the index buffers.
	/// <br/>
	/// Static batching copies vertex channels unchanged, so the channels must be the same, with these exceptions:
	/// <list type="bullet">
	/// <item>UV1 that was removed as a copy of UV0. The existing UV1 must then equal UV0, or it would change the lightmap layout.</item>
	/// <item>UV2 that static batching replaced with realtime lightmap UVs.</item>
	/// <item>White vertex colors, which static batching fills in for meshes without colors when other meshes in the batch have them.</item>
	/// </list>
	/// </remarks>
	/// <param name="existingPositionTolerance">The rounding error of the existing mesh's positions. See <see cref="GetPositionTolerance(MeshData)"/>.</param>
	/// <param name="sameChannels">Whether the existing mesh has no channels that the instance lacks.</param>
	public static bool MatchesExistingMesh(ReconstructedMesh instance, MeshData existing, double existingPositionTolerance, out bool sameChannels)
	{
		sameChannels = false;
		MeshData data = instance.Data;
		if (data.SubMeshes.Length > existing.SubMeshes.Length || data.Vertices.Length > existing.Vertices.Length)
		{
			return false;
		}

		bool colorsAreFiller = data.HasColors && !existing.HasColors && AreAllWhite(data.Colors);
		int instanceChannels = GetChannelMask(data) & ~(colorsAreFiller ? ColorChannel : 0);
		int existingChannels = GetChannelMask(existing);
		int removedChannels = (instance.UV1WasCopyOfUV0 ? UV1Channel : 0) | (instance.UV2WasReplaced ? UV2Channel : 0);
		if ((instanceChannels & ~existingChannels) != 0 || (existingChannels & ~instanceChannels & ~removedChannels) != 0)
		{
			return false;
		}

		Tolerances tolerances = new(
			instance.PositionTolerance + existingPositionTolerance,
			GetDirectionTolerance(instance.DirectionErrorAmplification + 1),
			instance.LightmapUVScale,
			CompareColors: !colorsAreFiller,
			CompareUV0WithLightmapUV: instance.UV1WasCopyOfUV0 && existing.HasUV1);

		if (!AreFirstIndexedVerticesEqual(data, existing, tolerances))
		{
			return false;
		}

		int[]? vertexMap = MapVertices(data, existing);
		if (vertexMap is null || !AreVerticesEqual(data, existing, vertexMap, tolerances, 1))
		{
			return false;
		}

		sameChannels = instanceChannels == existingChannels;
		return true;
	}

	/// <summary>
	/// The rounding error of positions that were stored with single precision.
	/// </summary>
	public static double GetPositionTolerance(MeshData data)
	{
		return GetMaxCoordinate(data.Vertices) * 1e-6;
	}

	/// <summary>
	/// A cheap key that equal meshes always share.
	/// </summary>
	public static (int VertexCount, int SubMeshCount, int IndexCount, int ChannelMask, int IndexHash) GetSignature(MeshData data)
	{
		int indexHash = 17;
		unchecked
		{
			foreach (SubMeshData subMesh in data.SubMeshes)
			{
				indexHash = indexHash * 31 + (int)subMesh.Topology;
				ReadOnlySpan<uint> indices = data.ProcessedIndexBuffer.AsSpan(subMesh.FirstIndex, subMesh.IndexCount);
				foreach (uint index in indices)
				{
					indexHash = indexHash * 31 + (int)(index + subMesh.BaseVertex);
				}
			}
		}
		return (data.Vertices.Length, data.SubMeshes.Length, data.ProcessedIndexBuffer.Length, GetChannelMask(data), indexHash);
	}

	private const int ColorChannel = 1 << 2;
	private const int UV1Channel = 1 << 4;
	private const int UV2Channel = 1 << 5;

	private static int GetChannelMask(MeshData data)
	{
		int mask = 0;
		mask |= data.HasNormals ? 1 << 0 : 0;
		mask |= data.HasTangents ? 1 << 1 : 0;
		mask |= data.HasColors ? ColorChannel : 0;
		mask |= data.HasUV0 ? 1 << 3 : 0;
		mask |= data.HasUV1 ? UV1Channel : 0;
		mask |= data.HasUV2 ? UV2Channel : 0;
		mask |= data.HasUV3 ? 1 << 6 : 0;
		mask |= data.HasUV4 ? 1 << 7 : 0;
		mask |= data.HasUV5 ? 1 << 8 : 0;
		mask |= data.HasUV6 ? 1 << 9 : 0;
		mask |= data.HasUV7 ? 1 << 10 : 0;
		return mask;
	}

	private static double GetDirectionTolerance(double totalAmplification)
	{
		return Math.Max(DirectionTolerance, DirectionToleranceGrowth * totalAmplification);
	}

	private static int GetSampleStep(MeshData data)
	{
		return Math.Max(1, data.Vertices.Length / SampleCount);
	}

	private static bool AreSubMeshesEqual(MeshData a, SubMeshData subMeshA, MeshData b, SubMeshData subMeshB)
	{
		if (subMeshA.Topology != subMeshB.Topology || subMeshA.IndexCount != subMeshB.IndexCount)
		{
			return false;
		}
		if (!IsInRange(subMeshA, a.ProcessedIndexBuffer.Length) || !IsInRange(subMeshB, b.ProcessedIndexBuffer.Length))
		{
			return false;
		}

		ReadOnlySpan<uint> indicesA = a.ProcessedIndexBuffer.AsSpan(subMeshA.FirstIndex, subMeshA.IndexCount);
		ReadOnlySpan<uint> indicesB = b.ProcessedIndexBuffer.AsSpan(subMeshB.FirstIndex, subMeshB.IndexCount);
		long baseVertexA = subMeshA.BaseVertex;
		long baseVertexB = subMeshB.BaseVertex;
		for (int i = 0; i < indicesA.Length; i++)
		{
			if (indicesA[i] + baseVertexA != indicesB[i] + baseVertexB)
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsInRange(SubMeshData subMesh, int indexBufferLength)
	{
		return subMesh.FirstIndex >= 0 && subMesh.IndexCount >= 0 && (long)subMesh.FirstIndex + subMesh.IndexCount <= indexBufferLength;
	}

	/// <summary>
	/// Compares the vertices that the first indices of each submesh refer to.
	/// This rejects most different meshes before every vertex is paired.
	/// </summary>
	private static bool AreFirstIndexedVerticesEqual(MeshData instance, MeshData existing, Tolerances tolerances)
	{
		for (int s = 0; s < instance.SubMeshes.Length; s++)
		{
			SubMeshData subMeshA = instance.SubMeshes[s];
			SubMeshData subMeshB = existing.SubMeshes[s];
			if (subMeshA.Topology != subMeshB.Topology
				|| subMeshA.IndexCount != subMeshB.IndexCount
				|| !IsInRange(subMeshA, instance.ProcessedIndexBuffer.Length)
				|| !IsInRange(subMeshB, existing.ProcessedIndexBuffer.Length))
			{
				return false;
			}

			int count = Math.Min(subMeshA.IndexCount, SampleCount);
			for (int i = 0; i < count; i++)
			{
				long vertexA = instance.ProcessedIndexBuffer[subMeshA.FirstIndex + i] + (long)subMeshA.BaseVertex;
				long vertexB = existing.ProcessedIndexBuffer[subMeshB.FirstIndex + i] + (long)subMeshB.BaseVertex;
				if (vertexA >= instance.Vertices.Length || vertexB >= existing.Vertices.Length
					|| !AreVerticesEqual(instance, (int)vertexA, existing, (int)vertexB, tolerances))
				{
					return false;
				}
			}
		}
		return true;
	}

	/// <summary>
	/// Pairs each instance vertex with the existing vertex at the same place in the index buffers.
	/// </summary>
	/// <returns>
	/// The existing vertex for each instance vertex, or -1 for instance vertices that no index refers to.
	/// Null if the index buffers do not correspond.
	/// </returns>
	private static int[]? MapVertices(MeshData instance, MeshData existing)
	{
		int[] map = new int[instance.Vertices.Length];
		map.AsSpan().Fill(-1);
		for (int s = 0; s < instance.SubMeshes.Length; s++)
		{
			SubMeshData subMeshA = instance.SubMeshes[s];
			SubMeshData subMeshB = existing.SubMeshes[s];
			if (subMeshA.Topology != subMeshB.Topology
				|| subMeshA.IndexCount != subMeshB.IndexCount
				|| !IsInRange(subMeshA, instance.ProcessedIndexBuffer.Length)
				|| !IsInRange(subMeshB, existing.ProcessedIndexBuffer.Length))
			{
				return null;
			}

			ReadOnlySpan<uint> indicesA = instance.ProcessedIndexBuffer.AsSpan(subMeshA.FirstIndex, subMeshA.IndexCount);
			ReadOnlySpan<uint> indicesB = existing.ProcessedIndexBuffer.AsSpan(subMeshB.FirstIndex, subMeshB.IndexCount);
			for (int i = 0; i < indicesA.Length; i++)
			{
				long vertexA = indicesA[i] + (long)subMeshA.BaseVertex;
				long vertexB = indicesB[i] + (long)subMeshB.BaseVertex;
				if (vertexA < 0 || vertexA >= instance.Vertices.Length || vertexB < 0 || vertexB >= existing.Vertices.Length)
				{
					return null;
				}

				ref int mapped = ref map[vertexA];
				if (mapped < 0)
				{
					mapped = (int)vertexB;
				}
				else if (mapped != vertexB)
				{
					return null;
				}
			}
		}
		return map;
	}

	/// <summary>
	/// Compares the vertices of <paramref name="a"/> with the corresponding vertices of <paramref name="b"/>.
	/// </summary>
	/// <param name="vertexMap">The vertex of <paramref name="b"/> for each vertex of <paramref name="a"/>, or null if they correspond one to one.</param>
	/// <param name="step">1 to compare every vertex. Larger values compare a sample.</param>
	private static bool AreVerticesEqual(MeshData a, MeshData b, int[]? vertexMap, Tolerances tolerances, int step)
	{
		for (int i = 0; i < a.Vertices.Length; i += step)
		{
			int j = vertexMap is null ? i : vertexMap[i];
			if (j >= 0 && !AreVerticesEqual(a, i, b, j, tolerances))
			{
				return false;
			}
		}
		return true;
	}

	/// <remarks>
	/// Every channel of <paramref name="a"/> is compared, except colors when they are excluded. The caller ensures that <paramref name="b"/> has them.
	/// </remarks>
	private static bool AreVerticesEqual(MeshData a, int i, MeshData b, int j, Tolerances tolerances)
	{
		return AreClose(a.Vertices[i], b.Vertices[j], tolerances.Position)
			&& (!a.HasNormals || AreClose(a.Normals[i], b.Normals![j], tolerances.Direction))
			&& (!a.HasTangents || AreTangentsClose(a.Tangents[i], b.Tangents![j], tolerances.Direction))
			&& (!tolerances.CompareColors || !a.HasColors || AreClose(a.Colors[i].Vector, b.Colors![j].Vector, ColorTolerance))
			&& (!a.HasUV0 || AreUVsClose(a.UV0[i], b.UV0![j], 1))
			&& (!a.HasUV1 || AreUVsClose(a.UV1[i], b.UV1![j], tolerances.LightmapUVScale))
			&& (!tolerances.CompareUV0WithLightmapUV || AreUVsClose(a.UV0![i], b.UV1![j], tolerances.LightmapUVScale))
			&& (!a.HasUV2 || AreUVsClose(a.UV2[i], b.UV2![j], 1))
			&& (!a.HasUV3 || AreUVsClose(a.UV3[i], b.UV3![j], 1))
			&& (!a.HasUV4 || AreUVsClose(a.UV4[i], b.UV4![j], 1))
			&& (!a.HasUV5 || AreUVsClose(a.UV5[i], b.UV5![j], 1))
			&& (!a.HasUV6 || AreUVsClose(a.UV6[i], b.UV6![j], 1))
			&& (!a.HasUV7 || AreUVsClose(a.UV7[i], b.UV7![j], 1));
	}

	private static bool AreClose(float a, float b, double tolerance)
	{
		// Equals is true for two NaNs and for equal infinities, whose difference is NaN.
		return Math.Abs((double)a - b) <= tolerance || a.Equals(b);
	}

	private static bool AreClose(Vector3 a, Vector3 b, double tolerance)
	{
		return AreClose(a.X, b.X, tolerance) && AreClose(a.Y, b.Y, tolerance) && AreClose(a.Z, b.Z, tolerance);
	}

	private static bool AreClose(Vector4 a, Vector4 b, double tolerance)
	{
		return AreClose(a.X, b.X, tolerance) && AreClose(a.Y, b.Y, tolerance) && AreClose(a.Z, b.Z, tolerance) && AreClose(a.W, b.W, tolerance);
	}

	private static bool AreTangentsClose(Vector4 a, Vector4 b, double tolerance)
	{
		return AreClose(a.AsVector3(), b.AsVector3(), tolerance) && a.W < 0 == b.W < 0;
	}

	private static bool AreUVsClose(Vector2 a, Vector2 b, double scale)
	{
		double magnitude = Math.Max(1, Math.Max(Math.Max(Math.Abs(a.X), Math.Abs(a.Y)), Math.Max(Math.Abs(b.X), Math.Abs(b.Y))));
		double tolerance = UVTolerance * magnitude * scale;
		return AreClose(a.X, b.X, tolerance) && AreClose(a.Y, b.Y, tolerance);
	}

	private static bool AreAllWhite(ColorFloat[] colors)
	{
		Vector4 white = Vector4.One;
		foreach (ColorFloat color in colors)
		{
			if (!AreClose(color.Vector, white, ColorTolerance))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Gets the largest absolute coordinate, which determines the rounding error of single precision positions.
	/// </summary>
	/// <remarks>
	/// Coordinates that are not finite are ignored, because they are compared exactly.
	/// </remarks>
	public static double GetMaxCoordinate(ReadOnlySpan<Vector3> vertices)
	{
		double max = 0;
		foreach (Vector3 vertex in vertices)
		{
			max = MaxFinite(max, vertex.X);
			max = MaxFinite(max, vertex.Y);
			max = MaxFinite(max, vertex.Z);
		}
		return max;

		static double MaxFinite(double max, float value) => float.IsFinite(value) ? Math.Max(max, Math.Abs(value)) : max;
	}

	/// <param name="Position">The maximum difference of each position coordinate.</param>
	/// <param name="Direction">The maximum difference of each normal and tangent component.</param>
	/// <param name="LightmapUVScale">How much the tolerance for UV1 is increased.</param>
	/// <param name="CompareColors">False if the colors of the first mesh are known to be filler.</param>
	/// <param name="CompareUV0WithLightmapUV">True if the UV0 of the first mesh must equal the UV1 of the second.</param>
	private readonly record struct Tolerances(double Position, double Direction, double LightmapUVScale, bool CompareColors, bool CompareUV0WithLightmapUV);
}
