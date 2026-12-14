using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// Recovers the local space mesh of a static batched renderer from its combined mesh.
/// </summary>
/// <remarks>
/// Unity's static batching does the following to each renderer's mesh before appending it to a combined mesh:
/// <list type="bullet">
/// <item>Positions are transformed by <c>M = inverse(batchRoot.localToWorld) * renderer.localToWorld</c>. The batch root is usually null, so <c>M</c> is the world matrix.</item>
/// <item>Normals are transformed by the inverse transpose of <c>M</c>, and tangents by <c>M</c>. Both are renormalized.</item>
/// <item>For mirroring transforms (negative determinant), the index list of each submesh is reversed to preserve the winding order.
/// Unity 2022 and later also negate the tangent handedness (w).</item>
/// <item>The renderer's lightmap scale and offset are baked into the lightmap UVs (UV1). The renderer keeps the original values.</item>
/// <item>UV2 of renderers with realtime global illumination is replaced by their realtime lightmap UVs.</item>
/// <item>Only the submeshes that have a material are included. Each renderer's vertices form one contiguous range.</item>
/// </list>
/// This class reverses each of those steps, except the realtime lightmap UVs, which replace the original UV2 irrecoverably.
/// </remarks>
internal static class StaticMeshReconstructor
{
	/// <summary>
	/// The relative rounding error of a single precision float, with a safety margin.
	/// </summary>
	private const double FloatPrecision = 1e-6;

