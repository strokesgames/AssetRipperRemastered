using AssetRipper.Export.Modules.Models.Characters;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Sampled tracks on the nodes and meshes of a file.
/// </summary>
internal class ModelTracksTests
{
	[Test]
	public async Task TracksAreConvertedLikeTheNodes()
	{
		NodeBuilder node = new("Node");
		ModelTracks.SetPosition(node, "Clip", KeyedTrack<Vector3>.Constant(new Vector3(1, 2, 3)));
		ModelTracks.SetRotation(node, "Clip", KeyedTrack<Quaternion>.Constant(new Quaternion(0.1f, 0.5f, 0.7f, 0.5f)));
		ModelTracks.SetScale(node, "Clip", KeyedTrack<Vector3>.Constant(new Vector3(4, 5, 6)));

		ModelRoot model = KeyedTrackTests.WriteAndRead(node);

		SharpGLTF.Schema2.Animation animation = model.LogicalAnimations.Single();
		Node written = model.LogicalNodes.Single();
		using (Assert.Multiple())
		{
			await Assert.That(animation.FindTranslationChannel(written).GetTranslationSampler().GetLinearKeys().Single().Value).IsEqualTo(new Vector3(-1, 2, 3));
			await Assert.That(animation.FindRotationChannel(written).GetRotationSampler().GetLinearKeys().Single().Value).IsEqualTo(new Quaternion(0.1f, -0.5f, -0.7f, 0.5f));
			await Assert.That(animation.FindScaleChannel(written).GetScaleSampler().GetLinearKeys().Single().Value).IsEqualTo(new Vector3(4, 5, 6));
		}
	}

	[Test]
	public async Task BlendShapeTracksNeedAWeightForEveryTarget()
	{
		SceneBuilder scene = new();
		NodeBuilder node = new("Node");
		scene.AddNode(node);
		MeshBuilder<VertexPosition> mesh = new("Face");
		PrimitiveBuilder<MaterialBuilder, VertexPosition, VertexEmpty, VertexEmpty> primitive = mesh.UsePrimitive(new MaterialBuilder("Skin"));
		primitive.AddTriangle(new VertexPosition(0, 0, 0), new VertexPosition(1, 0, 0), new VertexPosition(0, 1, 0));
		((IPrimitiveBuilder)primitive).SetVertexDelta(1, 0, new VertexGeometryDelta(Vector3.UnitZ, Vector3.Zero, Vector3.Zero), default);
		InstanceBuilder instance = scene.AddRigidMesh(mesh, node);
		KeyedTrack<ArraySegment<float>> track = new([0, 1], [new float[] { 0.25f, 0 }, new float[] { 0, 1 }]);

		await Assert.That(() => ModelTracks.SetBlendShapes(instance, "Clip", track)).Throws<ArgumentException>().Because("the default weights are missing");

		instance.Content.UseMorphing().SetValue(0.5f, 0.75f);
		ModelTracks.SetBlendShapes(instance, "Clip", track);
		ModelRoot model = KeyedTrackTests.WriteAndRead(scene);

		(float Key, float[] Value)[] keys = model.LogicalAnimations.Single().Channels.Single().GetMorphSampler().GetLinearKeys().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', model.LogicalMeshes.Single().MorphWeights)).IsEqualTo("0.5 0.75");
			await Assert.That(string.Join(' ', keys.Select(key => $"{key.Key}: {string.Join(' ', key.Value)}"))).IsEqualTo("0: 0.25 0 1: 0 1");
		}
	}
}
