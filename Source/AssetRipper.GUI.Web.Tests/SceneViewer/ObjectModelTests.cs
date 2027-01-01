using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// Saving an object from the scene viewer, in both ways.
/// </summary>
internal class ObjectModelTests
{
	private static readonly MeshData Shape = new([default, new(0, 2, 0), new(1, 0, 0)], null, null, null, null, null, null, null, null, null, null, null, null, null,
		[0, 1, 2], [new(0, 0, 0, 3, 1, 3, MeshTopology.Triangles, default)]);

	[Test]
	public async Task TheFileIsADownloadWithTheNameOfTheObject()
	{
		ViewerTestGame game = new();
		game.AddToScene("Child", game.AddToScene("a/b:c"));
		string token = await OpenAsync(game);

		ViewerAnswer answer = await AskAsync(game, token, 0, false);

		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(200);
			await Assert.That(answer.Response.ContentType).IsEqualTo("model/gltf-binary");
			await Assert.That(answer.Response.ContentLength).IsEqualTo(answer.Body.Length);
			await Assert.That(answer.Response.Headers.ContentDisposition.ToString()).StartsWith("attachment;").And.Contains("a_b_c.glb");
			await Assert.That(answer.Response.Headers.ContainsKey(SceneViewerEndpoints.NoteHeader)).IsFalse();
			await Assert.That(ReadJson(answer)).Contains("\"a/b:c\"").And.Contains("\"Child\"").And.Contains("\"Shape\"");
		}
	}

	[Test]
	public async Task AnObjectWithoutMeshesIsASentence()
	{
		ViewerTestGame game = new();
		game.AddToScene("Child", game.AddToScene("House"));
		string token = await OpenAsync(game);

		ViewerAnswer answer = await AskAsync(game, token, 1, false);

		await Assert.That((answer.StatusCode, answer.Text)).IsEqualTo((500, "This object has nothing that can be saved."));
	}

	[Test]
	public async Task TheWholeObjectStartsAtTheTopAndHasItsSkeleton()
	{
		ViewerTestGame game = new();
		ITransform character = game.AddToScene("Character");
		ITransform bone = game.AddToScene("Bone", character);
		ITransform body = game.AddToScene("Body", character);
		ISkinnedMeshRenderer renderer = ViewerTestGame.AddComponent(body, ClassIDType.SkinnedMeshRenderer, game.SceneAssets.CreateSkinnedMeshRenderer());
		renderer.Enabled = true;
		renderer.MeshP = CreateMesh(game, Shape with { Skin = [new(1, 0, 0, 0, 0, 0, 0, 0), new(1, 0, 0, 0, 0, 0, 0, 0), new(1, 0, 0, 0, 0, 0, 0, 0)], BindPose = [Matrix4x4.Identity] });
		renderer.BonesP.Add(bone);
		string token = await OpenAsync(game);

		ViewerAnswer whole = await AskAsync(game, token, 2, true);
		ViewerAnswer one = await AskAsync(game, token, 0, false);

		using (Assert.Multiple())
		{
			await Assert.That(whole.StatusCode).IsEqualTo(200).Because(whole.Text);
			await Assert.That(whole.Response.Headers.ContentDisposition.ToString()).Contains("Character.glb");
			await Assert.That(whole.Response.Headers.ContainsKey(SceneViewerEndpoints.NoteHeader)).IsFalse();
			await Assert.That(ReadJson(whole)).Contains("\"skins\"");
			await Assert.That(ReadJson(one)).DoesNotContain("\"skins\"");
		}
	}

	/// <summary>
	/// The mesh has fewer indices than its submesh says, and that ends the export with skeletons.
	/// </summary>
	[Test]
	public async Task WithoutSkeletonsTheNoteSaysSo()
	{
		ViewerTestGame game = new();
		ITransform character = game.AddToScene("Character");
		ViewerTestGame.AddComponent(character, ClassIDType.MeshFilter, game.SceneAssets.CreateMeshFilter()).MeshP = CreateMesh(game, Shape with { SubMeshes = [Shape.SubMeshes[0] with { IndexCount = 300 }] });
		ViewerTestGame.AddComponent(character, ClassIDType.MeshRenderer, game.SceneAssets.CreateMeshRenderer());
		string token = await OpenAsync(game);

		ViewerAnswer answer = await AskAsync(game, token, 0, true);

		string note = answer.Response.Headers[SceneViewerEndpoints.NoteHeader].ToString();
		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(200).Because(answer.Text);
			await Assert.That(note).DoesNotContain(" ").Because("a header is ASCII, and names can be anything");
			await Assert.That(Uri.UnescapeDataString(note)).IsEqualTo("The skeletons and animations could not be saved. The characters have the pose of the scene.");
			await Assert.That(ReadJson(answer)).Contains("\"Shape\"");
		}
	}

	[Test]
	[Arguments("Chairs (13)", "Chairs (13).glb")]
	[Arguments("a/b:c", "a_b_c.glb")]
	[Arguments("", "Object.glb")]
	[Arguments(" ", "Object.glb")]
	[Arguments("line\r\nX-Header: 1", "line__X-Header_ 1.glb")]
	public async Task TheNameOfTheDownloadIsSafe(string name, string expected)
	{
		await Assert.That(ObjectModel.GetFileName(name)).IsEqualTo(expected);
	}

	[Test]
	public async Task ALongNameIsCut()
	{
		await Assert.That(ObjectModel.GetFileName(new string('a', 2_000_000))).IsEqualTo($"{new string('a', 100)}.glb");
	}

	private static Task<ViewerAnswer> AskAsync(ViewerTestGame game, string token, int index, bool whole)
	{
		return ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteModelAsync, ("Token", token), ("Index", index.ToString()), ("Whole", whole ? "1" : "0"));
	}

	/// <summary>
	/// The JSON part of a GLB file.
	/// </summary>
	private static string ReadJson(ViewerAnswer answer)
	{
		return Encoding.UTF8.GetString(answer.Body, 20, BinaryPrimitives.ReadInt32LittleEndian(answer.Body.AsSpan(12)));
	}

	/// <summary>
	/// Opens the scene of the game with a description in which the first object draws a triangle.
	/// </summary>
	private static async Task<string> OpenAsync(ViewerTestGame game)
	{
		ViewerScene scene = await game.Viewer.GetSceneAsync(game.Scene);
		string token = ViewerScene.CreateToken();
		ArrayBufferWriter<byte> output = new();
		ViewerFormat.WriteStart(output);
		ViewerFormat.WriteSection(output, ViewerSection.Header, """{"materials":[],"textures":[],"groups":[[0,0,1,1,-1,0,0,0,-1]],"missing":[]}"""u8);
		ViewerFormat.WriteSection(output, ViewerSection.Worlds, MemoryMarshal.AsBytes<float>(Enumerable.Repeat(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, scene.Objects.Count).SelectMany(row => row).ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.Instances, MemoryMarshal.AsBytes<int>([0, 0]));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceColors, MemoryMarshal.AsBytes<uint>([uint.MaxValue]));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceFlags, [0]);
		await game.Viewer.GetSceneAsync(new object(), () => new ViewerScene()
		{
			Name = scene.Name,
			Token = token,
			Objects = scene.Objects,
			Parents = scene.Parents,
			Meshes = [new ShapeGeometry()],
			Textures = [],
			Chunks = [[0]],
			Description = output.WrittenSpan.ToArray(),
			Drawable = new HashSet<IRenderer>(),
			LowerDetails = new HashSet<IRenderer>(),
		});
		return token;
	}

	private static IMesh CreateMesh(ViewerTestGame game, MeshData data)
	{
		IMesh mesh = game.Assets.CreateMesh();
		mesh.Name = "Body";
		VertexDataBlob blob = VertexDataBlob.Create(data, mesh.Collection.Version, mesh.Collection.EndianType);
		mesh.VertexData.Data = blob.Data;
		mesh.VertexData.VertexCount = (uint)blob.VertexCount;
		mesh.VertexData.Channels!.Clear();
		foreach (ChannelInfo channel in blob.Channels)
		{
			mesh.VertexData.Channels.AddNew().CopyValues(channel);
		}
		mesh.SetIndexFormat(IndexFormat.UInt32);
		mesh.IndexBuffer = data.ProcessedIndexBuffer.SelectMany(BitConverter.GetBytes).ToArray();
		data.SubMeshes[0].CopyTo(mesh.SubMeshes.AddNew(), IndexFormat.UInt32);
		foreach (Matrix4x4 bindPose in data.BindPose ?? [])
		{
			mesh.BindPose.AddNew().CopyValues(bindPose);
		}
		return mesh;
	}

	private sealed record class ShapeGeometry : GeometrySource
	{
		public override string Name => "Shape";

		public override long EstimatedSize => 0;

		public override (Vector3 Center, Vector3 Extent) EstimatedBounds => default;

		public override bool TryRead(out MeshData data)
		{
			data = Shape;
			return true;
		}
	}
}
