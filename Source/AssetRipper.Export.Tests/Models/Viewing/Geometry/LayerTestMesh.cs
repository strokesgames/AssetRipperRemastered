using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using System.Numerics;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// Meshes with four numbers in their first texture coordinate. The third one is the layer of a texture array.
/// </summary>
internal static class LayerTestMesh
{
	/// <summary>
	/// The channel of the first texture coordinate in the versions since 2018.
	/// </summary>
	private const int Channel = 4;

	private const int StreamAlign = 16;

	/// <summary>
	/// Makes a mesh of single triangles, one behind the other: the first one is at z = 0, the next one at z = 1.
	/// </summary>
	/// <param name="game">The game.</param>
	/// <param name="layers">The number of the layer for each triangle.</param>
	public static IMesh CreateLayeredMesh(this ModelTestGame game, params float[] layers)
	{
		return game.CreateLayeredMesh([layers.Length], layers);
	}

	/// <summary>
	/// The same with several submeshes.
	/// </summary>
	/// <param name="game">The game.</param>
	/// <param name="counts">The number of triangles for each submesh.</param>
	/// <param name="layers">The number of the layer for each triangle.</param>
	public static IMesh CreateLayeredMesh(this ModelTestGame game, int[] counts, float[] layers)
	{
		MeshData data = ModelTestGame.CreateTriangles(layers.SelectMany(static (_, i) => (Vector3[])[new(0, 0, i), new(0, 1, i), new(1, 0, i)]).ToArray());
		List<SubMeshData> subMeshes = [];
		int first = 0;
		foreach (int count in counts)
		{
			subMeshes.Add(data.SubMeshes[0] with { FirstIndex = first, IndexCount = 3 * count });
			first += 3 * count;
		}
		IMesh mesh = game.CreateMesh("Atlas", data with { SubMeshes = subMeshes.ToArray() });
		mesh.SetFirstCoordinate(layers.SelectMany(static layer => (Vector4[])[new(0, 0, layer, 1), new(0, 1, layer, 1), new(1, 0, layer, 1)]).ToArray());
		return mesh;
	}

	/// <summary>
	/// Gives the mesh other triangles, also ones that do not fit its vertices.
	/// </summary>
	public static void SetIndices(this IMesh mesh, params uint[] indices)
	{
		mesh.IndexBuffer = MemoryMarshal.AsBytes<uint>(indices).ToArray();
	}

	/// <summary>
	/// Puts numbers for each vertex behind the ones that the mesh has.
	/// </summary>
	public static void SetFirstCoordinate(this IMesh mesh, Vector4[] values)
	{
		ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes<Vector4>(values);
		ChannelInfo channel = mesh.VertexData.Channels![Channel];
		if (channel.Dimension == 4)
		{
			bytes.CopyTo(mesh.VertexData.Data.AsSpan(mesh.VertexData.Data.Length - bytes.Length));
			return;
		}
		mesh.VertexData.Data = [.. mesh.VertexData.Data, .. new byte[(StreamAlign - mesh.VertexData.Data.Length % StreamAlign) % StreamAlign], .. bytes];
		channel.Stream = (byte)(mesh.VertexData.Channels.Where(static other => other.Dimension > 0).Max(static other => other.Stream) + 1);
		channel.Offset = 0;
		channel.Format = (byte)MeshHelper.ToChannelFormat(MeshHelper.VertexFormat.kVertexFormatFloat, mesh.Collection.Version);
		channel.Dimension = 4;
	}
}