	public static bool TryReconstruct(
		StaticBatchedRenderer instance,
		MeshData combined,
		[NotNullWhen(true)] out ReconstructedMesh? result,
		[NotNullWhen(false)] out string? failureReason)
	{
		result = null;

		if (!TryGetVertexRange(instance.SubMeshIndices, combined, out int firstVertex, out int vertexCount, out int totalIndexCount, out failureReason))
		{
			return false;
		}

		AffineTransform localToCombined = GetLocalToCombinedTransform(instance.Renderer, instance.Transform);
		if (!localToCombined.TryInvert(out AffineTransform combinedToLocal))
		{
			failureReason = "the transform of the GameObject cannot be inverted";
			return false;
		}
		bool mirrored = localToCombined.Determinant < 0;

		ReadOnlySpan<Vector3> combinedVertices = combined.Vertices.AsSpan(firstVertex, vertexCount);
		Vector3[] vertices = new Vector3[vertexCount];
		for (int i = 0; i < vertexCount; i++)
		{
			vertices[i] = combinedToLocal.TransformPoint(combinedVertices[i]);
		}

		Vector3[]? normals = null;
		if (combined.HasNormals)
		{
			normals = new Vector3[vertexCount];
			ReadOnlySpan<Vector3> combinedNormals = combined.Normals.AsSpan(firstVertex, vertexCount);
			for (int i = 0; i < vertexCount; i++)
			{
				normals[i] = localToCombined.TransformByTransposeNormalized(combinedNormals[i]);
			}
		}

		Vector4[]? tangents = null;
		if (combined.HasTangents)
		{
			tangents = new Vector4[vertexCount];
			ReadOnlySpan<Vector4> combinedTangents = combined.Tangents.AsSpan(firstVertex, vertexCount);
			for (int i = 0; i < vertexCount; i++)
			{
				Vector4 tangent = combinedTangents[i];
				Vector3 direction = combinedToLocal.TransformDirectionNormalized(tangent.AsVector3());
				tangents[i] = new Vector4(direction, tangent.W);
			}
		}

		ColorFloat[]? colors = combined.HasColors ? combined.Colors.AsSpan(firstVertex, vertexCount).ToArray() : null;
		Vector2[]? uv0 = Slice(combined.UV0, combined.HasUV0, firstVertex, vertexCount);
		Vector2[]? uv1 = Slice(combined.UV1, combined.HasUV1, firstVertex, vertexCount);
		// For renderers with realtime global illumination, UV2 holds their realtime lightmap UVs, which are not part of the original mesh.
		bool uv2WasReplaced = combined.HasUV2 && UsesRealtimeLightmap(instance.Renderer);
		Vector2[]? uv2 = uv2WasReplaced ? null : Slice(combined.UV2, combined.HasUV2, firstVertex, vertexCount);
		Vector2[]? uv3 = Slice(combined.UV3, combined.HasUV3, firstVertex, vertexCount);
		Vector2[]? uv4 = Slice(combined.UV4, combined.HasUV4, firstVertex, vertexCount);
		Vector2[]? uv5 = Slice(combined.UV5, combined.HasUV5, firstVertex, vertexCount);
		Vector2[]? uv6 = Slice(combined.UV6, combined.HasUV6, firstVertex, vertexCount);
		Vector2[]? uv7 = Slice(combined.UV7, combined.HasUV7, firstVertex, vertexCount);

		double lightmapUVScale = 1;
		if (uv1 is not null && TryGetLightmapScaleOffset(instance.Renderer, out Vector4 scaleOffset))
		{
			RemoveScaleOffset(uv1, scaleOffset);
			lightmapUVScale = 1.0 / Math.Min(Math.Abs(scaleOffset.X), Math.Abs(scaleOffset.Y));
		}

		// Meshes without lightmap UVs are lightmapped with UV0, and static batching then fills UV1 with a copy of UV0.
		// That copy did not exist in the original mesh.
		bool uv1WasCopyOfUV0 = uv1 is not null && uv0 is not null && AreSameUVs(uv1, uv0, lightmapUVScale);
		if (uv1WasCopyOfUV0)
		{
			uv1 = null;
		}

		uint[] indices = new uint[totalIndexCount];
		SubMeshData[] subMeshes = new SubMeshData[instance.SubMeshIndices.Length];
		int indexOffset = 0;
		for (int i = 0; i < instance.SubMeshIndices.Length; i++)
		{
			SubMeshData combinedSubMesh = combined.SubMeshes[instance.SubMeshIndices[i]];
			Span<uint> subMeshIndices = indices.AsSpan(indexOffset, combinedSubMesh.IndexCount);
			ReadOnlySpan<uint> source = combined.ProcessedIndexBuffer.AsSpan(combinedSubMesh.FirstIndex, combinedSubMesh.IndexCount);
			long offset = (long)combinedSubMesh.BaseVertex - firstVertex;
			for (int j = 0; j < source.Length; j++)
			{
				// TryGetVertexRange guarantees that the result is within [0, vertexCount).
				subMeshIndices[j] = (uint)(source[j] + offset);
			}
			if (mirrored && combinedSubMesh.Topology == MeshTopology.Triangles)
			{
				subMeshIndices.Reverse();
			}
			subMeshes[i] = CreateSubMesh(vertices, subMeshIndices, indexOffset, combinedSubMesh);
			indexOffset += combinedSubMesh.IndexCount;
		}

		MeshData data = new(vertices, normals, tangents, colors, uv0, uv1, uv2, uv3, uv4, uv5, uv6, uv7, null, null, indices, subMeshes);

		// The original version is the one that built the game, even if the assets are being converted to another version.
		if (mirrored && tangents is not null && ShouldNegateTangentHandedness(data, instance.Renderer.Collection.OriginalVersion))
		{
			for (int i = 0; i < tangents.Length; i++)
			{
				Vector4 tangent = tangents[i];
				tangents[i] = new Vector4(tangent.X, tangent.Y, tangent.Z, -tangent.W);
			}
		}

		double maxCombinedCoordinate = StaticMeshComparer.GetMaxCoordinate(combinedVertices);
		double localExtent = StaticMeshComparer.GetMaxCoordinate(vertices);
		double positionTolerance = (combinedToLocal.LinearNorm * maxCombinedCoordinate + localExtent) * FloatPrecision;

		// The product of the Frobenius norms is between 1 and 3 times the condition number, and exactly 3 for rotations and uniform scales.
		double directionErrorAmplification = Math.Max(1, localToCombined.LinearNorm * combinedToLocal.LinearNorm / 3);

		result = new ReconstructedMesh(data, positionTolerance, directionErrorAmplification, lightmapUVScale, uv1WasCopyOfUV0, uv2WasReplaced);
		return true;
	}

