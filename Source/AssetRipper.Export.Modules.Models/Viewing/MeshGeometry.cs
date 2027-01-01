using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.CompressedMesh;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Int32;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Single;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// A mesh of the game in its own space.
/// </summary>
/// <param name="Mesh">The mesh.</param>
public sealed record class MeshGeometry(IMesh Mesh) : GeometrySource
{
	/// <summary>
	/// A position, a normal, two texture coordinates and a color. Most meshes do not have all of them.
	/// </summary>
	private const int BytesPerVertex = 36;

	/// <summary>
	/// The most values of one kind that a vertex can have in a compressed mesh: eight texture coordinates with four numbers each.
	/// </summary>
	private const int MaxValuesPerVertex = 32;

	/// <inheritdoc/>
	public override string Name => Mesh.Name;

	/// <inheritdoc/>
	public override long EstimatedSize => EstimateSize(Mesh);

	/// <inheritdoc/>
	public override (Vector3 Center, Vector3 Extent) EstimatedBounds => (Mesh.LocalAABB.Center.CastToStruct(), Mesh.LocalAABB.Extent.CastToStruct());

	/// <inheritdoc/>
	public override bool TryRead(out MeshData data)
	{
		return TryRead(Mesh, out data);
	}

	/// <summary>
	/// Reads a mesh that an export can change at the same time.
	/// </summary>
	/// <remarks>
	/// While an export writes a mesh, it puts the streamed data into the mesh and takes it out again. It holds the same lock.
	/// </remarks>
	internal static bool TryRead(IMesh mesh, out MeshData data)
	{
		lock (mesh)
		{
			ThrowIfCut(mesh);
			return MeshData.TryMakeFromMesh(mesh, out data);
		}
	}

	/// <summary>
	/// About how many bytes a mesh has in Geometry.bin.
	/// </summary>
	internal static long EstimateSize(IMesh mesh)
	{
		long vertices = Math.Max(mesh.VertexData.VertexCount, mesh.CompressedMesh.Vertices.NumItems / 3);
		long indices = mesh.SubMeshes.Sum(static subMesh => (long)subMesh.IndexCount);
		return vertices * BytesPerVertex + indices * (vertices > ushort.MaxValue ? sizeof(uint) : sizeof(ushort));
	}

	/// <summary>
	/// Compares all numbers of values with the size of the data, before somebody takes memory for them.
	/// </summary>
	/// <remarks>
	/// Reading a mesh checks each number as well, but it does not know how many vertices there are. Without this, a small file could ask
	/// for 16 million values that need no bits in every field.
	/// </remarks>
	internal static void ThrowIfCut(IMesh mesh)
	{
		long size = mesh.VertexData.Data.Length > 0 || !mesh.Has_StreamData() ? mesh.VertexData.Data.Length : mesh.StreamData.Size;
		ICompressedMesh compressed = mesh.CompressedMesh;
		// Every vertex has more than one byte. Without any data there is nothing to read, and a compressed mesh is like that.
		if (size > 0 && mesh.VertexData.VertexCount > size || !Fits(compressed))
		{
			throw new InvalidDataException("The file has less data than the mesh needs.");
		}
	}

	private static bool Fits(ICompressedMesh mesh)
	{
		// Values that are all the same need no bits, so for them only the number of vertices can say how many there are.
		long limit = mesh.Vertices.NumItems / 3 * (long)MaxValuesPerVertex;
		return Fits(mesh.Vertices, 0)
			&& Fits(mesh.Triangles, 0)
			&& Fits(mesh.UV, limit)
			&& Fits(mesh.Normals, limit)
			&& Fits(mesh.Tangents, limit)
			&& Fits(mesh.Weights, limit)
			&& Fits(mesh.NormalSigns, limit)
			&& Fits(mesh.TangentSigns, limit)
			&& Fits(mesh.BoneIndices, limit)
			&& (!mesh.Has_FloatColors() || Fits(mesh.FloatColors, limit))
			&& (!mesh.Has_Colors() || Fits(mesh.Colors, limit))
			&& (!mesh.Has_BindPoses() || Fits(mesh.BindPoses, limit));
	}

	private static bool Fits(PackedBitVector_Single vector, long limit)
	{
		return StatedCount.IsPacked(vector.NumItems, vector.BitSize, vector.Data, limit);
	}

	private static bool Fits(PackedBitVector_Int32 vector, long limit)
	{
		return StatedCount.IsPacked(vector.NumItems, vector.BitSize, vector.Data, limit);
	}
}
