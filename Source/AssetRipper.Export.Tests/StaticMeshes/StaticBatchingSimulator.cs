using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Numerics;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.StaticMeshes;

/// <summary>
/// Builds scenes the way Unity's build-time static batching leaves them, so the processor can be tested end to end.
/// </summary>
/// <remarks>
/// The behavior reproduced here was measured on builds from Unity 2021.3, 2022.3 and 6000.2:
/// <list type="bullet">
/// <item>Vertices are transformed into world space (or into the batch root's space).</item>
/// <item>Each submesh's index list is reversed for mirroring transforms.</item>
/// <item>Unity 2022 and later negate the tangent handedness of mirrored instances.</item>
/// <item>The renderer's lightmap scale and offset are baked into UV1.</item>
/// <item>UV2 of renderers with realtime global illumination is replaced by their realtime lightmap UVs.</item>
/// <item>Additional vertex streams are merged, and meshes without vertex colors get white ones when other meshes in the batch have colors.</item>
/// <item>Only the first <c>materialCount</c> submeshes are included.</item>
/// </list>
/// </remarks>
internal sealed class StaticBatchingSimulator
{
	private readonly List<PendingInstance> pending = [];

	public StaticBatchingSimulator(UnityVersion version)
	{
		Collection = AssetCreator.CreateCollection(version);
		GameData = new GameData((GameBundle)Collection.Bundle, Collection.Version, new BaseManager(_ => { }), null);
	}

	public ProcessedAssetCollection Collection { get; }

	public GameData GameData { get; }

	/// <summary>
	/// Whether mirrored instances get their tangent handedness negated, like Unity 2022 and later.
	/// </summary>
	public bool NegateMirroredTangents { get; init; } = true;

	public ITransform CreateTransform(string name, Vector3 position, Quaternion rotation, Vector3 scale, ITransform? parent = null)
	{
		IGameObject gameObject = Collection.CreateGameObject();
		gameObject.Name = name;
		ITransform transform = Collection.CreateTransform();
		transform.LocalPosition_C4.CopyValues(position);
		transform.LocalRotation_C4.CopyValues(rotation);
		transform.LocalScale_C4.CopyValues(scale);
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		if (parent is not null)
		{
			transform.Father_C4P = parent;
			parent.Children_C4P.Add(transform);
		}
		return transform;
	}

	/// <summary>
	/// Adds a static GameObject that will be merged by the next call to <see cref="Batch"/>.
	/// </summary>
	public BatchedObject AddInstance(
		string name,
		MeshData originalMesh,
		Vector3 position,
		Quaternion rotation,
		Vector3 scale,
		ITransform? parent = null,
		int? materialCount = null,
		Vector4? lightmapScaleOffset = null,
		bool realtimeLightmap = false,
		ColorFloat[]? additionalVertexColors = null)
	{
		ITransform transform = CreateTransform(name, position, rotation, scale, parent);
		IGameObject gameObject = transform.GameObject_C4P!;

		IMeshFilter meshFilter = Collection.CreateMeshFilter();
		meshFilter.GameObjectP = gameObject;
		gameObject.AddComponent(ClassIDType.MeshFilter, meshFilter);

		IMeshRenderer renderer = Collection.CreateMeshRenderer();
		renderer.GameObject_C25P = gameObject;
		if (lightmapScaleOffset.HasValue)
		{
			renderer.LightmapTilingOffset_C25.CopyValues(lightmapScaleOffset.Value);
		}
		else
		{
			renderer.LightmapTilingOffset_C25.CopyValues(new Vector4(1, 1, 0, 0));
		}
		ushort lightmapIndex = lightmapScaleOffset.HasValue ? (ushort)0 : ushort.MaxValue;
		if (renderer.Has_LightmapIndex_C25_UInt16())
		{
			renderer.LightmapIndex_C25_UInt16 = lightmapIndex;
		}
		else
		{
			renderer.LightmapIndex_C25_Byte = (byte)Math.Min(lightmapIndex, byte.MaxValue);
		}
		if (renderer.Has_LightmapIndexDynamic_C25())
		{
			renderer.LightmapIndexDynamic_C25 = realtimeLightmap ? (ushort)0 : ushort.MaxValue;
		}
		gameObject.AddComponent(ClassIDType.MeshRenderer, renderer);

		BatchedObject batchedObject = new(gameObject, transform, meshFilter, renderer, originalMesh);
		pending.Add(new PendingInstance(batchedObject, materialCount ?? originalMesh.SubMeshes.Length, lightmapScaleOffset ?? new Vector4(1, 1, 0, 0), realtimeLightmap, additionalVertexColors));
		return batchedObject;
	}