	/// <summary>
	/// Gets the matrix that static batching used to transform this renderer's local vertices into the combined mesh.
	/// </summary>
	public static AffineTransform GetLocalToCombinedTransform(IRenderer renderer, ITransform transform)
	{
		AffineTransform localToWorld = GetLocalToWorld(transform);
		ITransform? root = renderer.StaticBatchRoot_C25P;
		if (root is not null && GetLocalToWorld(root).TryInvert(out AffineTransform worldToRoot))
		{
			return worldToRoot * localToWorld;
		}
		return localToWorld;
	}

	public static AffineTransform GetLocalToWorld(ITransform transform)
	{
		AffineTransform result = ToAffineTransform(transform);
		// The depth limit protects against cyclic hierarchies in malformed files.
		int depth = 0;
		for (ITransform? parent = transform.Father_C4P; parent is not null && depth < 1000; parent = parent.Father_C4P, depth++)
		{
			result = ToAffineTransform(parent) * result;
		}
		return result;
	}

	private static AffineTransform ToAffineTransform(ITransform transform)
	{
		return AffineTransform.FromTrs(
			transform.LocalPosition_C4.CastToStruct(),
			transform.LocalRotation_C4.CastToStruct(),
			transform.LocalScale_C4.CastToStruct());
	}

	/// <summary>
	/// Determines the range of combined mesh vertices that belong to a renderer.
	/// </summary>
	private static bool TryGetVertexRange(
		int[] subMeshIndices,
		MeshData combined,
		out int firstVertex,
		out int vertexCount,
		out int totalIndexCount,
		[NotNullWhen(false)] out string? failureReason)
	{
		firstVertex = 0;
		vertexCount = 0;
		totalIndexCount = 0;

		long min = long.MaxValue;
		long max = long.MinValue;
		foreach (int subMeshIndex in subMeshIndices)
		{
			if (subMeshIndex < 0 || subMeshIndex >= combined.SubMeshes.Length)
			{
				failureReason = $"submesh {subMeshIndex} does not exist in the combined mesh, which has {combined.SubMeshes.Length} submeshes";
				return false;
			}

			SubMeshData subMesh = combined.SubMeshes[subMeshIndex];
			if (subMesh.FirstIndex < 0 || subMesh.IndexCount < 0 || (long)subMesh.FirstIndex + subMesh.IndexCount > combined.ProcessedIndexBuffer.Length)
			{
				failureReason = $"submesh {subMeshIndex} references indices outside of the index buffer";
				return false;
			}

			if ((subMesh.Topology == MeshTopology.Triangles && subMesh.IndexCount % 3 != 0) || (subMesh.Topology == MeshTopology.Quads && subMesh.IndexCount % 4 != 0))
			{
				failureReason = $"submesh {subMeshIndex} has {subMesh.IndexCount} indices, which do not form whole {subMesh.Topology}";
				return false;
			}

			ReadOnlySpan<uint> indices = combined.ProcessedIndexBuffer.AsSpan(subMesh.FirstIndex, subMesh.IndexCount);
			foreach (uint index in indices)
			{
				long vertex = (long)index + subMesh.BaseVertex;
				if (vertex < min)
				{
					min = vertex;
				}
				if (vertex > max)
				{
					max = vertex;
				}
			}
			totalIndexCount += subMesh.IndexCount;
		}

		if (totalIndexCount == 0)
		{
			failureReason = "its submeshes in the combined mesh are empty";
			return false;
		}

		if (max >= combined.Vertices.Length)
		{
			failureReason = "its submeshes reference vertices outside of the combined mesh";
			return false;
		}

		firstVertex = (int)min;
		vertexCount = (int)(max - min + 1);
		failureReason = null;
		return true;
	}

