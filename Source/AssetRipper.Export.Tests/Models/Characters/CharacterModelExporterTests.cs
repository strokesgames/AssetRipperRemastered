using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.PrimaryContent.Models;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Files with characters as a whole.
/// </summary>
internal class CharacterModelExporterTests
{
	private const string FilePath = "/output/Model.glb";

	/// <summary>
	/// SharpGLTF refuses a skin when two nodes below its root share a name, and nearly every character has that.
	/// </summary>
	[Test]
	public async Task ASkinSurvivesRepeatedNodeNames()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game);
		VirtualFileSystem fileSystem = CreateFileSystem();

		bool exported = CharacterModelExporter.TryExport([root.GameObject_C4P!], FilePath, false, fileSystem, [new SkinStep()]);

		ModelRoot model = Read(fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(exported).IsTrue();
			await Assert.That(model.LogicalSkins.Single().JointsCount).IsEqualTo(3);
			await Assert.That(string.Join(' ', model.LogicalNodes.Select(node => node.Name))).IsEqualTo("Character Hips Ragdoll Hips Body").Because("the working names do not stay in the file");
		}
	}

	/// <summary>
	/// An exception in a step and an error that SharpGLTF only finds while it writes must both leave a complete file. So must a
	/// full memory, because the file needs much less without its characters.
	/// </summary>
	[Test]
	[Arguments("damaged data")]
	[Arguments("full memory")]
	[Arguments("while writing")]
	public async Task AFailingCharacterDoesNotLoseTheScene(string failure)
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game);
		VirtualFileSystem expected = CreateFileSystem();
		new GlbModelExporter().Export([root.GameObject_C4P!], FilePath, expected);
		VirtualFileSystem fileSystem = CreateFileSystem();
		ICharacterStep step = failure switch
		{
			"damaged data" => new ThrowingStep(new InvalidOperationException("Simulated failure.")),
			"full memory" => new ThrowingStep(new OutOfMemoryException()),
			_ => new UnwritableStep(),
		};
		FailingModelExporter exporter = new(step);

		bool exported = exporter.Export([root.GameObject_C4P!], FilePath, fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(exporter.HasFailed).IsTrue();
			await Assert.That(exported).IsTrue();
			await Assert.That(fileSystem.File.ReadAllBytes(FilePath).AsSpan().SequenceEqual(expected.File.ReadAllBytes(FilePath))).IsTrue();
		}
	}

	[Test]
	public async Task ACancelledExportStopsInsideACharacter()
	{
		ITransform root = CreateCharacter(new ModelTestGame());

		await Assert.That(() => CharacterModelExporter.TryExport([root.GameObject_C4P!], FilePath, false, CreateFileSystem(), [new ThrowingStep(new OperationCanceledException())]))
			.Throws<OperationCanceledException>();
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task FilesWithoutCharactersAreTheSameWithTheSetting(bool isScene)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("House", null, new Vector3(4, 5, 6));
		game.AddMesh(game.CreateObject("Wall", root, new Vector3(1, 2, 3)), game.CreateMesh("Wall", ModelTestGame.CreateTriangles(default, new(1, 0, 0), new(0, 1, 0))));
		game.CreateObject("Wall", root);
		game.CreateObject("", root);
		game.CreateObject("0:House", root);
		string name = isScene ? game.CreateScene("House").Name : game.CreatePrefab(root).Name;
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;

		byte[] without = ModelTestGame.ReadModelBytes(game.Export(), name);
		byte[] with = ModelTestGame.ReadModelBytes(game.Export(settings), name);

		await Assert.That(with.AsSpan().SequenceEqual(without)).IsTrue();
	}

	// This listens to the static logger, so it runs alone.
	[Test]
	[NotInParallel]
	public async Task WhatIsMissingIsLogged()
	{
		ITransform root = CreateCharacter(new ModelTestGame());

		List<string> log = CapturedLog.Run(() => CharacterModelExporter.TryExport([root.GameObject_C4P!], FilePath, false, CreateFileSystem(), [new ReportingStep()]));

		await Assert.That(string.Join('\n', log)).IsEqualTo("Info: 'Model.glb': 1 skinned mesh has no skeleton because of a test: Body");
	}

	private static ITransform CreateCharacter(ModelTestGame game)
	{
		ITransform root = game.CreateObject("Character");
		game.CreateObject("Hips", root, new Vector3(0, 1, 0));
		ITransform ragdoll = game.CreateObject("Ragdoll", root);
		game.CreateObject("Hips", ragdoll, new Vector3(0, 1, 0));
		return root;
	}

	private static VirtualFileSystem CreateFileSystem()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/output");
		return fileSystem;
	}

	private static ModelRoot Read(VirtualFileSystem fileSystem)
	{
		return ModelRoot.ReadGLB(new MemoryStream(fileSystem.File.ReadAllBytes(FilePath)));
	}

	private static MeshBuilder<VertexPosition, VertexEmpty, VertexJoints4> CreateSkinnedMesh()
	{
		MeshBuilder<VertexPosition, VertexEmpty, VertexJoints4> mesh = new("Body");
		mesh.UsePrimitive(new MaterialBuilder("Skin")).AddTriangle(CreateVertex(0, 0, 0), CreateVertex(1, 0, 1), CreateVertex(0, 1, 2));
		return mesh;

		static VertexBuilder<VertexPosition, VertexEmpty, VertexJoints4> CreateVertex(float x, float y, int joint)
		{
			return new VertexBuilder<VertexPosition, VertexEmpty, VertexJoints4>(new VertexPosition(x, y, 0), new VertexJoints4(joint));
		}
	}

	/// <summary>
	/// The exporter with the setting on and one step that fails.
	/// </summary>
	private sealed class FailingModelExporter(ICharacterStep step) : GlbModelExporter(true)
	{
		public bool HasFailed { get; private set; }

		protected override bool TryExportWithCharacters(IEnumerable<IUnityObjectBase> assets, string path, bool isScene, FileSystem fileSystem)
		{
			bool exported = CharacterModelExporter.TryExport(assets, path, isScene, fileSystem, [step]);
			HasFailed = !exported;
			return exported;
		}
	}

	/// <summary>
	/// Hangs a triangle on every node but the root.
	/// </summary>
	private sealed class SkinStep : ICharacterStep
	{
		public void AddTo(CharacterModel model)
		{
			(NodeBuilder, Matrix4x4)[] joints = model.Transforms.Skip(1).Select(transform => (model.TryGetNode(transform, out NodeBuilder? node) ? node : throw new InvalidOperationException(), Matrix4x4.Identity)).ToArray();
			model.Scene.AddSkinnedMesh(CreateSkinnedMesh(), joints).WithName(model.NodeNames.Add("Body"));
		}
	}

	/// <summary>
	/// Adds a mesh that SharpGLTF accepts at first: its animated weights do not match its targets.
	/// </summary>
	private sealed class UnwritableStep : ICharacterStep
	{
		public void AddTo(CharacterModel model)
		{
			model.TryGetNode(model.Transforms[0], out NodeBuilder? node);
			MeshBuilder<VertexPosition> mesh = new("Face");
			mesh.UsePrimitive(new MaterialBuilder("Skin")).AddTriangle(new VertexPosition(0, 0, 0), new VertexPosition(1, 0, 0), new VertexPosition(0, 1, 0));
			model.Scene.AddRigidMesh(mesh, node!).Content.UseMorphing().SetTrack("Clip", KeyedTrack<ArraySegment<float>>.Constant(new float[] { 1 }));
		}
	}

	private sealed class ThrowingStep(Exception exception) : ICharacterStep
	{
		public void AddTo(CharacterModel model) => throw exception;
	}

	private sealed class ReportingStep : ICharacterStep
	{
		public void AddTo(CharacterModel model) => model.Report.Add(CharacterFinding.RigidMesh, "Body", "of a test");
	}
}