	/// <summary>
	/// Merges all pending instances into one combined mesh.
	/// </summary>
	/// <param name="batchRoot">The static batch root, or null for build time batching.</param>
	public IMesh Batch(string name = "Combined Mesh (root: scene)", ITransform? batchRoot = null)
	{
		List<Vector3> vertices = [];
		List<Vector3> normals = [];
		List<Vector4> tangents = [];
		List<Vector2> uv0 = [];
		List<Vector2> uv1 = [];
		List<Vector2> uv2 = [];
		List<ColorFloat> colors = [];
		List<uint> indices = [];
		List<SubMeshData> subMeshes = [];
		Matrix4x4 rootInverse = Matrix4x4.Identity;
		if (batchRoot is not null)
		{
			Matrix4x4.Invert(GetLocalToWorld(batchRoot), out rootInverse);
		}

		bool hasUV2 = pending.Any(p => p.Object.OriginalMesh.HasUV2 || p.RealtimeLightmap);
		bool hasColors = pending.Any(p => p.Object.OriginalMesh.HasColors || p.AdditionalVertexColors is not null);
		for (int instanceIndex = 0; instanceIndex < pending.Count; instanceIndex++)
		{
			(BatchedObject batchedObject, int materialCount, Vector4 scaleOffset, bool realtimeLightmap, ColorFloat[]? additionalVertexColors) = pending[instanceIndex];
			MeshData mesh = batchedObject.OriginalMesh;
			Matrix4x4 matrix = GetLocalToWorld(batchedObject.Transform) * rootInverse;
			Matrix4x4.Invert(matrix, out Matrix4x4 inverse);
			Matrix4x4 normalMatrix = Matrix4x4.Transpose(inverse);
			bool mirrored = matrix.GetDeterminant() < 0;
			uint vertexOffset = (uint)vertices.Count;

			for (int i = 0; i < mesh.Vertices.Length; i++)
			{
				vertices.Add(Vector3.Transform(mesh.Vertices[i], matrix));
				normals.Add(Vector3.Normalize(Vector3.TransformNormal(mesh.Normals![i], normalMatrix)));
				Vector4 tangent = mesh.Tangents![i];
				Vector3 direction = Vector3.Normalize(Vector3.TransformNormal(tangent.AsVector3(), matrix));
				float w = mirrored && NegateMirroredTangents ? -tangent.W : tangent.W;
				tangents.Add(new Vector4(direction, w));
				if (mesh.HasUV0)
				{
					uv0.Add(mesh.UV0[i]);
				}
				// Meshes without lightmap UVs are lightmapped with UV0, which Unity copies into UV1.
				Vector2 lightmapUV = mesh.HasUV1 ? mesh.UV1[i] : mesh.UV0![i];
				uv1.Add(new Vector2(lightmapUV.X * scaleOffset.X + scaleOffset.Z, lightmapUV.Y * scaleOffset.Y + scaleOffset.W));
				if (hasUV2)
				{
					// Realtime lightmap UVs are generated per renderer, so they differ between instances of a mesh.
					uv2.Add(realtimeLightmap
						? new Vector2(lightmapUV.Y * 0.3f + 0.1f * instanceIndex, lightmapUV.X * lightmapUV.X * 0.2f)
						: mesh.HasUV2 ? mesh.UV2[i] : default);
				}
				if (hasColors)
				{
					colors.Add(additionalVertexColors?[i] ?? (mesh.HasColors ? mesh.Colors[i] : new ColorFloat(1, 1, 1, 1)));
				}
			}

			int firstSubMesh = subMeshes.Count;
			int count = Math.Min(materialCount, mesh.SubMeshes.Length);
			for (int s = 0; s < count; s++)
			{
				SubMeshData subMesh = mesh.SubMeshes[s];
				uint[] subMeshIndices = mesh.ProcessedIndexBuffer
					.AsSpan(subMesh.FirstIndex, subMesh.IndexCount)
					.ToArray()
					.Select(index => index + subMesh.BaseVertex + vertexOffset)
					.ToArray();
				if (mirrored)
				{
					System.Array.Reverse(subMeshIndices);
				}
				int firstIndex = indices.Count;
				indices.AddRange(subMeshIndices);
				uint min = subMeshIndices.Min();
				uint max = subMeshIndices.Max();
				Vector3[] used = subMeshIndices.Select(index => vertices[(int)index]).ToArray();
				subMeshes.Add(new SubMeshData(0, firstIndex, (int)min, subMeshIndices.Length, subMeshIndices.Length / 3, (int)(max - min + 1), MeshTopology.Triangles, Bounds.CalculateFromVertexArray(used)));
			}

			SetStaticBatchInfo(batchedObject.Renderer, firstSubMesh, count);
			batchedObject.Renderer.StaticBatchRoot_C25P = batchRoot;
		}

		MeshData combinedData = new(
			vertices.ToArray(),
			normals.ToArray(),
			tangents.ToArray(),
			hasColors ? colors.ToArray() : null,
			uv0.Count > 0 ? uv0.ToArray() : null,
			uv1.ToArray(),
			hasUV2 ? uv2.ToArray() : null,
			null, null, null, null, null,
			null,
			null,
			indices.ToArray(),
			subMeshes.ToArray());

		IMesh combinedMesh = Collection.CreateMesh();
		combinedMesh.Name = name;
		combinedMesh.FillWithCompressedMeshData(combinedData);
		foreach (PendingInstance instance in pending)
		{
			instance.Object.MeshFilter.MeshP = combinedMesh;
		}
		pending.Clear();
		return combinedMesh;
	}