	private static Vector2[]? Slice(Vector2[]? array, bool present, int start, int length)
	{
		return present ? array.AsSpan(start, length).ToArray() : null;
	}

	/// <summary>
	/// Whether the renderer has realtime global illumination, in which case static batching gave it its own UV2.
	/// </summary>
	private static bool UsesRealtimeLightmap(IRenderer renderer)
	{
		// 0xFFFF means no lightmap, and 0xFFFE is a placeholder for renderers without one.
		return renderer.Has_LightmapIndexDynamic_C25() && renderer.LightmapIndexDynamic_C25 < 0xFFFE;
	}

	/// <summary>
	/// Gets the lightmap scale and offset that static batching baked into the lightmap UVs.
	/// </summary>
	/// <returns>False if the value is the identity or cannot be inverted.</returns>
	private static bool TryGetLightmapScaleOffset(IRenderer renderer, out Vector4 scaleOffset)
	{
		scaleOffset = renderer.LightmapTilingOffset_C25.CastToStruct();
		bool isIdentity = scaleOffset == new Vector4(1, 1, 0, 0);
		bool isInvertible = float.IsFinite(scaleOffset.X) && float.IsFinite(scaleOffset.Y)
			&& float.IsFinite(scaleOffset.Z) && float.IsFinite(scaleOffset.W)
			&& Math.Abs(scaleOffset.X) > 1e-12f && Math.Abs(scaleOffset.Y) > 1e-12f;
		return !isIdentity && isInvertible;
	}

	/// <summary>
	/// Determines whether recovered lightmap UVs are only a copy of UV0, allowing for the rounding error of the scale and offset.
	/// </summary>
	private static bool AreSameUVs(Vector2[] lightmapUVs, Vector2[] uvs, double lightmapUVScale)
	{
		for (int i = 0; i < lightmapUVs.Length; i++)
		{
			Vector2 a = lightmapUVs[i];
			Vector2 b = uvs[i];
			double magnitude = Math.Max(1, Math.Max(Math.Abs(b.X), Math.Abs(b.Y)));
			double tolerance = 1e-5 * magnitude * lightmapUVScale;
			if (Math.Abs(a.X - b.X) > tolerance || Math.Abs(a.Y - b.Y) > tolerance)
			{
				return false;
			}
		}
		return true;
	}

	private static void RemoveScaleOffset(Vector2[] uvs, Vector4 scaleOffset)
	{
		double scaleX = scaleOffset.X;
		double scaleY = scaleOffset.Y;
		double offsetX = scaleOffset.Z;
		double offsetY = scaleOffset.W;
		for (int i = 0; i < uvs.Length; i++)
		{
			Vector2 uv = uvs[i];
			uvs[i] = new Vector2((float)((uv.X - offsetX) / scaleX), (float)((uv.Y - offsetY) / scaleY));
		}
	}

	private static SubMeshData CreateSubMesh(Vector3[] vertices, ReadOnlySpan<uint> indices, int firstIndex, SubMeshData combinedSubMesh)
	{
		uint min = uint.MaxValue;
		uint max = 0;
		Vector3 boundsMin = new(float.PositiveInfinity);
		Vector3 boundsMax = new(float.NegativeInfinity);
		foreach (uint index in indices)
		{
			min = Math.Min(min, index);
			max = Math.Max(max, index);
			Vector3 vertex = vertices[index];
			boundsMin = Vector3.Min(boundsMin, vertex);
			boundsMax = Vector3.Max(boundsMax, vertex);
		}

		int firstVertex;
		int vertexCount;
		Bounds bounds;
		if (indices.Length == 0)
		{
			firstVertex = 0;
			vertexCount = 0;
			bounds = default;
		}
		else
		{
			firstVertex = (int)min;
			vertexCount = (int)(max - min + 1);
			bounds = new Bounds((boundsMin + boundsMax) * 0.5f, (boundsMax - boundsMin) * 0.5f);
		}

		int triangleCount = combinedSubMesh.Topology == MeshTopology.Triangles ? indices.Length / 3 : combinedSubMesh.TriangleCount;

		return new SubMeshData(0, firstIndex, firstVertex, indices.Length, triangleCount, vertexCount, combinedSubMesh.Topology, bounds);
	}

