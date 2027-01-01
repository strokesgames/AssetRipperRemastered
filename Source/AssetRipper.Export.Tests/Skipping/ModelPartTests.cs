using AssetRipper.Assets.Bundles;
using AssetRipper.Export.PrimaryContent.Models;
using AssetRipper.Export.Tests.Models;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A mesh or texture that cannot be converted does not take the GLB file of the whole scene with it.
/// </summary>
internal class ModelPartTests
{
	private static readonly Vector3[] Triangle = [new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)];

	/// <summary>
	/// The mesh names a vertex that it does not have.
	/// </summary>
	[Test]
	public async Task SceneIsExportedWithoutADamagedMesh()
	{
		ModelTestGame game = new();
		IMesh damaged = game.CreateMesh("Damaged", ModelTestGame.CreateTriangles(Triangle));
		damaged.IndexBuffer = [99, 0, 0, 0, .. damaged.IndexBuffer.Skip(4)];
		game.AddMesh(game.CreateObject("First with it"), damaged);
		game.AddMesh(game.CreateObject("Second with it"), damaged);
		game.AddMesh(game.CreateObject("Without it"), game.CreateMesh("Intact", ModelTestGame.CreateTriangles(Triangle)));
		game.CreateScene("Main");

		VirtualFileSystem fileSystem = game.Export();

		ModelRoot model = ModelTestGame.ReadModel(fileSystem, "Main");
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', model.LogicalNodes.Select(node => $"{node.Name}: {node.Mesh is not null}"))).IsEqualTo("First with it: False Second with it: False Without it: True");
			await Assert.That(GetSkipped(game).Count(text => text.Contains("could not be added to a model file", StringComparison.Ordinal))).IsEqualTo(1);
			await Assert.That(GetSkipped(game).Any(text => text.StartsWith("Mesh 'Damaged' (path ID 1)", StringComparison.Ordinal))).IsTrue();
		}
	}

	/// <summary>
	/// The damaged texture has only a quarter of its pixels.
	/// </summary>
	[Test]
	public async Task SceneIsExportedWithoutADamagedTexture()
	{
		ModelTestGame game = new();
		ITexture2D texture = game.Collection.CreateTexture2D();
		texture.Name = "Damaged";
		texture.Format_C28E = TextureFormat.RGBA32;
		texture.Width_C28 = 4;
		texture.Height_C28 = 4;
		texture.ImageCount_C28 = 1;
		texture.ImageData_C28 = new byte[16];
		IMaterial material = game.Collection.CreateMaterial();
		material.Name = "Material";
		material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew().Key = "_MainTex";
		material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.GetPair(0).Value.Texture.SetAsset(game.Collection, texture);
		IMeshRenderer renderer = game.AddMesh(game.CreateObject("Object"), game.CreateMesh("Intact", ModelTestGame.CreateTriangles(Triangle)));
		renderer.Materials_C25P.Add(material);
		game.CreateScene("Main");

		VirtualFileSystem fileSystem = game.Export();

		Node node = ModelTestGame.ReadModel(fileSystem, "Main").LogicalNodes.Single();
		using (Assert.Multiple())
		{
			await Assert.That(node.Mesh.Primitives.Single().Material.Name).IsEqualTo("Material");
			await Assert.That(GetSkipped(game).Any(text => text.StartsWith("Texture2D 'Damaged' (path ID 1)", StringComparison.Ordinal) && text.Contains("could not be converted for a model file", StringComparison.Ordinal))).IsTrue();
		}
	}

	/// <summary>
	/// Such values are finite, but the place of the object in the scene can be too large for a float.
	/// </summary>
	[Test]
	[Arguments(2e19f, 1f)]
	[Arguments(2e19f, 3e20f)]
	[Arguments(float.MaxValue, float.MaxValue)]
	public async Task SceneIsExportedWithAnObjectThatIsVeryFarAway(float position, float scale)
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Rock", ModelTestGame.CreateTriangles(Triangle));
		ITransform far = game.CreateObject("Far", null, new Vector3(position, 0, 0), null, new Vector3(scale));
		game.AddMesh(far, mesh);
		game.AddMesh(game.CreateObject("Farther", far, new Vector3(position, 0, 0)), mesh);
		game.AddMesh(game.CreateObject("Near"), mesh);
		game.CreateScene("Main");

		VirtualFileSystem fileSystem = game.Export();

		ModelRoot model = ModelTestGame.ReadModel(fileSystem, "Main");
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', model.LogicalNodes.Select(node => node.Name))).IsEqualTo("Far Farther Near");
			await Assert.That(model.LogicalNodes.Single(node => node.Name == "Near").Mesh).IsNotNull();
		}
	}

	[Test]
	public async Task ModelThatCannotBeWrittenIsReported()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Rock", ModelTestGame.CreateTriangles(Triangle));

		bool exported = new GlbMeshExporter(false).Export(mesh, "/output/Rock.glb", new UnreliableFileSystem());

		string text = GetSkipped(game).Single();
		using (Assert.Multiple())
		{
			await Assert.That(exported).IsFalse();
			await Assert.That(text).StartsWith("Model 'Rock.glb' in ").And.Contains("could not be written as a GLB file: An unexpected error occurred");
			await Assert.That(text).DoesNotContain("\n").Because("the stack trace belongs into the log");
		}
	}

	private static string[] GetSkipped(ModelTestGame game)
	{
		return SkipReport.ForExport((GameBundle)game.Collection.Bundle).GetItems().Select(item => item.ToString()).ToArray();
	}
}