	private static void SetStaticBatchInfo(IMeshRenderer renderer, int firstSubMesh, int count)
	{
		if (renderer.Has_StaticBatchInfo_C25())
		{
			renderer.StaticBatchInfo_C25.FirstSubMesh = (ushort)firstSubMesh;
			renderer.StaticBatchInfo_C25.SubMeshCount = (ushort)count;
		}
		else
		{
			for (int i = 0; i < count; i++)
			{
				renderer.SubsetIndices_C25.Add((uint)(firstSubMesh + i));
			}
		}
	}

	/// <summary>
	/// Unity's localToWorldMatrix, in System.Numerics row vector form.
	/// </summary>
	public static Matrix4x4 GetLocalToWorld(ITransform transform)
	{
		Matrix4x4 result = GetLocalMatrix(transform);
		for (ITransform? parent = transform.Father_C4P; parent is not null; parent = parent.Father_C4P)
		{
			result *= GetLocalMatrix(parent);
		}
		return result;
	}

	private static Matrix4x4 GetLocalMatrix(ITransform transform)
	{
		return Matrix4x4.CreateScale(transform.LocalScale_C4.CastToStruct())
			* Matrix4x4.CreateFromQuaternion(transform.LocalRotation_C4.CastToStruct())
			* Matrix4x4.CreateTranslation(transform.LocalPosition_C4.CastToStruct());
	}

