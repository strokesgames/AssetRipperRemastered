using AssetRipper.Export.Modules.Models;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// Submeshes whose indices are relative to a base vertex.
/// </summary>
internal class GlbBaseVertexTests
{
	private static readonly Vector3[] Vertices =
	[
		new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0),
		new(5, 0, 0), new(5, 1, 0), new(6, 0, 0), new(6, 1, 0),
	];

	[Test]
	[Arguments(MeshTopology.Triangles, new uint[] { 0, 1, 2, 2, 1, 3 })]
	[Arguments(MeshTopology.TriangleStrip, new uint[] { 0, 1, 2, 3 })]
	[Arguments(MeshTopology.Quads, new uint[] { 0, 1, 3, 2 })]
	[Arguments(MeshTopology.Lines, new uint[] { 0, 1, 2, 3 })]
	[Arguments(MeshTopology.LineStrip, new uint[] { 0, 1, 3 })]
	[Arguments(MeshTopology.Points, new uint[] { 0, 3 })]
	public async Task IndicesAreRelativeToTheBaseVertex(MeshTopology topology, uint[] indices)
	{
		uint[] absoluteIndices = indices.Select(index => index + 4).ToArray();
		string expected = Describe(CreateMesh(topology, absoluteIndices, 0));
		string withoutOffset = Describe(CreateMesh(topology, indices, 0));

		using (Assert.Multiple())
		{
			await Assert.That(Describe(CreateMesh(topology, indices, 4))).IsEqualTo(expected);
			await Assert.That(expected).IsNotEqualTo(withoutOffset).Because("the two halves of the mesh have different positions");
		}
	}

	private static IMesh CreateMesh(MeshTopology topology, uint[] indices, uint baseVertex)
	{
		SubMeshData subMesh = new(baseVertex, 0, 4, indices.Length, 0, 4, topology, default);
		MeshData data = new(Vertices, null, null, null, null, null, null, null, null, null, null, null, null, null, indices, [subMesh]);
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateMesh();
		mesh.FillWithCompressedMeshData(data);
		return mesh;
	}

	/// <summary>
	/// Lists the positions of the exported primitives in index order.
	/// </summary>
	private static string Describe(IMesh mesh)
	{
		ModelRoot model = GlbMeshBuilder.Build(mesh).ToGltf2();
		return string.Join(' ', model.LogicalMeshes
			.SelectMany(logicalMesh => logicalMesh.Primitives)
			.SelectMany(GetPositions)
			.Select(position => $"({position.X},{position.Y})"));
	}

	private static IEnumerable<Vector3> GetPositions(MeshPrimitive primitive)
	{
		IList<Vector3> positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
		return primitive.GetIndices() is { } indices ? indices.Select(index => positions[(int)index]) : positions;
	}
}
