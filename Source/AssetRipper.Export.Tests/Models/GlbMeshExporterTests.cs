using AssetRipper.Export.PrimaryContent.Models;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// The GLB file of a single mesh with blend shapes.
/// </summary>
internal class GlbMeshExporterTests
{
	private const string FilePath = "/output/Face.glb";

	[Test]
	[Arguments(false, 0)]
	[Arguments(true, 1)]
	public async Task TheShapesComeWithTheSetting(bool includeBlendShapes, int expected)
	{
		ModelRoot file = ModelRoot.ReadGLB(new MemoryStream(Export(CreateFace(), includeBlendShapes)));

		await Assert.That(file.LogicalMeshes.Single().Primitives.Single().MorphTargetsCount).IsEqualTo(expected);
	}

	/// <summary>
	/// The shapes can need many times the memory of the mesh. Without them, the export can go on.
	/// </summary>
	[Test]
	[Arguments(typeof(OutOfMemoryException))]
	[Arguments(typeof(InvalidDataException))]
	public async Task AMeshWhoseShapesFailIsExportedWithoutThem(Type exceptionType)
	{
		IMesh mesh = CreateFace();

		byte[] file = Export(FailingMesh.Create(mesh, (Exception)Activator.CreateInstance(exceptionType)!), true);

		await Assert.That(file.AsSpan().SequenceEqual(Export(mesh, false))).IsTrue();
	}

	[Test]
	public async Task AMeshThatCannotBeWrittenWithItsShapesIsExportedWithoutThem()
	{
		IMesh mesh = CreateFace();
		UnreliableFileSystem fileSystem = new();

		bool exported = new GlbMeshExporter(true).Export(mesh, FilePath, fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(exported).IsTrue();
			await Assert.That(fileSystem.CreatedFiles.Count).IsEqualTo(2);
			await Assert.That(fileSystem.CreatedFiles[1].AsSpan().SequenceEqual(Export(mesh, false))).IsTrue();
		}
	}

	[Test]
	public async Task ACancelledExportStopsInsideTheShapes()
	{
		IMesh mesh = FailingMesh.Create(CreateFace(), new OperationCanceledException());

		await Assert.That(() => Export(mesh, true)).Throws<OperationCanceledException>();
	}

	private static IMesh CreateFace()
	{
		IMesh mesh = new ModelTestGame().CreateMesh("Face", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		mesh.AddBlendShape("Smile", (1, Vector3.UnitY));
		return mesh;
	}

	private static byte[] Export(IMesh mesh, bool includeBlendShapes)
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/output");
		if (!new GlbMeshExporter(includeBlendShapes).Export(mesh, FilePath, fileSystem))
		{
			throw new InvalidOperationException("The mesh was not exported.");
		}
		return fileSystem.File.ReadAllBytes(FilePath);
	}
}