	/// <summary>
	/// An asymmetric box with per-face vertices, normals, tangents consistent with UV0, and lightmap UVs.
	/// </summary>
	/// <param name="subMeshCount">1, 2 or 3. Faces are distributed over the submeshes.</param>
	/// <param name="size">Scales the box, so that different meshes can be created.</param>
	/// <param name="includeUV2">Adds a UV2 that differs from the other UVs.</param>
	public static MeshData CreateBoxMesh(int subMeshCount = 1, float size = 1, bool includeUV0 = true, bool includeUV1 = true, bool includeUV2 = false)
	{
		Vector3[] corners = new Vector3[8];
		for (int i = 0; i < 8; i++)
		{
			Vector3 corner = new((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.6f : 0.7f, (i & 4) == 0 ? -0.4f : 0.45f);
			if ((i & 2) != 0)
			{
				corner += new Vector3(0.2f, 0, 0.1f); // asymmetric top, so rotation and mirroring are observable
			}
			corners[i] = corner * size;
		}
		int[][] faces =
		[
			[1, 3, 7, 5],
			[4, 6, 2, 0],
			[2, 6, 7, 3],
			[4, 0, 1, 5],
			[5, 7, 6, 4],
			[0, 2, 3, 1],
		];

		List<Vector3> vertices = [];
		List<Vector2> uv0 = [];
		List<Vector2> uv1 = [];
		List<uint>[] subMeshIndices = Enumerable.Range(0, subMeshCount).Select(_ => new List<uint>()).ToArray();
		for (int f = 0; f < faces.Length; f++)
		{
			uint first = (uint)vertices.Count;
			foreach (int corner in faces[f])
			{
				vertices.Add(corners[corner]);
			}
			uv0.AddRange([new(0, 0), new(0, 1), new(1, 1), new(1, 0)]);
			Vector2 chart = new((f % 3) / 3f, (f / 3) / 2f);
			uv1.AddRange([chart + new Vector2(0.01f, 0.01f), chart + new Vector2(0.01f, 0.48f), chart + new Vector2(0.32f, 0.48f), chart + new Vector2(0.32f, 0.01f)]);
			subMeshIndices[f % subMeshCount].AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
		}

		uint[] indices = subMeshIndices.SelectMany(l => l).ToArray();
		SubMeshData[] subMeshes = new SubMeshData[subMeshCount];
		int offset = 0;
		for (int s = 0; s < subMeshCount; s++)
		{
			List<uint> list = subMeshIndices[s];
			Vector3[] used = list.Select(index => vertices[(int)index]).ToArray();
			subMeshes[s] = new SubMeshData(0, offset, (int)list.Min(), list.Count, list.Count / 3, (int)(list.Max() - list.Min() + 1), MeshTopology.Triangles, Bounds.CalculateFromVertexArray(used));
			offset += list.Count;
		}

		Vector3[] normals = new Vector3[vertices.Count];
		Vector3[] tangentDirections = new Vector3[vertices.Count];
		Vector3[] bitangentDirections = new Vector3[vertices.Count];
		for (int i = 0; i < indices.Length; i += 3)
		{
			int i0 = (int)indices[i], i1 = (int)indices[i + 1], i2 = (int)indices[i + 2];
			Vector3 e1 = vertices[i1] - vertices[i0];
			Vector3 e2 = vertices[i2] - vertices[i0];
			Vector3 faceNormal = Vector3.Cross(e1, e2);
			Vector2 d1 = uv0[i1] - uv0[i0];
			Vector2 d2 = uv0[i2] - uv0[i0];
			float r = 1 / (d1.X * d2.Y - d2.X * d1.Y);
			Vector3 sdir = (e1 * d2.Y - e2 * d1.Y) * r;
			Vector3 tdir = (e2 * d1.X - e1 * d2.X) * r;
			foreach (int index in (int[])[i0, i1, i2])
			{
				normals[index] += faceNormal;
				tangentDirections[index] += sdir;
				bitangentDirections[index] += tdir;
			}
		}

		Vector4[] tangents = new Vector4[vertices.Count];
		for (int i = 0; i < vertices.Count; i++)
		{
			Vector3 n = Vector3.Normalize(normals[i]);
			normals[i] = n;
			Vector3 t = Vector3.Normalize(tangentDirections[i] - n * Vector3.Dot(n, tangentDirections[i]));
			float w = Vector3.Dot(Vector3.Cross(n, t), bitangentDirections[i]) < 0 ? -1 : 1;
			tangents[i] = new Vector4(t, w);
		}

		return new MeshData(
			vertices.ToArray(),
			normals,
			tangents,
			null,
			includeUV0 ? uv0.ToArray() : null,
			includeUV1 ? uv1.ToArray() : null,
			includeUV2 ? uv1.Select(uv => new Vector2(1 - uv.Y, uv.X)).ToArray() : null,
			null, null, null, null, null,
			null,
			null,
			indices,
			subMeshes);
	}

	private readonly record struct PendingInstance(BatchedObject Object, int MaterialCount, Vector4 LightmapScaleOffset, bool RealtimeLightmap, ColorFloat[]? AdditionalVertexColors);
}

internal sealed record class BatchedObject(IGameObject GameObject, ITransform Transform, IMeshFilter MeshFilter, IMeshRenderer Renderer, MeshData OriginalMesh);
