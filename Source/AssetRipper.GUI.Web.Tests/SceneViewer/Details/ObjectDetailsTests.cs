using AssetRipper.Assets.Generics;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Buffers;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.SceneViewer.Details;

/// <summary>
/// The answer about one object, without the fields of its scripts.
/// </summary>
internal class ObjectDetailsTests
{
	[Test]
	public async Task ObjectKnowsItsPlaceInTheScene()
	{
		ViewerTestGame game = new();
		game.AddToScene("Sky");
		ITransform house = game.AddToScene("House");
		ITransform door = game.AddToScene("Door", game.AddToScene("Floor", house));
		door.GameObject_C4P!.Layer = 5;
		door.GameObject_C4P.TagString = "Exit";

		JsonElement details = await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 3);
		JsonElement top = await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 0);

		using (Assert.Multiple())
		{
			await Assert.That(details.GetProperty("index").GetInt32()).IsEqualTo(3);
			await Assert.That(details.GetProperty("name").GetString()).IsEqualTo("Door");
			await Assert.That(details.GetProperty("ancestors").GetRawText()).IsEqualTo("[1,2]").Because("the object at the top comes first");
			await Assert.That(details.GetProperty("root").GetRawText()).IsEqualTo("{\"index\":1,\"name\":\"House\",\"skinned\":false}");
			await Assert.That(details.GetProperty("layer").GetInt32()).IsEqualTo(5);
			await Assert.That(details.GetProperty("tag").GetString()).IsEqualTo("Exit");
			await Assert.That(details.GetProperty("url").GetString()).IsEqualTo($"/Assets/View?Path={door.GameObject_C4P.GetPath().ToJson().ToUrl()}");
			await Assert.That(details.GetProperty("mesh").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(details.GetProperty("materials").GetArrayLength()).IsEqualTo(0);
			await Assert.That(top.GetProperty("ancestors").GetArrayLength()).IsEqualTo(0);
			await Assert.That(top.GetProperty("root").GetProperty("index").GetInt32()).IsEqualTo(0);
			await Assert.That(top.GetProperty("tag").GetString()).IsEqualTo("Untagged");
		}
	}

	[Test]
	[Arguments("", null)]
	[Arguments("object off", "off")]
	[Arguments("parent off", "parent")]
	[Arguments("both off", "off")]
	[Arguments("renderer off", "renderer")]
	[Arguments("lower detail", "detail")]
	[Arguments("only a shadow", "shadow")]
	[Arguments("lower detail and only a shadow", "shadow")]
	[Arguments("renderer off and only a shadow", "renderer")]
	[Arguments("no mesh", "nothing")]
	[Arguments("only lines", "nothing")]
	[Arguments("no renderer", "nothing")]
	[Arguments("no material", "nothing")]
	[Arguments("mask", "nothing")]
	[Arguments("particles", "nothing")]
	[Arguments("screen canvas", "nothing")]
	[Arguments("world canvas", null)]
	[Arguments("world canvas on the screen", "nothing")]
	public async Task HiddenObjectSaysWhy(string flaw, string? expected)
	{
		ViewerTestGame game = new();
		ITransform top = game.AddToScene("Top");
		ITransform house = game.AddToScene("House", top);
		ITransform door = game.AddToScene("Door", house);
		IRenderer renderer;
		if (flaw is "particles")
		{
			renderer = ViewerTestGame.AddComponent(door, ClassIDType.ParticleSystemRenderer, game.SceneAssets.CreateParticleSystemRenderer());
		}
		else
		{
			ViewerTestGame.AddComponent(door, ClassIDType.MeshFilter, game.SceneAssets.CreateMeshFilter()).MeshP = flaw is "no mesh" ? null : CreateMesh(game, flaw is "only lines" ? MeshTopology.Lines : MeshTopology.Triangles);
			renderer = flaw is "no renderer" ? game.Assets.CreateMeshRenderer() : ViewerTestGame.AddComponent(door, ClassIDType.MeshRenderer, game.SceneAssets.CreateMeshRenderer());
		}
		if (flaw is not "no material")
		{
			renderer.Materials_C25P.Add(flaw is "mask" ? CreateMask(game) : null);
		}
		renderer.Enabled_C25 = !flaw.Contains("renderer off", StringComparison.Ordinal);
		if (flaw.Contains("only a shadow", StringComparison.Ordinal))
		{
			renderer.CastShadows_C25_Byte = (byte)ShadowCastingMode.ShadowsOnly;
		}
		door.GameObject_C4P!.SetIsActive(flaw is not ("object off" or "both off"));
		house.GameObject_C4P!.SetIsActive(flaw is not ("parent off" or "both off"));
		if (flaw is "screen canvas" or "world canvas")
		{
			AddCanvas(game, house, flaw is "screen canvas" ? RenderMode_2.ScreenSpaceOverlay : RenderMode_2.WorldSpace);
		}
		else if (flaw is "world canvas on the screen")
		{
			AddCanvas(game, top, RenderMode_2.ScreenSpaceCamera);
			AddCanvas(game, house, RenderMode_2.WorldSpace);
		}
		ViewerScene scene = await CreateSceneAsync(game, [], flaw.Contains("lower detail", StringComparison.Ordinal) ? [renderer] : []);

		JsonElement details = await ReadAsync(game, scene, 2);

		using (Assert.Multiple())
		{
			await Assert.That(details.GetProperty("why").GetString()).IsEqualTo(expected);
			await Assert.That(details.GetProperty("on").GetBoolean()).IsEqualTo(flaw is not ("object off" or "parent off" or "both off"));
		}
	}

	/// <summary>
	/// A mesh of which the description of the scene knows that there is something to draw.
	/// </summary>
	private static IMesh CreateMesh(ViewerTestGame game, MeshTopology topology)
	{
		IMesh mesh = game.Assets.CreateMesh();
		mesh.VertexData.VertexCount = 3;
		AddSubMesh(mesh, topology, 6);
		return mesh;
	}

	/// <summary>
	/// A material that writes no color.
	/// </summary>
	private static IMaterial CreateMask(ViewerTestGame game)
	{
		IShader shader = game.Assets.CreateShader();
		shader.ParsedForm!.SubShaders.AddNew().Passes.AddNew();
		IMaterial mask = game.Assets.CreateMaterial();
		mask.Shader_C21P = shader;
		return mask;
	}

	[Test]
	public async Task ComponentsAreThereInTheirOrderAlsoWhenOneIsMissing()
	{
		ViewerTestGame game = new();
		ITransform lamp = game.AddToScene("Lamp");
		ViewerTestGame.AddComponent(lamp, ClassIDType.Light, game.SceneAssets.CreateLight()).Enabled = 0;
		AddMissingComponent(lamp.GameObject_C4P!);
		ViewerTestGame.AddComponent(lamp, ClassIDType.AudioSource, game.SceneAssets.CreateAudioSource()).Enabled = 1;

		JsonElement[] components = [.. (await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 0)).GetProperty("components").EnumerateArray()];

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", components.Select(component => component.GetProperty("class").GetString()))).IsEqualTo("Transform, Light, Component, AudioSource");
			await Assert.That(string.Join(", ", components.Select(component => component.GetProperty("on").GetBoolean()))).IsEqualTo("True, False, True, True");
			await Assert.That(components[2].GetProperty("problem").GetString()).IsEqualTo("This component is not in the loaded files.");
			await Assert.That(components[1].GetProperty("problem").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(components[1].GetProperty("fields").EnumerateArray().Select(field => field.GetProperty("n").GetString())).Contains("m_Intensity");
			await Assert.That(components.All(component => component.GetProperty("url").GetString()!.StartsWith("/Assets/View?Path=", StringComparison.Ordinal))).IsTrue();
			await Assert.That(components.Any(component => component.TryGetProperty("script", out _))).IsFalse();
		}
	}

	[Test]
	public async Task MeshAndMaterialsAreCounted()
	{
		ViewerTestGame game = new();
		ITransform chair = game.AddToScene("Chair");
		IMesh mesh = game.Assets.CreateMesh();
		mesh.Name = "Chair mesh";
		mesh.VertexData.VertexCount = 120;
		AddSubMesh(mesh, MeshTopology.Triangles, 30);
		AddSubMesh(mesh, MeshTopology.TriangleStrip, 6);
		AddSubMesh(mesh, MeshTopology.Quads, 8);
		AddSubMesh(mesh, MeshTopology.Lines, 100);
		IShader shader = game.Assets.CreateShader();
		shader.Name = "World";
		ITexture2D texture = game.Assets.CreateTexture2D();
		texture.Name = "Noise1";
		IMaterial wood = game.Assets.CreateMaterial();
		wood.Name = "M_Wood";
		wood.Shader_C21P = shader;
		AddTexture(wood, "_Detail", texture);
		AddTexture(wood, "_Empty", null);
		IMaterial plain = game.Assets.CreateMaterial();
		plain.Name = "M_Plain";
		ViewerTestGame.AddComponent(chair, ClassIDType.MeshFilter, game.SceneAssets.CreateMeshFilter()).MeshP = mesh;
		IMeshRenderer renderer = ViewerTestGame.AddComponent(chair, ClassIDType.MeshRenderer, game.SceneAssets.CreateMeshRenderer());
		renderer.MaterialsP.Add(wood);
		renderer.MaterialsP.Add(null);
		renderer.MaterialsP.Add(plain);

		JsonElement details = await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 0);

		JsonElement[] materials = [.. details.GetProperty("materials").EnumerateArray()];
		JsonElement[] textures = [.. materials[0].GetProperty("textures").EnumerateArray()];
		using (Assert.Multiple())
		{
			await Assert.That(details.GetProperty("mesh").GetProperty("name").GetString()).IsEqualTo("Chair mesh");
			await Assert.That(details.GetProperty("mesh").GetProperty("vertices").GetInt32()).IsEqualTo(120);
			await Assert.That(details.GetProperty("mesh").GetProperty("triangles").GetInt32()).IsEqualTo(10 + 4 + 4);
			await Assert.That(string.Join(", ", materials.Select(material => material.GetProperty("name").GetString()))).IsEqualTo("M_Wood, M_Plain");
			await Assert.That(materials[0].GetProperty("shader").GetProperty("name").GetString()).IsEqualTo("World");
			await Assert.That(materials[0].GetProperty("color").GetArrayLength()).IsEqualTo(4);
			await Assert.That(textures.Select(link => $"{link.GetProperty("property").GetString()}: {link.GetProperty("name").GetString()}")).IsEquivalentTo((string[])["_Detail: Noise1"]);
			await Assert.That(materials[1].GetProperty("shader").ValueKind).IsEqualTo(JsonValueKind.Null).Because("this material has none");
		}
	}

	/// <summary>
	/// The mesh has one triangle with the layer 2 and one with the layer 5, and the material still has another number.
	/// </summary>
	[Test]
	[Arguments(1, "Atlas [2, 5]")]
	[Arguments(0, "Atlas [6]")]
	public async Task TheLayersOfATextureArrayAreTheOnesOnTheObject(int source, string expected)
	{
		ViewerTestGame game = new();
		ITransform room = game.AddToScene("Room");
		IMesh mesh = game.Assets.CreateMesh();
		mesh.VertexData.VertexCount = 6;
		mesh.VertexData.Channels!.Clear();
		for (int i = 0; i < 14; i++)
		{
			ChannelInfo channel = mesh.VertexData.Channels.AddNew();
			// Three numbers for the position, and behind them four for the first texture coordinate.
			channel.Dimension = (byte)(i == 0 ? 3 : i == 4 ? 4 : 0);
			channel.Offset = (byte)(i == 4 ? 12 : 0);
		}
		mesh.VertexData.Data = Enumerable.Range(0, 6).SelectMany(static i => (float[])[i, i % 2, 0, 0, 0, i < 3 ? 2 : 5, 1]).SelectMany(BitConverter.GetBytes).ToArray();
		mesh.SetIndexFormat(IndexFormat.UInt16);
		mesh.IndexBuffer = [0, 0, 1, 0, 2, 0, 3, 0, 4, 0, 5, 0];
		AddSubMesh(mesh, MeshTopology.Triangles, 6);
		ITexture2DArray atlas = game.Assets.CreateTexture2DArray();
		atlas.Name = "Atlas";
		atlas.Depth = 8;
		atlas.Format = (int)GraphicsFormat.RGBA_BC7_SRGB;
		IMaterial wood = game.Assets.CreateMaterial();
		AddTexture(wood, "_MainTex", atlas);
		wood.SavedProperties_C21.Floats_AssetDictionary_Utf8String_Single!.Add("_MainTexSlice", 6);
		wood.SavedProperties_C21.Floats_AssetDictionary_Utf8String_Single!.Add("_MainTexSliceSource", source);
		ViewerTestGame.AddComponent(room, ClassIDType.MeshFilter, game.SceneAssets.CreateMeshFilter()).MeshP = mesh;
		ViewerTestGame.AddComponent(room, ClassIDType.MeshRenderer, game.SceneAssets.CreateMeshRenderer()).MaterialsP.Add(wood);

		JsonElement details = await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 0);

		await Assert.That(details.GetProperty("materials")[0].GetProperty("textures")[0].GetProperty("name").GetString()).IsEqualTo(expected);
	}

	/// <summary>
	/// A character can also have several layers of a texture array.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task SkinnedMeshBelowTheTopIsFound(bool hasLayers)
	{
		ViewerTestGame game = new();
		ITransform hero = game.AddToScene("Hero");
		ITransform body = game.AddToScene("Body", hero);
		game.AddToScene("Stone");
		ISkinnedMeshRenderer renderer = ViewerTestGame.AddComponent(body, ClassIDType.SkinnedMeshRenderer, game.SceneAssets.CreateSkinnedMeshRenderer());
		renderer.MeshP = CreateMesh(game, MeshTopology.Triangles);
		renderer.MeshP.Name = "Body mesh";
		renderer.Enabled = true;
		renderer.MaterialsP.Add(null);
		PosedGeometry geometry = new(renderer);
		ViewerScene scene = await CreateSceneAsync(game, [hasLayers ? new LayeredGeometry(geometry, renderer.MeshP, 0) : geometry], []);

		JsonElement details = await ReadAsync(game, scene, 1);
		JsonElement stone = await ReadAsync(game, scene, 2);

		using (Assert.Multiple())
		{
			await Assert.That(details.GetProperty("root").GetProperty("skinned").GetBoolean()).IsTrue();
			await Assert.That(details.GetProperty("mesh").GetProperty("name").GetString()).IsEqualTo("Body mesh");
			await Assert.That(details.GetProperty("why").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(stone.GetProperty("root").GetProperty("skinned").GetBoolean()).IsFalse();
		}
	}

	[Test]
	[Arguments(true, 1f, null)]
	[Arguments(false, 1f, "nothing")]
	[Arguments(true, 0f, "nothing")]
	public async Task SpriteIsDrawnWhenItHasAPictureAndASize(bool hasSprite, float width, string? expected)
	{
		ViewerTestGame game = new();
		ISpriteRenderer renderer = ViewerTestGame.AddComponent(game.AddToScene("Ship"), ClassIDType.SpriteRenderer, game.SceneAssets.CreateSpriteRenderer());
		renderer.Enabled = true;
		renderer.SpriteP = hasSprite ? game.Assets.CreateSprite() : null;
		renderer.DrawModeE = SpriteDrawMode.Sliced;
		renderer.Size!.SetValues(width, 1);

		JsonElement details = await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 0);

		await Assert.That(details.GetProperty("why").GetString()).IsEqualTo(expected);
	}

	/// <summary>
	/// A name of millions of characters would make every click slow.
	/// </summary>
	[Test]
	public async Task LongNameIsCutLikeInTheTree()
	{
		ViewerTestGame game = new();
		game.AddToScene(new string('x', 2_000_000));

		JsonElement details = await ReadAsync(game, await game.Viewer.GetSceneAsync(game.Scene), 0);

		using (Assert.Multiple())
		{
			await Assert.That(details.GetProperty("name").GetString()!.Length).IsEqualTo(300);
			await Assert.That(details.GetProperty("root").GetProperty("name").GetString()!.Length).IsEqualTo(300);
		}
	}

	internal static async Task<JsonElement> ReadAsync(ViewerTestGame game, ViewerScene scene, int index, IAssemblyManager? manager = null)
	{
		ArrayBufferWriter<byte> output = new();
		await using (Utf8JsonWriter writer = new(output))
		{
			ObjectDetailsWriter.Write(writer, scene, index, manager ?? game.GameData.AssemblyManager);
		}
		using JsonDocument json = JsonDocument.Parse(output.WrittenMemory);
		return json.RootElement.Clone();
	}

	/// <summary>
	/// Makes a scene with the objects of the game and with meshes and detail levels that the test chooses.
	/// </summary>
	private static async Task<ViewerScene> CreateSceneAsync(ViewerTestGame game, IReadOnlyList<GeometrySource> meshes, HashSet<IRenderer> lowerDetails)
	{
		ViewerScene scene = await game.Viewer.GetSceneAsync(game.Scene);
		return new ViewerScene()
		{
			Name = scene.Name,
			Token = scene.Token,
			Objects = scene.Objects,
			Parents = scene.Parents,
			Meshes = meshes,
			Textures = [],
			Chunks = [],
			Description = [],
			Drawable = scene.Drawable,
			LowerDetails = lowerDetails,
		};
	}

	/// <summary>
	/// Adds a pointer to an asset that is not there.
	/// </summary>
	private static void AddMissingComponent(IGameObject gameObject)
	{
		EndianSpanReader reader = new([0, 0, 0, 0, 210, 4, 0, 0, 0, 0, 0, 0], EndianType.LittleEndian);
		gameObject.Components.AddNew().Component.ReadRelease(ref reader);
	}

	private static void AddCanvas(ViewerTestGame game, ITransform transform, RenderMode_2 mode)
	{
		ICanvas canvas = ViewerTestGame.AddComponent(transform, ClassIDType.Canvas, game.SceneAssets.CreateCanvas());
		canvas.RenderModeE = mode;
	}

	private static void AddSubMesh(IMesh mesh, MeshTopology topology, uint indexCount)
	{
		ISubMesh subMesh = mesh.SubMeshes.AddNew();
		subMesh.SetTopology(topology);
		subMesh.IndexCount = indexCount;
	}

	private static void AddTexture(IMaterial material, string name, IImageTexture? texture)
	{
		AssetPair<Utf8String, UnityTexEnv_5> pair = material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew();
		pair.Key = name;
		pair.Value.Texture.SetAsset(material.Collection, texture);
	}
}
