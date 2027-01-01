using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.Models;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Skipping;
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
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.StaticMeshes;

internal class StaticMeshSeparationTests
{
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");
	private static readonly UnityVersion Unity2022 = UnityVersion.Parse("2022.3.62f3");
	private static readonly UnityVersion Unity6 = UnityVersion.Parse("6000.2.6f2");
	private static readonly UnityVersion Unity54 = UnityVersion.Parse("5.4.6f3");

	[Test]
	public async Task InstancesAreSeparatedIntoLocalSpaceAndShareOneMesh()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Rock", original, new Vector3(3, 1, -2), Quaternion.CreateFromYawPitchRoll(0.7f, 0.2f, -0.4f), new Vector3(1.5f, 0.5f, 2));
		BatchedObject b = scene.AddInstance("Rock (1)", original, new Vector3(-8, 0, 5), Quaternion.CreateFromYawPitchRoll(-1.3f, 0, 0.1f), Vector3.One);
		IMesh combined = scene.Batch();

		Process(scene);

		IMesh? separated = a.MeshFilter.MeshP;
		await Assert.That(separated).IsNotNull();
		using (Assert.Multiple())
		{
			await Assert.That(separated).IsNotSameReferenceAs(combined);
			await Assert.That(b.MeshFilter.MeshP).IsSameReferenceAs(separated);
			await Assert.That(separated!.Name.String).IsEqualTo("Rock");
			await Assert.That(a.Renderer.StaticBatchInfo_C25!.IsDefault()).IsTrue();
			await Assert.That(b.Renderer.StaticBatchInfo_C25!.IsDefault()).IsTrue();
			await Assert.That(a.Renderer.StaticBatchRoot_C25P).IsNull();
			await Assert.That(a.GameObject.StaticEditorFlags).IsEqualTo(uint.MaxValue);
		}
		await AssertMeshEquals(separated!, original);
	}

	[Test]
	public async Task SameNameWithDifferentGeometryProducesOneMeshPerGeometry()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData small = StaticBatchingSimulator.CreateBoxMesh(size: 1);
		MeshData large = StaticBatchingSimulator.CreateBoxMesh(size: 3);
		BatchedObject a = scene.AddInstance("Crate", small, new Vector3(0, 0, 0), Quaternion.Identity, Vector3.One);
		BatchedObject b = scene.AddInstance("Crate", large, new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One);
		BatchedObject c = scene.AddInstance("Crate (2)", small, new Vector3(9, 0, 0), Quaternion.CreateFromYawPitchRoll(1, 0, 0), Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(c.MeshFilter.MeshP);
			await Assert.That(a.MeshFilter.MeshP).IsNotSameReferenceAs(b.MeshFilter.MeshP);
			await Assert.That(a.MeshFilter.MeshP!.Name.String).IsEqualTo("Crate");
			await Assert.That(b.MeshFilter.MeshP!.Name.String).IsEqualTo("Crate");
		}
		await AssertMeshEquals(a.MeshFilter.MeshP!, small);
		await AssertMeshEquals(b.MeshFilter.MeshP!, large);
	}

	[Test]
	public async Task DifferentNamesAreNotMerged()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject rock = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject boulder = scene.AddInstance("Boulder", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(rock.MeshFilter.MeshP!.Name.String).IsEqualTo("Rock");
			await Assert.That(boulder.MeshFilter.MeshP!.Name.String).IsEqualTo("Boulder");
		}
	}

	[Test]
	public async Task ExistingMeshWithTheSameNameIsReused()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		IMesh existing = CreateMesh(scene.Collection, "Pillar", original);
		BatchedObject a = scene.AddInstance("Pillar", original, new Vector3(2, 3, 4), Quaternion.CreateFromYawPitchRoll(0.3f, 0.1f, 0), new Vector3(2, 2, 2));
		BatchedObject b = scene.AddInstance("Pillar (1)", original, new Vector3(-2, 0, 1), Quaternion.Identity, Vector3.One);
		scene.Batch();
		int meshCountBefore = CountMeshes(scene);

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(existing);
			await Assert.That(b.MeshFilter.MeshP).IsSameReferenceAs(existing);
			await Assert.That(CountMeshes(scene)).IsEqualTo(meshCountBefore).Because("No new mesh should be created");
		}
	}

	[Test]
	public async Task ExistingMeshWithIdenticalGeometryIsReusedEvenWithAnotherName()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "rock_mesh_lod0", original);
		BatchedObject a = scene.AddInstance("Rock (12)", original, new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(2, 0, 0), Vector3.One);
		scene.AddInstance("Filler", StaticBatchingSimulator.CreateBoxMesh(size: 2), Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(existing);
	}

	[Test]
	public async Task ExistingMeshWithDifferentGeometryIsNotReused()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "Rock", StaticBatchingSimulator.CreateBoxMesh(size: 1.01f));
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Filler", original, new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await Assert.That(a.MeshFilter.MeshP).IsNotSameReferenceAs(existing);
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	[Arguments("2021.3.58f1", false)]
	[Arguments("2022.3.62f3", true)]
	[Arguments("6000.2.6f2", true)]
	public async Task MirroredInstancesAreRestored(string version, bool unityNegatesTangents)
	{
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject mirrored = scene.AddInstance("Door", original, new Vector3(2, 0, 0), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), new Vector3(-1, 1, 1));
		BatchedObject doubleMirrored = scene.AddInstance("Door (1)", original, new Vector3(6, 0, 0), Quaternion.Identity, new Vector3(-1, -2, 1));
		BatchedObject plain = scene.AddInstance("Door (2)", original, new Vector3(-6, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(mirrored.MeshFilter.MeshP).IsSameReferenceAs(plain.MeshFilter.MeshP).Because("A mirrored instance should resolve to the same mesh as an unmirrored one");
			await Assert.That(doubleMirrored.MeshFilter.MeshP).IsSameReferenceAs(plain.MeshFilter.MeshP);
		}
		await AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[Test]
	[Arguments("2021.3.58f1", false)]
	[Arguments("2022.1.24f1", true)]
	[Arguments("2022.3.62f3", true)]
	public async Task TangentHandednessFallsBackToTheUnityVersion(string version, bool unityNegatesTangents)
	{
		// Without UV0, the handedness cannot be inferred from the geometry, so the Unity version decides.
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV0: false);
		BatchedObject mirrored = scene.AddInstance("Door", original, Vector3.Zero, Quaternion.Identity, new Vector3(1, 1, -1));
		scene.AddInstance("Filler", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[Test]
	[Arguments("2022.1.24f1", false)]
	[Arguments("2022.2.21f1", false)]
	[Arguments("2022.3.62f3", true)]
	public async Task TangentHandednessIsInferredFromTheGeometryOnUnity2022(string version, bool unityNegatesTangents)
	{
		// Only 2022.3 was measured, so for other 2022 versions the geometry decides. The version fallback would negate.
		StaticBatchingSimulator scene = new(UnityVersion.Parse(version)) { NegateMirroredTangents = unityNegatesTangents };
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject mirrored = scene.AddInstance("Door", original, Vector3.Zero, Quaternion.CreateFromYawPitchRoll(0.4f, 0, 0), new Vector3(-1, 1, 1));
		scene.AddInstance("Filler", original, new Vector3(4, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[Test]
	[Arguments("2021.3.45f2", false)]
	[Arguments("2021.3.58f1", false)]
	[Arguments("6000.0.79f1", true)]
	[Arguments("6000.2.6f2", true)]
	public async Task MeasuredVersionsRestoreTangentsThatDisagreeWithUV0(string version, bool unityNegatesTangents)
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

		await Assert.That(mirrored.MeshFilter.MeshP).IsSameReferenceAs(plain.MeshFilter.MeshP);
		await AssertMeshEquals(mirrored.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task LightmapScaleOffsetIsRemovedFromLightmapUVs()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Wall", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.25f, 0.25f, 0.5f, 0.125f));
		BatchedObject b = scene.AddInstance("Wall (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.0625f, 0.0625f, 0.01f, 0.9f));
		scene.Batch();

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(b.MeshFilter.MeshP).Because("Lightmapped instances of one mesh should share it");
			// The renderers keep their lightmap scale and offset, so the lightmaps still line up.
			await Assert.That(a.Renderer.LightmapTilingOffset_C25.CastToStruct()).IsEqualTo(new Vector4(0.25f, 0.25f, 0.5f, 0.125f));
		}
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task LightmapUVsCopiedFromUV0AreRemoved()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		BatchedObject a = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.074f, 0.074f, 0.082f, 0.906f));
		BatchedObject b = scene.AddInstance("Pillar (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.074f, 0.074f, 0.164f, 0.906f));
		scene.Batch();

		Process(scene);

		await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(b.MeshFilter.MeshP);
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task SkewedHierarchyIsInverted()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		ITransform parent = scene.CreateTransform("Group", new Vector3(0, 0, 10), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), new Vector3(2, 1, 0.5f));
		ITransform middle = scene.CreateTransform("Inner", new Vector3(1, 1, 0), Quaternion.CreateFromYawPitchRoll(0, 1.2f, 0.3f), new Vector3(1, 3, 1), parent);
		BatchedObject child = scene.AddInstance("Crate", original, new Vector3(1, 0, 0), Quaternion.CreateFromYawPitchRoll(0, 0, 0.785f), Vector3.One, middle);
		scene.AddInstance("Filler", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await AssertMeshEquals(child.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task StaticBatchRootIsRespected()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		ITransform root = scene.CreateTransform("Root", new Vector3(10, 5, -3), Quaternion.CreateFromYawPitchRoll(1, 0.2f, 0), new Vector3(2, 2, 2));
		BatchedObject a = scene.AddInstance("Crate", original, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, root);
		scene.AddInstance("Crate (1)", original, new Vector3(-1, 0, 0), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), Vector3.One, root);
		scene.Batch("Combined Mesh (root: Root)", root);

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(a.Renderer.StaticBatchRoot_C25P).IsNull();
		}
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task SubsetIndicesAreSeparatedBeforeUnity55()
	{
		StaticBatchingSimulator scene = new(Unity54);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject a = scene.AddInstance("Crate", original, new Vector3(2, 0, 0), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0), Vector3.One);
		BatchedObject b = scene.AddInstance("Crate (1)", original, new Vector3(-2, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();
		await Assert.That(b.Renderer.SubsetIndices_C25).Count().IsEqualTo(2);

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(a.Renderer.SubsetIndices_C25).IsEmpty();
			await Assert.That(b.Renderer.SubsetIndices_C25).IsEmpty();
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(b.MeshFilter.MeshP);
		}
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task SubMeshBoundsAreInLocalSpace()
	{
		StaticBatchingSimulator scene = new(Unity6);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 3);
		BatchedObject a = scene.AddInstance("Lamp", original, new Vector3(100, 20, -50), Quaternion.CreateFromYawPitchRoll(0, -MathF.PI / 2, 0), Vector3.One);
		scene.AddInstance("Lamp (1)", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await Assert.That(MeshData.TryMakeFromMesh(a.MeshFilter.MeshP!, out MeshData separated)).IsTrue();
		await Assert.That(separated.SubMeshes.Length).IsEqualTo(3);
		for (int i = 0; i < separated.SubMeshes.Length; i++)
		{
			Bounds expected = original.SubMeshes[i].LocalBounds;
			Bounds actual = separated.SubMeshes[i].LocalBounds;
			using (Assert.Multiple())
			{
				await Assert.That(Vector3.Distance(actual.Center, expected.Center)).IsLessThan(1e-4f);
				await Assert.That(Vector3.Distance(actual.Extent, expected.Extent)).IsLessThan(1e-4f);
			}
		}
	}

	[Test]
	public async Task OnlyBatchedSubMeshesAreRecovered()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject partial = scene.AddInstance("Sign", original, new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(0.6f, 0, 0), Vector3.One, materialCount: 1);
		scene.AddInstance("Filler", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await Assert.That(MeshData.TryMakeFromMesh(partial.MeshFilter.MeshP!, out MeshData separated)).IsTrue();
		await Assert.That(separated.SubMeshes.Length).IsEqualTo(1);
		// The first submesh starts at the first vertex, so its indices are unchanged.
		uint[] indices = GetIndices(separated, 0);
		await Assert.That(indices).IsEquivalentTo(GetIndices(original, 0), CollectionOrdering.Matching);
		using (Assert.Multiple())
		{
			foreach (uint index in indices)
			{
				await Assert.That(Vector3.Distance(separated.Vertices[index], original.Vertices[index])).IsLessThan(1e-4f).Because($"Position {index}");
			}
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ExistingMeshWithUnbatchedSubMeshesIsReused(bool firstSubMeshUsesLaterVertices)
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

		using (Assert.Multiple())
		{
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(existing);
			await Assert.That(b.MeshFilter.MeshP).IsSameReferenceAs(existing);
		}
	}

	[Test]
	public async Task InstancesInDifferentCombinedMeshesShareOneMesh()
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

		using (Assert.Multiple())
		{
			await Assert.That(first.MeshFilter.MeshP).IsSameReferenceAs(third.MeshFilter.MeshP);
			await Assert.That(first.MeshFilter.MeshP).IsNotSameReferenceAs(second.MeshFilter.MeshP);
			await Assert.That(firstScene.MainAsset).IsAssignableTo<DeletedAssetsInformation>();
			await Assert.That(secondScene.MainAsset).IsAssignableTo<DeletedAssetsInformation>();
		}
		await AssertMeshEquals(first.MeshFilter.MeshP!, small);
		await AssertMeshEquals(second.MeshFilter.MeshP!, large);
	}

	[Test]
	public async Task RealtimeLightmapUVsAreNotKept()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Wall", original, Vector3.Zero, Quaternion.Identity, Vector3.One, realtimeLightmap: true);
		BatchedObject b = scene.AddInstance("Wall (1)", original, new Vector3(3, 0, 0), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0), Vector3.One, realtimeLightmap: true);
		scene.Batch();

		Process(scene);

		await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(b.MeshFilter.MeshP).Because("Realtime lightmap UVs differ per renderer, so they must not prevent sharing");
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task ExistingMeshIsReusedForRealtimeLightmappedInstances()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV2: true);
		IMesh existing = CreateMesh(scene.Collection, "Wall", original);
		BatchedObject a = scene.AddInstance("Wall", original, Vector3.Zero, Quaternion.Identity, Vector3.One, realtimeLightmap: true);
		BatchedObject b = scene.AddInstance("Wall (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(existing);
			await Assert.That(b.MeshFilter.MeshP).IsSameReferenceAs(existing);
		}
	}

	[Test]
	public async Task WhiteFillerColorsDoNotPreventReusingTheOriginal()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		IMesh existing = CreateMesh(scene.Collection, "Rock", original);
		ColorFloat[] paint = Enumerable.Range(0, original.Vertices.Length).Select(i => new ColorFloat(i % 2, 0.5f, 0.25f, 1)).ToArray();
		BatchedObject plain = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject painted = scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One, additionalVertexColors: paint);
		scene.Batch();

		Process(scene);

		await Assert.That(plain.MeshFilter.MeshP).IsSameReferenceAs(existing);
		await Assert.That(painted.MeshFilter.MeshP).IsNotSameReferenceAs(existing).Because("Painted vertex colors are not part of the original mesh");
		await Assert.That(MeshData.TryMakeFromMesh(painted.MeshFilter.MeshP!, out MeshData separated)).IsTrue();
		await Assert.That(separated.HasColors).IsTrue();
		using (Assert.Multiple())
		{
			for (int i = 0; i < paint.Length; i++)
			{
				await Assert.That(Vector4.Distance(separated.Colors![i].Vector, paint[i].Vector)).IsLessThan(0.01f).Because($"Color {i}");
			}
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task LightmapUVsOfAnExistingMeshMustMatchForUV0Lightmapping(bool existingUV1IsCopyOfUV0)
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
			await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(existing);
		}
		else
		{
			// The renderer was lightmapped with UV0, so a mesh with another UV1 layout would change its lightmapping.
			await Assert.That(a.MeshFilter.MeshP).IsNotSameReferenceAs(existing);
			await AssertMeshEquals(a.MeshFilter.MeshP!, original);
		}
	}

	[Test]
	public async Task ExistingMeshWithExtraChannelsIsNotReused()
	{
		// Static batching copies vertex colors, so an instance without colors did not use a mesh with colors.
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		ColorFloat[] paint = Enumerable.Range(0, original.Vertices.Length).Select(i => new ColorFloat(i % 2, 0.5f, 0.25f, 1)).ToArray();
		IMesh painted = CreateMesh(scene.Collection, "Rock", original with { Colors = paint });
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.Batch();

		Process(scene);

		await Assert.That(a.MeshFilter.MeshP).IsNotSameReferenceAs(painted);
		await AssertMeshEquals(a.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task ExistingMeshWithExactChannelsIsPreferred()
	{
		// Both meshes match an instance lightmapped with UV0: one without UV1, and one whose UV1 repeats UV0.
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		CreateMesh(scene.Collection, "Pillar", original with { UV1 = original.UV0!.ToArray() });
		IMesh exact = CreateMesh(scene.Collection, "Pillar", original);
		BatchedObject a = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.5f, 0.5f, 0.25f, 0));
		scene.Batch();

		Process(scene);

		await Assert.That(a.MeshFilter.MeshP).IsSameReferenceAs(exact);
	}

	[Test]
	public async Task LightmapUVRuleAppliesToEveryInstanceOfABox()
	{
		// The unlit instance is the most precise one, so it provides the data of the box, but the lit one must still be protected.
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(includeUV1: false);
		IMesh unwrapped = CreateMesh(scene.Collection, "Pillar", StaticBatchingSimulator.CreateBoxMesh());
		BatchedObject unlit = scene.AddInstance("Pillar", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject lit = scene.AddInstance("Pillar (1)", original, new Vector3(50, 0, 0), Quaternion.Identity, Vector3.One, lightmapScaleOffset: new Vector4(0.5f, 0.5f, 0.25f, 0));
		scene.Batch();

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(lit.MeshFilter.MeshP).IsSameReferenceAs(unlit.MeshFilter.MeshP);
			await Assert.That(lit.MeshFilter.MeshP).IsNotSameReferenceAs(unwrapped);
		}
		await AssertMeshEquals(lit.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task IncompleteTrianglesAreNotSeparated()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject b = scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, new Vector3(-1, 1, 1));
		IMesh combined = scene.Batch();
		combined.SubMeshes[1].IndexCount--;

		await Assert.That(() => Process(scene)).ThrowsNothing();

		using (Assert.Multiple())
		{
			await Assert.That(a.MeshFilter.MeshP).IsNotSameReferenceAs(combined);
			await Assert.That(b.MeshFilter.MeshP).IsSameReferenceAs(combined);
		}
	}

	[Test]
	public async Task FullySeparatedCombinedMeshIsRemovedFromTheExport()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();

		Process(scene);

		DeletedAssetsInformation? deleted = scene.GameData.GameBundle.FetchAssets().OfType<DeletedAssetsInformation>().SingleOrDefault();
		await Assert.That(deleted).IsNotNull();
		using (Assert.Multiple())
		{
			// Assets are compared by reference, because the default comparer would compare them member by member.
			await Assert.That(deleted!.DeletedAssets).IsEquivalentTo(new IUnityObjectBase[] { combined }, ReferenceEqualityComparer.Instance, CollectionOrdering.Any);
			await Assert.That(combined.MainAsset).IsSameReferenceAs(deleted);
		}
	}

	[Test]
	public async Task CombinedMeshIsKeptWhileSomethingStillReferencesIt()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();
		IMeshFilter extraFilter = scene.Collection.CreateMeshFilter();
		extraFilter.MeshP = combined;

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(scene.GameData.GameBundle.FetchAssets().OfType<DeletedAssetsInformation>()).IsEmpty();
			await Assert.That(combined.MainAsset).IsNull();
		}
	}

	[Test]
	public async Task SingleRendererCombinedMeshIsSeparated()
	{
		StaticBatchingSimulator scene = new(Unity6);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 2);
		BatchedObject only = scene.AddInstance("Base", original, new Vector3(0, -1, 0), Quaternion.CreateFromYawPitchRoll(0, -MathF.PI / 2, 0), Vector3.One);
		IMesh combined = scene.Batch("Combined Mesh (root: scene) 7");

		Process(scene);

		await Assert.That(only.MeshFilter.MeshP).IsNotSameReferenceAs(combined);
		await AssertMeshEquals(only.MeshFilter.MeshP!, original);
	}

	[Test]
	public async Task InvalidStaticBatchInfoLeavesTheRendererUnchanged()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		BatchedObject a = scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		BatchedObject b = scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();
		b.Renderer.StaticBatchInfo_C25!.FirstSubMesh = 40;

		await Assert.That(() => Process(scene)).ThrowsNothing();

		using (Assert.Multiple())
		{
			await Assert.That(b.MeshFilter.MeshP).IsSameReferenceAs(combined);
			await Assert.That(b.Renderer.StaticBatchInfo_C25!.FirstSubMesh).IsEqualTo((ushort)40);
			await Assert.That(a.MeshFilter.MeshP).IsNotSameReferenceAs(combined);
			await Assert.That(combined.MainAsset).IsNull().Because("The combined mesh is still used by the renderer that could not be separated");
		}
	}

	[Test]
	public async Task NothingIsCreatedWithoutStaticBatches()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		CreateMesh(scene.Collection, "Rock", StaticBatchingSimulator.CreateBoxMesh());
		int collectionCount = scene.GameData.GameBundle.FetchAssetCollections().Count();

		Process(scene);

		await Assert.That(scene.GameData.GameBundle.FetchAssetCollections().Count()).IsEqualTo(collectionCount);
	}

	[Test]
	public async Task SeparatedMeshesAreExportedAndCombinedMeshesAreNot()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		MeshData original = StaticBatchingSimulator.CreateBoxMesh();
		scene.AddInstance("Rock", original, Vector3.Zero, Quaternion.Identity, Vector3.One);
		scene.AddInstance("Rock (1)", original, new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
		scene.Batch();
		Process(scene);

		VirtualFileSystem fileSystem = new();
		new ExportHandler(new()).Export(scene.GameData, "output", fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists("/output/ExportedProject/Assets/Mesh/Rock.asset")).IsTrue();
			await Assert.That(fileSystem.File.Exists("/output/ExportedProject/Assets/Mesh/Combined Mesh (root_ scene).asset")).IsFalse();
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ProcessorIsIncludedOnlyWhenEnabled(bool enabled)
	{
		FullConfiguration settings = new();
		settings.ProcessingSettings.EnableStaticMeshSeparation = enabled;
		TestExportHandler handler = new(settings);

		await Assert.That(handler.Processors.OfType<StaticMeshSeparationProcessor>().Any()).IsEqualTo(enabled);
	}

	[Test]
	public async Task StaticMeshSeparationIsEnabledByDefault()
	{
		await Assert.That(new FullConfiguration().ProcessingSettings.EnableStaticMeshSeparation).IsTrue();
	}

	/// <summary>
	/// The combined mesh has no data, and not even a name for the message about that.
	/// </summary>
	[Test]
	public async Task SeparationThatFailsIsReported()
	{
		StaticBatchingSimulator scene = new(Unity2022);
		BatchedObject rock = scene.AddInstance("Rock", StaticBatchingSimulator.CreateBoxMesh(), Vector3.Zero, Quaternion.Identity, Vector3.One);
		IMesh combined = scene.Batch();
		scene.Collection.ReplaceAsset(FailingMesh.Create(combined, new InvalidDataException("Simulated damage."), nameof(IMesh.SubMeshes), nameof(IMesh.Name)));

		Process(scene);

		using (Assert.Multiple())
		{
			await Assert.That(rock.MeshFilter.MeshP!.PathID).IsEqualTo(combined.PathID);
			await Assert.That(SkipReport.ForLoading(scene.GameData.GameBundle).GetItems().Single().ToString()).IsEqualTo("Static mesh separation ended early: Simulated damage. Renderers that were not separated keep their combined meshes.");
		}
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

	private static async Task AssertMeshEquals(IMesh mesh, MeshData expected)
	{
		await Assert.That(MeshData.TryMakeFromMesh(mesh, out MeshData actual)).IsTrue();
		await Assert.That(actual.Vertices.Length).IsEqualTo(expected.Vertices.Length);
		using (Assert.Multiple())
		{
			await Assert.That(actual.HasUV1).IsEqualTo(expected.HasUV1).Because("UV1 presence");
			await Assert.That(actual.HasUV2).IsEqualTo(expected.HasUV2).Because("UV2 presence");
			await Assert.That(actual.HasColors).IsEqualTo(expected.HasColors).Because("Color presence");
		}
		await Assert.That(actual.SubMeshes.Length).IsEqualTo(expected.SubMeshes.Length);
		using (Assert.Multiple())
		{
			for (int s = 0; s < expected.SubMeshes.Length; s++)
			{
				await Assert.That(GetIndices(actual, s)).IsEquivalentTo(GetIndices(expected, s), CollectionOrdering.Matching).Because($"Indices of submesh {s}");
			}
			for (int i = 0; i < expected.Vertices.Length; i++)
			{
				await Assert.That(Vector3.Distance(actual.Vertices[i], expected.Vertices[i])).IsLessThan(1e-4f).Because($"Position {i}");
				await Assert.That(Vector3.Distance(actual.Normals![i], expected.Normals![i])).IsLessThan(1e-3f).Because($"Normal {i}");
				Vector4 actualTangent = actual.Tangents![i];
				Vector4 expectedTangent = expected.Tangents![i];
				await Assert.That(Vector3.Distance(actualTangent.AsVector3(), expectedTangent.AsVector3())).IsLessThan(1e-3f).Because($"Tangent {i}");
				await Assert.That(MathF.Sign(actualTangent.W)).IsEqualTo(MathF.Sign(expectedTangent.W)).Because($"Tangent handedness {i}");
				if (expected.HasUV0)
				{
					await Assert.That(Vector2.Distance(actual.UV0![i], expected.UV0[i])).IsLessThan(1e-4f).Because($"UV0 {i}");
				}
				if (expected.HasUV1)
				{
					await Assert.That(Vector2.Distance(actual.UV1![i], expected.UV1[i])).IsLessThan(1e-4f).Because($"UV1 {i}");
				}
				if (expected.HasUV2)
				{
					await Assert.That(Vector2.Distance(actual.UV2![i], expected.UV2[i])).IsLessThan(1e-4f).Because($"UV2 {i}");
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
