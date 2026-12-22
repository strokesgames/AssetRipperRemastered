using AssetRipper.Export.Modules.Models.Characters;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Meshes with several materials and blend shapes that move only some of them.
/// </summary>
internal class MorphTargetCountsTests
{
	[Test]
	public async Task EveryPrimitiveHasEveryBlendShape()
	{
		MeshBuilder<VertexPosition> mesh = new("Face");
		IPrimitiveBuilder skin = AddTriangle(mesh, "Skin", 0);
		AddTriangle(mesh, "Hair", 5);
		skin.SetVertexDelta(0, 0, new VertexGeometryDelta(new Vector3(0, 0, 0.5f), Vector3.Zero, Vector3.Zero), default);
		int[] before = Write(mesh).Select(primitive => primitive.MorphTargetsCount).ToArray();

		bool hasTargets = MorphTargetCounts.TryEqualize(mesh, 3);

		MeshPrimitive[] primitives = Write(mesh);
		using (Assert.Multiple())
		{
			await Assert.That(hasTargets).IsTrue();
			await Assert.That(string.Join(' ', before)).IsEqualTo("1 0").Because("this is what glTF forbids");
			await Assert.That(string.Join(' ', primitives.Select(primitive => primitive.MorphTargetsCount))).IsEqualTo("3 3");
			await Assert.That(GetDeltas(primitives[0], 0)).IsEqualTo("0.5 0 0").Because("the delta of the first vertex stays");
			await Assert.That(GetDeltas(primitives[0], 2)).IsEqualTo("0 0 0");
			await Assert.That(GetDeltas(primitives[1], 0)).IsEqualTo("0 0 0");
		}
	}

	[Test]
	public async Task BlendShapesThatMoveNothingAreNotWritten()
	{
		MeshBuilder<VertexPosition> mesh = new("Face");
		IPrimitiveBuilder skin = AddTriangle(mesh, "Skin", 1000);
		// Too small to change a number as large as 1000.
		skin.SetVertexDelta(0, 0, new VertexGeometryDelta(new Vector3(0.000001f, 0, 0), Vector3.Zero, Vector3.Zero), default);

		bool hasTargets = MorphTargetCounts.TryEqualize(mesh, 2);

		using (Assert.Multiple())
		{
			await Assert.That(hasTargets).IsFalse();
			await Assert.That(Write(mesh).Single().MorphTargetsCount).IsEqualTo(0);
		}
	}

	private static IPrimitiveBuilder AddTriangle(MeshBuilder<VertexPosition> mesh, string material, float x)
	{
		PrimitiveBuilder<MaterialBuilder, VertexPosition, VertexEmpty, VertexEmpty> primitive = mesh.UsePrimitive(new MaterialBuilder(material));
		primitive.AddTriangle(new VertexPosition(x, 0, 0), new VertexPosition(x + 1, 0, 0), new VertexPosition(x, 1, 0));
		return primitive;
	}

	private static MeshPrimitive[] Write(MeshBuilder<VertexPosition> mesh)
	{
		SceneBuilder scene = new();
		NodeBuilder node = new("Node");
		scene.AddRigidMesh(mesh, node);
		return KeyedTrackTests.WriteAndRead(scene).LogicalMeshes.Single().Primitives.ToArray();
	}

	private static string GetDeltas(MeshPrimitive primitive, int target)
	{
		return string.Join(' ', primitive.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array().Select(delta => delta.Z));
	}
}
