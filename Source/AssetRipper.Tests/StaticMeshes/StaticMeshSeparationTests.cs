using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;
using AssetRipper.Numerics;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.StaticMeshes;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Tests.StaticMeshes;

internal class StaticMeshSeparationTests
{
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");
	private static readonly UnityVersion Unity2022 = UnityVersion.Parse("2022.3.62f3");
	private static readonly UnityVersion Unity6 = UnityVersion.Parse("6000.2.6f2");
	private static readonly UnityVersion Unity54 = UnityVersion.Parse("5.4.6f3");

	[Test]
	public void InstancesAreSeparatedIntoLocalSpaceAndShareOneMesh()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Rock", original, new Vector3(3, 1, -2), Quaternion.CreateFromYawPitchRoll(0.7f, 0.2f, -0.4f), new Vector3(1.5f, 0.5f, 2));
		BatchedObject b = scene.AddInstance("Rock (1)", original, new Vector3(-8, 0, 5), Quaternion.CreateFromYawPitchRoll(-1.3f, 0, 0.1f), Vector3.One);
		IMesh combined = scene.Batch();

		Process(scene);

		IMesh? separated = a.MeshFilter.MeshP;
		Assert.That(separated, Is.Not.Null);
		using (Assert.EnterMultipleScope())
		{
			Assert.That(separated, Is.Not.SameAs(combined));
			Assert.That(b.MeshFilter.MeshP, Is.SameAs(separated));
			Assert.That(separated!.Name.String, Is.EqualTo("Rock"));
			Assert.That(a.Renderer.StaticBatchInfo_C25!.IsDefault());
			Assert.That(b.Renderer.StaticBatchInfo_C25!.IsDefault());
			Assert.That(a.Renderer.StaticBatchRoot_C25P, Is.Null);
			Assert.That(a.GameObject.StaticEditorFlags, Is.EqualTo(uint.MaxValue));
		}
		AssertMeshEquals(separated!, original);
	}

	[Test]
	public void SameNameWithDifferentGeometryProducesOneMeshPerGeometry()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData small = StaticBatchingSimulator.CreateBoxMesh(size: 1);
		MeshData large = StaticBatchingSimulator.CreateBoxMesh(size: 3);
		BatchedObject a = scene.AddInstance("Crate", small, new Vector3(0, 0, 0), Quaternion.Identity, Vector3.One);
		BatchedObject b = scene.AddInstance("Crate", large, new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One);
		BatchedObject c = scene.AddInstance("Crate (2)", small, new Vector3(9, 0, 0), Quaternion.CreateFromYawPitchRoll(1, 0, 0), Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(c.MeshFilter.MeshP));
			Assert.That(a.MeshFilter.MeshP, Is.Not.SameAs(b.MeshFilter.MeshP));
			Assert.That(a.MeshFilter.MeshP!.Name.String, Is.EqualTo("Crate"));
			Assert.That(b.MeshFilter.MeshP!.Name.String, Is.EqualTo("Crate"));
		}
		AssertMeshEquals(a.MeshFilter.MeshP!, small);
		AssertMeshEquals(b.MeshFilter.MeshP!, large);
	}

	[Test]
	public void DifferentNamesAreNotMerged()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject rock = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject boulder = scene.AddInstance("Boulder", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(rock.MeshFilter.MeshP!.Name.String, Is.EqualTo("Rock"));
			Assert.That(boulder.MeshFilter.MeshP!.Name.String, Is.EqualTo("Boulder"));
		}
	}

	[Test]
	public void ExistingMeshWithTheSameNameIsReused()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		IMesh existing = CreateMesh(scene.Collection, "Pillar", original);
		BatchedObject a = scene.AddInstance("Pillar", original, new Vector3(2, 3, 4), Quaternion.CreateFromYawPitchRoll(0.3f, 0.1f, 0), new Vector3(2, 2, 2));
		BatchedObject b = scene.AddInstance("Pillar (1)", original, new Vector3(-2, 0, 1), Quaternion.Identity, Vector3.One);
		scene.Batch();
		int meshCountBefore = CountMeshes(scene);

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(existing));
			Assert.That(b.MeshFilter.MeshP, Is.SameAs(existing));
			Assert.That(CountMeshes(scene), Is.EqualTo(meshCountBefore), "No new mesh should be created");
		}
	}

	[Test]
	public void ExistingMeshWithIdenticalGeometryIsReusedEvenWithAnotherName()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "rock_mesh_lod0", original);
		BatchedObject a = scene.AddInstance("Rock (12)", original, new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(2, 0, 0), Vector3.One);
		scene.AddInstance("Filler", StaticBatchingSimulator.CreateBoxMesh(size: 2), Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		Assert.That(a.MeshFilter.MeshP, Is.SameAs(existing));
	}

	[Test]
	public void ExistingMeshWithDifferentGeometryIsNotReused()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "Rock", StaticBatchingSimulator.CreateBoxMesh(size: 1.01f));
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Filler", original, new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		Assert.That(a.MeshFilter.MeshP, Is.Not.SameAs(existing));
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[TestCase("2021.3.58f1", false)]
	[TestCase("2022.3.62f3", true)]
	[TestCase("6000.2.6f2", true)]
	public void MirroredInstancesAreRestored(string version, bool unityNegatesTangents)
	{
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject mirrored = scene.AddInstance("Door", original, new Vector3(2, 0, 0), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), new Vector3(-1, 1, 1));
		BatchedObject doubleMirrored = scene.AddInstance("Door (1)", original, new Vector3(6, 0, 0), Quaternion.Identity, new Vector3(-1, -2, 1));
		BatchedObject plain = scene.AddInstance("Door (2)", original, new Vector3(-6, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(mirrored.MeshFilter.MeshP, Is.SameAs(plain.MeshFilter.MeshP), "A mirrored instance should resolve to the same mesh as an unmirrored one");
			Assert.That(doubleMirrored.MeshFilter.MeshP, Is.SameAs(plain.MeshFilter.MeshP));
		}
		AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[TestCase("2021.3.58f1", false)]
	[TestCase("2022.1.24f1", true)]
	[TestCase("2022.3.62f3", true)]
	public void TangentHandednessFallsBackToTheUnityVersion(string version, bool unityNegatesTangents)
	{
		// Without UV0, the handedness cannot be inferred from the geometry, so the Unity version decides.
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV0: false);
		BatchedObject mirrored = scene.AddInstance("Door", original, Vector3.Zero, Quaternion.Identity, new Vector3(1, 1, -1));
		scene.AddInstance("Filler", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[TestCase("2022.1.24f1", false)]
	[TestCase("2022.2.21f1", false)]
	[TestCase("2022.3.62f3", true)]
	public void TangentHandednessIsInferredFromTheGeometryOnUnity2022(string version, bool unityNegatesTangents)
	{
		// Only 2022.3 was measured, so for other 2022 versions the geometry decides. The version fallback would negate.
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject mirrored = scene.AddInstance("Door", original, Vector3.Zero, Quaternion.CreateFromYawPitchRoll(0.4f, 0, 0), new Vector3(-1, 1, 1));
		scene.AddInstance("Filler", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[TestCase("2021.3.45f2", false)]
	[TestCase("2021.3.58f1", false)]
	[TestCase("6000.0.79f1", true)]
	[TestCase("6000.2.6f2", true)]
	public void MeasuredVersionsRestoreTangentsThatDisagreeWithUV0(string version, bool unityNegatesTangents)
	{
		// Tangents that do not follow UV0 would mislead an inference from the geometry, so measured versions only use the version.
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		for (int i = 0; i < original.Tangents!.Length; i++)
		{
			Vector4 tangent = original.Tangents[i];
			original.Tangents[i] = new Vector4(tangent.X, tangent.Y, tangent.Z, -tangent.W);
		}
		BatchedObject mirrored = scene.AddInstance("Door", original, Vector3.Zero, Quaternion.CreateFromYawPitchRoll(0.4f, 0, 0), new Vector3(-1, 1, 1));
		BatchedObject plain = scene.AddInstance("Door (1)", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		Assert.That(mirrored.MeshFilter.MeshP, Is.SameAs(plain.MeshFilter.MeshP));
		AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[Test]
	public void LightmapScaleOffsetIsRemovedFromLightmapUVs()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Wall", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.25f, 0.25f, 0.5f, 0.125f));
		BatchedObject b = scene.AddInstance("Wall (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.0625f, 0.0625f, 0.01f, 0.9f));
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(b.MeshFilter.MeshP), "Lightmapped instances of one mesh should share it");
			// The renderers keep their lightmap scale and offset, so the lightmaps still line up.
			Assert.That(a.Renderer.LightmapTilingOffset_C25.CastToStruct(), Is.EqualTo(new Vector4(0.25f, 0.25f, 0.5f, 0.125f)));
		}
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public void LightmapUVsCopiedFromUV0AreRemoved()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		BatchedObject a = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.074f, 0.074f, 0.082f, 0.906f));
		BatchedObject b = scene.AddInstance("Pillar (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.074f, 0.074f, 0.164f, 0.906f));
		scene.Batch();

		Process(scene);

		Assert.That(a.MeshFilter.MeshP, Is.SameAs(b.MeshFilter.MeshP));
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public void SkewedHierarchyIsInverted()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		ITransform parent = scene.CreateTransform("Group", new Vector3(0, 0, 10), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), new Vector3(2, 1, 0.5f));
		ITransform middle = scene.CreateTransform("Inner", new Vector3(1, 1, 0), Quaternion.CreateFromYawPitchRoll(0, 1.2f, 0.3f), new Vector3(1, 3, 1), parent);
		BatchedObject child = scene.AddInstance("Crate", original, new Vector3(1, 0, 0), Quaternion.CreateFromYawPitchRoll(0, 0, 0.785f), Vector3.One, middle);
		scene.AddInstance("Filler", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		AssertMeshEquals(child.MeshFilter.MeshP!, original);
	}

	[Test]
	public void StaticBatchRootIsRespected()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		ITransform root = scene.CreateTransform("Root", new Vector3(10, 5, -3), Quaternion.CreateFromYawPitchRoll(1, 0.2f, 0), new Vector3(2, 2, 2));
		BatchedObject a = scene.AddInstance("Crate", original, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, root);
		scene.AddInstance("Crate (1)", original, new Vector3(-1, 0, 0), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), Vector3.One, root);
		scene.Batch("Combined Mesh (root: Root)", root);

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.Renderer.StaticBatchRoot_C25P, Is.Null);
		}
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public void SubsetIndicesAreSeparatedBeforeUnity55()
	{
		StaticBatchingSimulator scene = new(Unity54);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject a = scene.AddInstance("Crate", original, new Vector3(2, 0, 0), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0), Vector3.One);
		BatchedObject b = scene.AddInstance("Crate (1)", original, new Vector3(-2, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();
		Assert.That(b.Renderer.SubsetIndices_C25, Has.Count.EqualTo(2));

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.Renderer.SubsetIndices_C25, Is.Empty);
			Assert.That(b.Renderer.SubsetIndices_C25, Is.Empty);
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(b.MeshFilter.MeshP));
		}
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public void SubMeshBoundsAreInLocalSpace()
	{
		StaticBatchingSimulator scene = new(Unity6);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 3);
		BatchedObject a = scene.AddInstance("Lamp", original, new Vector3(100, 20, -50), Quaternion.CreateFromYawPitchRoll(0, -MathF.PI / 2, 0), Vector3.One);
		scene.AddInstance("Lamp (1)", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		Assert.That(MeshData.TryMakeFromMesh(a.MeshFilter.MeshP!, out MeshData separated));
		Assert.That(separated.SubMeshes, Has.Length.EqualTo(3));
		for (int i = 0; i < separated.SubMeshes.Length; i++)
		{
			Bounds expected = original.SubMeshes[i].LocalBounds;
			Bounds actual = separated.SubMeshes[i].LocalBounds;
			using (Assert.EnterMultipleScope())
			{
				Assert.That(Vector3.Distance(actual.Center, expected.Center), Is.LessThan(1e-4f));
				Assert.That(Vector3.Distance(actual.Extent, expected.Extent), Is.LessThan(1e-4f));
			}
		}
	}

	[Test]
	public void OnlyBatchedSubMeshesAreRecovered()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject partial = scene.AddInstance("Sign", original, new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(0.6f, 0, 0), Vector3.One, materialCount: 1);
		scene.AddInstance("Filler", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		Assert.That(MeshData.TryMakeFromMesh(partial.MeshFilter.MeshP!, out MeshData separated));
		Assert.That(separated.SubMeshes, Has.Length.EqualTo(1));
		// The first submesh starts at the first vertex, so its indices are unchanged.
		uint[] indices = GetIndices(separated, 0);
		Assert.That(indices, Is.EqualTo(GetIndices(original, 0)));
		using (Assert.EnterMultipleScope())
		{
			foreach (uint index in indices)
			{
				Assert.That(Vector3.Distance(separated.Vertices[index], original.Vertices[index]), Is.LessThan(1e-4f), $"Position {index}");
			}
		}
	}

	[TestCase(false)]
	[TestCase(true)]
	public void ExistingMeshWithUnbatchedSubMeshesIsReused(bool firstSubMeshUsesLaterVertices)
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		if (firstSubMeshUsesLaterVertices)
		{
			original = original with { SubMeshes = [original.SubMeshes[1], original.SubMeshes[0]] };
		}
		IMesh existing = CreateMesh(scene.Collection, "Sign", original);
		BatchedObject a = scene.AddInstance("Sign", original, new Vector3(2, 0, 1), Quaternion.CreateFromYawPitchRoll(0.4f, 0, 0), Vector3.One, materialCount: 1);
		BatchedObject b = scene.AddInstance("Sign (1)", original, new Vector3(-2, 0, 1), Quaternion.Identity, new Vector3(-1, 1, 1), materialCount: 1);
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(existing));
			Assert.That(b.MeshFilter.MeshP, Is.SameAs(existing));
		}
	}

	[Test]
	public void InstancesInDifferentCombinedMeshesShareOneMesh()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData small = StaticBatchingSimulator.CreateBoxMesh(size: 1);
		MeshData large = StaticBatchingSimulator.CreateBoxMesh(size: 2);
		BatchedObject first = scene.AddInstance("Crate", small, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh firstScene = scene.Batch("Combined Mesh (root: scene)");
		BatchedObject second = scene.AddInstance("Crate", large, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		BatchedObject third = scene.AddInstance("Crate (1)", small, new Vector3(0, 0, 7), Quaternion.CreateFromYawPitchRoll(1, 0, 0), Vector3.One);
		IMesh secondScene = scene.Batch("Combined Mesh (root: scene) 1");

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(first.MeshFilter.MeshP, Is.SameAs(third.MeshFilter.MeshP));
			Assert.That(first.MeshFilter.MeshP, Is.Not.SameAs(second.MeshFilter.MeshP));
			Assert.That(firstScene.MainAsset, Is.InstanceOf<DeletedAssetsInformation>());
			Assert.That(secondScene.MainAsset, Is.InstanceOf<DeletedAssetsInformation>());
		}
		AssertMeshEquals(first.MeshFilter.MeshP!, small);
		AssertMeshEquals(second.MeshFilter.MeshP!, large);
	}

	[Test]
	public void RealtimeLightmapUVsAreNotKept()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Wall", original, Vector3.Zero, Quaternion.Identity, Vector3.One, realtimeLightmap: true);
		BatchedObject b = scene.AddInstance("Wall (1)", original, new Vector3(3, 0, 0), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), Vector3.One, realtimeLightmap: true);
		scene.Batch();

		Process(scene);

		Assert.That(a.MeshFilter.MeshP, Is.SameAs(b.MeshFilter.MeshP), "Realtime lightmap UVs differ per renderer, so they must not prevent sharing");
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public void ExistingMeshIsReusedForRealtimeLightmappedInstances()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV2: true);
		IMesh existing = CreateMesh(scene.Collection, "Wall", original);
		BatchedObject a = scene.AddInstance("Wall", original, Vector3.Zero, Quaternion.Identity, Vector3.One, realtimeLightmap: true);
		BatchedObject b = scene.AddInstance("Wall (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(existing));
			Assert.That(b.MeshFilter.MeshP, Is.SameAs(existing));
		}
	}

	[Test]
	public void WhiteFillerColorsDoNotPreventReusingTheOriginal()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "Rock", original);
		ColorFloat[] paint = Enumerable.Range(0, original.Vertices.Length).Select(i => new ColorFloat(i % 2, 0.5f, 0.25f, 1)).ToArray();
		BatchedObject plain = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject painted = scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One, additionalVertexColors: paint);
		scene.Batch();

		Process(scene);

		Assert.That(plain.MeshFilter.MeshP, Is.SameAs(existing));
		Assert.That(painted.MeshFilter.MeshP, Is.Not.SameAs(existing), "Painted vertex colors are not part of the original mesh");
		Assert.That(MeshData.TryMakeFromMesh(painted.MeshFilter.MeshP!, out MeshData separated));
		Assert.That(separated.HasColors);
		using (Assert.EnterMultipleScope())
		{
			for (int i = 0; i < paint.Length; i++)
			{
				Assert.That(Vector4.Distance(separated.Colors![i].Vector, paint[i].Vector), Is.LessThan(0.01f), $"Color {i}");
			}
		}
	}

	[TestCase(true)]
	[TestCase(false)]
	public void LightmapUVsOfAnExistingMeshMustMatchForUV0Lightmapping(bool existingUV1IsCopyOfUV0)
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		MeshData candidate = existingUV1IsCopyOfUV0
			? original with { UV1 = original.UV0!.ToArray() }
			: StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "Pillar", candidate);
		BatchedObject a = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.5f, 0.5f, 0.25f, 0));
		scene.Batch();

		Process(scene);

		if (existingUV1IsCopyOfUV0)
		{
			Assert.That(a.MeshFilter.MeshP, Is.SameAs(existing));
		}
		else
		{
			// The renderer was lightmapped with UV0, so a mesh with another UV1 layout would change its lightmapping.
			Assert.That(a.MeshFilter.MeshP, Is.Not.SameAs(existing));
			AssertMeshEquals(a.MeshFilter.MeshP!, original);
		}
	}

	[Test]
	public void ExistingMeshWithExtraChannelsIsNotReused()
	{
		// Static batching copies vertex colors, so an instance without colors did not use a mesh with colors.
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		ColorFloat[] paint = Enumerable.Range(0, original.Vertices.Length).Select(i => new ColorFloat(i % 2, 0.5f, 0.25f, 1)).ToArray();
		IMesh painted = CreateMesh(scene.Collection, "Rock", original with { Colors = paint });
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		Assert.That(a.MeshFilter.MeshP, Is.Not.SameAs(painted));
		AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public void ExistingMeshWithExactChannelsIsPreferred()
	{
		// Both meshes match an instance lightmapped with UV0: one without UV1, and one whose UV1 repeats UV0.
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		CreateMesh(scene.Collection, "Pillar", original with { UV1 = original.UV0!.ToArray() });
		IMesh exact = CreateMesh(scene.Collection, "Pillar", original);
		BatchedObject a = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.5f, 0.5f, 0.25f, 0));
		scene.Batch();

		Process(scene);

		Assert.That(a.MeshFilter.MeshP, Is.SameAs(exact));
	}

	[Test]
	public void LightmapUVRuleAppliesToEveryInstanceOfABox()
	{
		// The unlit instance is the most precise one, so it provides the data of the box, but the lit one must still be protected.
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		IMesh unwrapped = CreateMesh(scene.Collection, "Pillar", StaticBatchingSimulator.CreateBoxMesh());
		BatchedObject unlit = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject lit = scene.AddInstance("Pillar (1)", original, new Vector3(50, 0, 0), Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.5f, 0.5f, 0.25f, 0));
		scene.Batch();

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(lit.MeshFilter.MeshP, Is.SameAs(unlit.MeshFilter.MeshP));
			Assert.That(lit.MeshFilter.MeshP, Is.Not.SameAs(unwrapped));
		}
		AssertMeshEquals(lit.MeshFilter.MeshP!, original);
	}

	[Test]
	public void IncompleteTrianglesAreNotSeparated()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject b = scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, new Vector3(-1, 1, 1));
		IMesh combined = scene.Batch();
		combined.SubMeshes[1].IndexCount--;

		Assert.DoesNotThrow(() => Process(scene));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(a.MeshFilter.MeshP, Is.Not.SameAs(combined));
			Assert.That(b.MeshFilter.MeshP, Is.SameAs(combined));
		}
	}

	[Test]
	public void FullySeparatedCombinedMeshIsRemovedFromTheExport()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();

		Process(scene);

		DeletedAssetsInformation? deleted = scene.GameData.GameBundle.FetchAssets().OfType<DeletedAssetsInformation>().SingleOrDefault();
		Assert.That(deleted, Is.Not.Null);
		using (Assert.EnterMultipleScope())
		{
			Assert.That(deleted!.DeletedAssets, Is.EquivalentTo(new IUnityObjectBase[] { combined }));
			Assert.That(combined.MainAsset, Is.SameAs(deleted));
		}
	}

	[Test]
	public void CombinedMeshIsKeptWhileSomethingStillReferencesIt()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();
		IMeshFilter extraFilter = scene.Collection.CreateMeshFilter();
		extraFilter.MeshP = combined;

		Process(scene);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(scene.GameData.GameBundle.FetchAssets().OfType<DeletedAssetsInformation>(), Is.Empty);
			Assert.That(combined.MainAsset, Is.Null);
		}
	}

	[Test]
	public void SingleRendererCombinedMeshIsSeparated()
	{
		StaticBatchingSimulator scene = new(Unity6);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject only = scene.AddInstance("Base", original, new Vector3(0, -1, 0), Quaternion.CreateFromYawPitchRoll(0, -MathF.PI / 2, 0), Vector3.One);
		IMesh combined = scene.Batch("Combined Mesh (root: scene) 7");

		Process(scene);

		Assert.That(only.MeshFilter.MeshP, Is.Not.SameAs(combined));
		AssertMeshEquals(only.MeshFilter.MeshP!, original);
	}

	[Test]
	public void InvalidStaticBatchInfoLeavesTheRendererUnchanged()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject b = scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();
		b.Renderer.StaticBatchInfo_C25!.FirstSubMesh = 40;

		Assert.DoesNotThrow(() => Process(scene));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(b.MeshFilter.MeshP, Is.SameAs(combined));
			Assert.That(b.Renderer.StaticBatchInfo_C25!.FirstSubMesh, Is.EqualTo(40));
			Assert.That(a.MeshFilter.MeshP, Is.Not.SameAs(combined));
			Assert.That(combined.MainAsset, Is.Null, "The combined mesh is still used by the renderer that could not be separated");
		}
	}

	[Test]
	public void NothingIsCreatedWithoutStaticBatches()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		CreateMesh(scene.Collection, "Rock", StaticBatchingSimulator.CreateBoxMesh());
		int collectionCount = scene.GameData.GameBundle.FetchAssetCollections().Count();

		Process(scene);

		Assert.That(scene.GameData.GameBundle.FetchAssetCollections().Count(), Is.EqualTo(collectionCount));
	}

	[Test]
	public void SeparatedMeshesAreExportedAndCombinedMeshesAreNot()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();
		Process(scene);

		VirtualFileSystem fileSystem = new();
		new ExportHandler(new()).Export(scene.GameData, "output", fileSystem);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(fileSystem.File.Exists("/output/ExportedProject/Assets/Mesh/Rock.asset"));
			Assert.That(fileSystem.File.Exists("/output/ExportedProject/Assets/Mesh/Combined Mesh (root_ scene).asset"), Is.False);
		}
	}

	[TestCase(true)]
	[TestCase(false)]
	public void ProcessorIsIncludedOnlyWhenEnabled(bool enabled)
	{
		FullConfiguration settings = new();
		settings.ProcessingSettings.EnableStaticMeshSeparation = enabled;
		TestExportHandler handler = new(settings);

		Assert.That(handler.Processors.OfType<StaticMeshSeparationProcessor>().Any(), Is.EqualTo(enabled));
	}

	[Test]
	public void StaticMeshSeparationIsEnabledByDefault()
	{
		Assert.That(new FullConfiguration().ProcessingSettings.EnableStaticMeshSeparation, Is.True);
	}

	private static void Process(StaticBatchingSimulator scene)
	{
		new StaticMeshSeparationProcessor().Process(scene.GameData);
	}

	private static int CountMeshes(StaticBatchingSimulator scene)
	{
		return scene.GameData.GameBundle.FetchAssets().OfType<IMesh>().Count();
	}

	private static IMesh CreateMesh(ProcessedAssetCollection collection, string name, MeshData data)
	{
		IMesh mesh = collection.CreateMesh();
		mesh.Name = name;
		mesh.FillWithCompressedMeshData(data);
		return mesh;
	}

	private static void AssertMeshEquals(IMesh mesh, MeshData expected)
	{
		Assert.That(MeshData.TryMakeFromMesh(mesh, out MeshData actual));
		Assert.That(actual.Vertices, Has.Length.EqualTo(expected.Vertices.Length));
		using (Assert.EnterMultipleScope())
		{
			Assert.That(actual.HasUV1, Is.EqualTo(expected.HasUV1), "UV1 presence");
			Assert.That(actual.HasUV2, Is.EqualTo(expected.HasUV2), "UV2 presence");
			Assert.That(actual.HasColors, Is.EqualTo(expected.HasColors), "Color presence");
		}
		Assert.That(actual.SubMeshes, Has.Length.EqualTo(expected.SubMeshes.Length));
		using (Assert.EnterMultipleScope())
		{
			for (int s = 0; s < expected.SubMeshes.Length; s++)
			{
				Assert.That(GetIndices(actual, s), Is.EqualTo(GetIndices(expected, s)), $"Indices of submesh {s}");
			}
			for (int i = 0; i < expected.Vertices.Length; i++)
			{
				Assert.That(Vector3.Distance(actual.Vertices[i], expected.Vertices[i]), Is.LessThan(1e-4f), $"Position {i}");
				Assert.That(Vector3.Distance(actual.Normals![i], expected.Normals![i]), Is.LessThan(1e-3f), $"Normal {i}");
				Vector4 actualTangent = actual.Tangents![i];
				Vector4 expectedTangent = expected.Tangents![i];
				Assert.That(Vector3.Distance(actualTangent.AsVector3(), expectedTangent.AsVector3()), Is.LessThan(1e-3f), $"Tangent {i}");
				Assert.That(MathF.Sign(actualTangent.W), Is.EqualTo(MathF.Sign(expectedTangent.W)), $"Tangent handedness {i}");
				if (expected.HasUV0)
				{
					Assert.That(Vector2.Distance(actual.UV0![i], expected.UV0[i]), Is.LessThan(1e-4f), $"UV0 {i}");
				}
				if (expected.HasUV1)
				{
					Assert.That(Vector2.Distance(actual.UV1![i], expected.UV1[i]), Is.LessThan(1e-4f), $"UV1 {i}");
				}
				if (expected.HasUV2)
				{
					Assert.That(Vector2.Distance(actual.UV2![i], expected.UV2[i]), Is.LessThan(1e-4f), $"UV2 {i}");
				}
			}
		}
	}

	private static uint[] GetIndices(MeshData data, int subMesh)
	{
		SubMeshData subMeshData = data.SubMeshes[subMesh];
		return data.ProcessedIndexBuffer.AsSpan(subMeshData.FirstIndex, subMeshData.IndexCount).ToArray().Select(i => i + subMeshData.BaseVertex).ToArray();
	}

	private sealed class TestExportHandler(FullConfiguration settings) : ExportHandler(settings)
	{
		public IEnumerable<IAssetProcessor> Processors => GetProcessors();
	}
}