	/// <summary>
	/// Determines whether static batching negated the tangent handedness of a mirrored instance.
	/// </summary>
	/// <remarks>
	/// Unity 2021.3 keeps the handedness of mirrored instances, while 2022.3 and Unity 6 negate it.
	/// Builds from 2022.1 and 2022.2 were not measured, so for 2022 versions the handedness is first compared with the one
	/// implied by the UV0 layout of the recovered local geometry, which is how tangents are normally generated.
	/// </remarks>
	internal static bool ShouldNegateTangentHandedness(MeshData data, UnityVersion version)
	{
		if (version.LessThan(2022))
		{
			return false;
		}
		if (version.GreaterThanOrEquals(2023))
		{
			return true;
		}

		if (data.HasNormals && data.HasTangents && data.HasUV0)
		{
			(int agree, int disagree) = CountTangentHandednessAgreement(data);
			if (agree + disagree >= 3)
			{
				if (disagree >= 3 * agree)
				{
					return true;
				}
				if (agree >= 3 * disagree)
				{
					return false;
				}
			}
		}
		return true;
	}

	/// <summary>
	/// Counts the vertices whose tangent handedness agrees or disagrees with the handedness implied by UV0.
	/// </summary>
	internal static (int Agree, int Disagree) CountTangentHandednessAgreement(MeshData data)
	{
		if (!data.HasNormals || !data.HasTangents || !data.HasUV0)
		{
			return (0, 0);
		}

		Vector3[] vertices = data.Vertices;
		Vector2[] uvs = data.UV0;
		Vector3[] bitangents = new Vector3[vertices.Length];
		foreach (SubMeshData subMesh in data.SubMeshes)
		{
			if (subMesh.Topology != MeshTopology.Triangles)
			{
				continue;
			}

			ReadOnlySpan<uint> indices = data.ProcessedIndexBuffer.AsSpan(subMesh.FirstIndex, subMesh.IndexCount);
			for (int i = 0; i + 2 < indices.Length; i += 3)
			{
				long i0 = (long)indices[i] + subMesh.BaseVertex;
				long i1 = (long)indices[i + 1] + subMesh.BaseVertex;
				long i2 = (long)indices[i + 2] + subMesh.BaseVertex;
				if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length)
				{
					continue;
				}

				Vector3 edge1 = vertices[i1] - vertices[i0];
				Vector3 edge2 = vertices[i2] - vertices[i0];
				Vector2 deltaUV1 = uvs[i1] - uvs[i0];
				Vector2 deltaUV2 = uvs[i2] - uvs[i0];
				float determinant = deltaUV1.X * deltaUV2.Y - deltaUV2.X * deltaUV1.Y;
				if (!float.IsNormal(determinant))
				{
					continue;
				}

				// The direction in which V increases on this triangle
				Vector3 bitangent = (edge2 * deltaUV1.X - edge1 * deltaUV2.X) / determinant;
				if (!float.IsFinite(bitangent.X) || !float.IsFinite(bitangent.Y) || !float.IsFinite(bitangent.Z))
				{
					continue;
				}

				bitangents[i0] += bitangent;
				bitangents[i1] += bitangent;
				bitangents[i2] += bitangent;
			}
		}

		int agree = 0;
		int disagree = 0;
		for (int i = 0; i < vertices.Length; i++)
		{
			Vector4 tangent = data.Tangents[i];
			float dot = Vector3.Dot(Vector3.Cross(data.Normals[i], tangent.AsVector3()), bitangents[i]);
			if (!float.IsNormal(dot) || tangent.W == 0)
			{
				continue;
			}

			if (dot > 0 == tangent.W > 0)
			{
				agree++;
			}
			else
			{
				disagree++;
			}
		}
		return (agree, disagree);
	}
}
