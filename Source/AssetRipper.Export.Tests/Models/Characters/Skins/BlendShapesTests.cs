using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Numerics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.MeshBlendShape;
using AssetRipper.SourceGenerated.Subclasses.MeshBlendShapeVertex;
using SharpGLTF.Materials;
using SharpGLTF.Schema2;
using System.Numerics;
using Mesh = SharpGLTF.Schema2.Mesh;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// The blend shapes of skinned meshes in GLB files.
/// </summary>
internal class BlendShapesTests
{
	private static readonly Vector3 Up = new(0, 1, 0);
	private static readonly Vector3 Right = new(1, 0, 0);

	[Test]
	public async Task EveryFrameBecomesATargetWithItsNameAndWeight()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateSkinned());
		mesh.AddBlendShape("Smile", (0, Up));
		mesh.AddBlendShape("Stretch", (40, [(1, Up)]), (100, [(1, Up * 3), (2, Right)]));
		ISkinnedMeshRenderer renderer = AddCharacter(game, mesh, out ITransform root);
		renderer.BlendShapeWeights!.AddRange([50, 70]);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		Mesh written = file.Content.LogicalMeshes.Single();
		MeshPrimitive primitive = written.Primitives.Single();
		using (Assert.Multiple())
		{
			await Assert.That(written.Extras!["targetNames"]!.ToJsonString()).IsEqualTo("""["Smile","Stretch (40)","Stretch"]""");
			await Assert.That(string.Join(' ', written.MorphWeights)).IsEqualTo("0.5 0.5 0.5");
			// The exporter turns the triangle around, so the vertices come out in the opposite order.
			await Assert.That(GetDeltas(primitive, 0)).IsEqualTo("(0 0 0) (0 0 0) (0 1 0)");
			await Assert.That(GetDeltas(primitive, 1)).IsEqualTo("(0 0 0) (0 1 0) (0 0 0)");
			await Assert.That(GetDeltas(primitive, 2)).IsEqualTo("(-1 0 0) (0 3 0) (0 0 0)").Because("the x axis points the other way in glTF");
			await Assert.That(file.GetCorners("Body")).IsEquivalentTo((Vector3[])[new(0, 0.5f, 0), new(0, 3, 0), new(1.5f, 0, 0)]);
			await Assert.That(file.Model.Renderers.Single().BlendShapes!.TargetCount).IsEqualTo(3);
			await Assert.That(file.Report).IsEmpty();
		}
	}

	/// <summary>
	/// A curve needs the default weights to be there, and it can come later. So they are written even when all of them are zero.
	/// </summary>
	[Test]
	public async Task SlidersThatWereNeverMovedAreWrittenAsZeros()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateSkinned());
		mesh.AddBlendShape("Smile", (0, Up));
		mesh.AddBlendShape("Blink", (1, Up));
		AddCharacter(game, mesh, out ITransform root);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(file.Model.Renderers.Single().Instance.Content.UseMorphing().Value.Count).IsEqualTo(2);
	}

	[Test]
	public async Task NormalsMoveWithTheirVertices()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateSkinned() with { Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ] });
		mesh.AddBlendShape("Smile", (0, Up));
		mesh.Shapes!.Vertices[0].Normal.CopyValues(new Vector3(0.5f, 0.25f, 0));
		AddCharacter(game, mesh, out ITransform root);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		IReadOnlyDictionary<string, Accessor> target = file.Content.LogicalMeshes.Single().Primitives.Single().GetMorphTargetAccessors(0);
		using (Assert.Multiple())
		{
			await Assert.That(target["NORMAL"].AsVector3Array()[2]).IsEqualTo(new Vector3(-0.5f, 0.25f, 0));
			await Assert.That(target.ContainsKey("TANGENT")).IsFalse();
		}
	}

	/// <summary>
	/// The vertices of an upper and a lower lip are at the same place when the mouth is closed.
	/// </summary>
	[Test]
	public async Task VerticesThatShareAPlaceMoveOnTheirOwn()
	{
		ModelTestGame game = new();
		MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(0, 0, 0), new(1, 0, 0), new(0, -1, 0)) with
		{
			UV0 = [new(0, 0), new(0, 0), new(0, 0), new(1, 1), new(1, 1), new(1, 1)],
		};
		IMesh mesh = game.CreateMesh("Face", data);
		mesh.AddBlendShape("Open", (3, -Up), (4, -Up), (5, -Up));
		AddCharacter(game, mesh, out ITransform root).BlendShapeWeights!.Add(100);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(file.GetCorners("Body")).IsEquivalentTo((Vector3[])[new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(0, -1, 0), new(1, -1, 0), new(0, -2, 0)]);
	}

	/// <summary>
	/// The file stores equal vertices once. The mesh is prepared so that this costs nothing, and if it ever does, it is not silent.
	/// </summary>
	[Test]
	public async Task LostMovementIsNoticed()
	{
		IMesh mesh = new ModelTestGame().CreateMesh("Face", ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(0, 0, 0), new(1, 0, 0), new(0, -1, 0)));
		mesh.AddBlendShape("Open", (3, -Up));
		MeshData.TryMakeFromMesh(mesh, out MeshData data);
		MorphTargetWriter writer = new(BlendShapes.Read(mesh, 6, out _)!);

		GlbSubMeshBuilder.BuildSubMeshes(new[] { (mesh.SubMeshes[0], new MaterialBuilder()) }, mesh.Is16BitIndices(), data, Transformation.Identity, Transformation.Identity, writer);

		await Assert.That(writer.Problem).IsEqualTo("some vertices are equal at rest but move differently");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task EveryPartOfAMeshHasEveryTarget(bool sharesAMaterial)
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateTwoParts());
		mesh.AddBlendShape("Smile", (0, Up));
		mesh.AddBlendShape("Blink", (3, Up));
		ISkinnedMeshRenderer renderer = AddCharacter(game, mesh, out ITransform root);
		renderer.BlendShapeWeights!.AddRange([100, 100]);
		if (!sharesAMaterial)
		{
			renderer.MaterialsP.Add(game.Collection.CreateMaterial());
		}

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		MeshPrimitive[] primitives = file.Content.LogicalMeshes.Single().Primitives.ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', primitives.Select(primitive => primitive.MorphTargetsCount))).IsEqualTo(sharesAMaterial ? "2" : "2 2");
			await Assert.That(file.GetCorners("Body")).IsEquivalentTo((Vector3[])[new(0, 1, 0), new(0, 1, 0), new(1, 0, 0), new(5, 1, 0), new(5, 1, 0), new(6, 0, 0)]);
		}
	}

	/// <summary>
	/// SharpGLTF writes no targets for such a mesh, and weights without targets would make the file invalid.
	/// </summary>
	[Test]
	public async Task ShapesThatMoveNothingAreLeftOut()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateSkinned());
		mesh.AddBlendShape("Nothing", (0, Vector3.Zero));
		AddCharacter(game, mesh, out ITransform root).BlendShapeWeights!.Add(100);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		Mesh written = file.Content.LogicalMeshes.Single();
		using (Assert.Multiple())
		{
			await Assert.That(written.Primitives.Single().MorphTargetsCount).IsEqualTo(0);
			await Assert.That(written.MorphWeights.Count).IsEqualTo(0);
			await Assert.That(written.Extras).IsNull();
			await Assert.That(file.Model.Renderers.Single().BlendShapes).IsNull();
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh lacks blend shapes because the shapes do not move anything: Body");
		}
	}

	/// <summary>
	/// Unity 4.1 and 4.2 had no frames, and the shapes had their own names.
	/// </summary>
	[Test]
	public async Task ShapesOfOldVersionsHaveOneFrame()
	{
		IMesh mesh = AssetCreator.CreateMesh(UnityVersion.Parse("4.2.0f4"));
		MeshBlendShape_4_1 shape = mesh.ShapesList!.AddNew();
		shape.Name = "Smile";
		shape.VertexCount = 1;
		MeshBlendShapeVertex vertex = mesh.ShapeVertices!.AddNew();
		vertex.Index = 2;
		vertex.Vertex.CopyValues(Up);

		BlendShapes shapes = BlendShapes.Read(mesh, 3, out string? problem)!;

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsNull();
			await Assert.That(BlendShapes.AreIn(mesh)).IsTrue();
			await Assert.That(shapes.Targets.Single().Single()).IsEqualTo(new BlendShapeDelta(2, Up, default));
			await Assert.That(shapes.Layout.TargetNames.Single()).IsEqualTo("Smile");
			await Assert.That(shapes.Layout.GetTargetWeights([50])[0]).IsEqualTo(0.5f);
			await Assert.That(shapes.Layout.TryGetChannel(ClipTargets.HashPath("Smile"), out _)).IsTrue();
		}
	}

	[Test]
	[Arguments("vertex")]
	[Arguments("range")]
	[Arguments("frame")]
	[Arguments("number")]
	public async Task DamagedShapesAreLeftOut(string flaw)
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateSkinned());
		mesh.AddBlendShape("Smile", (flaw == "vertex" ? 3 : 0, flaw == "number" ? new Vector3(float.NaN, 0, 0) : Up));
		if (flaw == "range")
		{
			mesh.Shapes!.Shapes[0].VertexCount = 2;
		}
		if (flaw == "frame")
		{
			mesh.Shapes!.Channels[0].FrameCount = 2;
		}
		AddCharacter(game, mesh, out ITransform root).BlendShapeWeights!.Add(100);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.GetCorners("Body")).IsEquivalentTo(SkinTestMesh.Triangle);
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh lacks blend shapes because the data of the shapes is damaged: Body");
		}
	}

	/// <summary>
	/// Three vertices with a place and a normal take 72 bytes for each target.
	/// </summary>
	[Test]
	[Arguments(144, true, true, null)]
	[Arguments(143, true, false, "the normals of the shapes would take too much space")]
	[Arguments(71, false, false, "the shapes would take too much space")]
	public async Task LargeShapesLoseTheirNormalsFirst(long maxSize, bool hasShapes, bool hasNormals, string? expectedProblem)
	{
		IMesh mesh = new ModelTestGame().CreateMesh("Face", SkinTestMesh.CreateSkinned());
		mesh.AddBlendShape("Smile", (0, Up));
		mesh.Shapes!.Vertices[0].Normal.CopyValues(Right);

		BlendShapes? shapes = BlendShapes.Read(mesh, 3, out string? problem, maxSize);

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsEqualTo(expectedProblem);
			await Assert.That(shapes is not null).IsEqualTo(hasShapes);
			if (shapes is not null)
			{
				await Assert.That(shapes.Targets.Single().Single()).IsEqualTo(new BlendShapeDelta(0, Up, hasNormals ? Right : default));
			}
		}
	}

	[Test]
	public async Task AMeshOnItsOwnGetsItsShapesWithTheSetting()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateTwoParts());
		mesh.AddBlendShape("Smile", (0, Up));
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;

		ModelRoot without = ModelTestGame.ReadModel(game.Export(), "Face");
		ModelRoot with = ModelTestGame.ReadModel(game.Export(settings), "Face");

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', without.LogicalMeshes.Select(part => part.Primitives.Single().MorphTargetsCount))).IsEqualTo("0 0");
			await Assert.That(string.Join(' ', with.LogicalMeshes.Select(part => part.Primitives.Single().MorphTargetsCount))).IsEqualTo("1 0");
			await Assert.That(with.LogicalMeshes[0].Extras!["targetNames"]!.ToJsonString()).IsEqualTo("""["Smile"]""");
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AMeshWithoutUsableShapesIsTheSameWithTheSetting(bool hasDamagedShapes)
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Stone", SkinTestMesh.CreateSkinned());
		if (hasDamagedShapes)
		{
			mesh.AddBlendShape("Smile", (1000, Up));
		}
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;

		byte[] without = ModelTestGame.ReadModelBytes(game.Export(), "Stone");
		byte[] with = ModelTestGame.ReadModelBytes(game.Export(settings), "Stone");

		await Assert.That(with.AsSpan().SequenceEqual(without)).IsTrue();
	}

	/// <summary>
	/// A character whose mesh follows one bone at the origin, or its object when it has no weights.
	/// </summary>
	private static ISkinnedMeshRenderer AddCharacter(ModelTestGame game, IMesh mesh, out ITransform root)
	{
		root = game.CreateObject("Character");
		return game.AddSkinnedMesh(game.CreateObject("Body", root), mesh, game.CreateObject("Hips", root));
	}

	private static string GetDeltas(MeshPrimitive primitive, int target)
	{
		return string.Join(' ', primitive.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array().Select(delta => FormattableString.Invariant($"({delta.X + 0f} {delta.Y} {delta.Z})")));
	}
}
