using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using StbImageNext;
using System.Numerics;
using TextureWrapMode = SharpGLTF.Schema2.TextureWrapMode;

namespace AssetRipper.Export.Tests.Models.Viewing.Model;

/// <summary>
/// What is in the file of a saved object, and what its note says.
/// </summary>
internal class ObjectContentTests
{
	private const float Tolerance = 0.001f;

	private static readonly MeshData Shape = ModelTestGame.CreateTriangles(default, new(0, 2, 0), new(1, 0, 0)) with { UV0 = [default, new(0, 0.25f), new(1, 0)] };

	[Test]
	public async Task EqualObjectsShareOneMesh()
	{
		ModelTestGame game = new();
		ITransform hall = game.CreateObject("Hall");
		ITransform[] chairs = Enumerable.Range(0, 3).Select(i => game.CreateObject($"Chair{i}", hall)).ToArray();
		SceneTestBuilder scene = new(hall);
		FixedGeometry mesh = new("Chair", Shape);
		int red = scene.AddMaterial(SceneTestBuilder.White.Replace("[1,1,1,1]", "[1,0,0,1]", StringComparison.Ordinal));
		scene.Draw(chairs[0], mesh);
		scene.Draw(chairs[1], mesh);
		scene.Draw(chairs[2], chairs[2], mesh, uint.MaxValue, (0, red));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		using (Assert.Multiple())
		{
			await Assert.That(saved.GetTriangles().Count).IsEqualTo(3);
			await Assert.That(saved.Content.LogicalMeshes.Count).IsEqualTo(2).Because("the last one has another material");
			await Assert.That(saved.Content.LogicalMeshes[0].Name).IsEqualTo("Chair");
			await Assert.That(saved.Note).IsNull();
		}
	}

	/// <summary>
	/// The first submesh is not used, and the second one has two materials.
	/// </summary>
	[Test]
	public async Task EverySubmeshHasItsMaterial()
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		MeshData data = ModelTestGame.CreateTriangles(default, new(0, 2, 0), new(1, 0, 0), new(5, 0, 0), new(5, 2, 0), new(6, 0, 0));
		data = data with { SubMeshes = [data.SubMeshes[0] with { IndexCount = 3 }, data.SubMeshes[0] with { FirstIndex = 3, IndexCount = 3 }] };
		SceneTestBuilder scene = new(chair);
		int red = scene.AddMaterial(SceneTestBuilder.White.Replace("White", "Red", StringComparison.Ordinal));
		scene.Draw(chair, chair, new FixedGeometry("Chair", data), uint.MaxValue, (1, red), (1, -1));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		MeshPrimitive[] parts = saved.Content.LogicalMeshes.Single().Primitives.ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(parts.Select(part => part.Material.Name)).IsEquivalentTo(new[] { "Red", ViewerMaterial.Default.Name });
			await Assert.That(parts.All(part => part.GetVertexAccessor("POSITION").AsVector3Array().All(position => position.X <= -5))).IsTrue();
		}
	}

	[Test]
	public async Task OnlyTheBestVersionIsSaved()
	{
		ModelTestGame game = new();
		ITransform tree = game.CreateObject("Tree");
		ITransform near = game.CreateObject("Near", tree);
		ITransform far = game.CreateObject("Far", tree);
		SceneTestBuilder scene = new(tree);
		scene.Draw(near, new FixedGeometry("Near", Shape));
		scene.Draw(far, new FixedGeometry("Far", Shape));
		scene.SetFlags(far, ViewerInstanceFlags.LowerDetail);
		ViewerScene built = scene.Build();

		SavedObject all = SavedObject.Save(built, scene.IndexOf(tree));
		SavedObject farOnly = SavedObject.Save(built, scene.IndexOf(far));

		using (Assert.Multiple())
		{
			await Assert.That(all.Content.LogicalMeshes.Single().Name).IsEqualTo("Near");
			await Assert.That(all.Note).IsEqualTo("One version with less detail was left out.");
			await Assert.That(farOnly.Content.LogicalMeshes.Single().Name).IsEqualTo("Far").Because("somebody selected exactly this one");
			await Assert.That(farOnly.Note).IsNull();
		}
	}

	/// <summary>
	/// Games put a simple shape at the place of a character that is only there for the shadow.
	/// </summary>
	[Test]
	public async Task SomethingThatOnlyCastsAShadowIsNotSaved()
	{
		ModelTestGame game = new();
		ITransform body = game.CreateObject("Body");
		ITransform shadow = game.CreateObject("Shadow", body);
		SceneTestBuilder scene = new(body);
		scene.Draw(body, new FixedGeometry("Body", Shape));
		scene.Draw(shadow, new FixedGeometry("Shadow", Shape));
		scene.SetFlags(shadow, ViewerInstanceFlags.OnlyShadow);
		ViewerScene built = scene.Build();

		SavedObject all = SavedObject.Save(built, scene.IndexOf(body));
		SavedObject shadowOnly = SavedObject.Save(built, scene.IndexOf(shadow));

		using (Assert.Multiple())
		{
			await Assert.That(all.Content.LogicalMeshes.Single().Name).IsEqualTo("Body");
			await Assert.That(all.Note).IsEqualTo("One object that only casts a shadow was left out.");
			await Assert.That(shadowOnly.Content.LogicalMeshes.Single().Name).IsEqualTo("Shadow").Because("somebody selected exactly this one");
		}
	}

	[Test]
	public async Task AMeshThatCannotBeReadDoesNotLoseTheOthers()
	{
		ModelTestGame game = new();
		ITransform hall = game.CreateObject("Hall");
		ITransform chair = game.CreateObject("Chair", hall);
		ITransform broken = game.CreateObject("Broken", hall);
		ITransform short1 = game.CreateObject("Short", hall);
		SceneTestBuilder scene = new(hall);
		scene.Draw(chair, new FixedGeometry("Chair", Shape));
		scene.Draw(broken, new FixedGeometry("Broken", null));
		scene.Draw(short1, new FixedGeometry("Short", Shape with { SubMeshes = [Shape.SubMeshes[0] with { IndexCount = 6 }] }));
		scene.AddMissing("terrain", hall);
		scene.AddMissing("text", chair);
		ViewerScene built = scene.Build();

		SavedObject saved = SavedObject.Save(built, 0);
		bool isBrokenSaved = ObjectModelWriter.TryWrite(built, scene.IndexOf(broken), new MemoryStream(), out _, out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(saved.Content.LogicalMeshes.Single().Name).IsEqualTo("Chair");
			await Assert.That(saved.Note).IsEqualTo("2 meshes could not be read and are missing. The viewer cannot draw everything, so this is not in the file: terrain, texts.");
			await Assert.That(isBrokenSaved).IsFalse();
			await Assert.That(error).IsEqualTo("The meshes of this object could not be read.");
		}
	}

	[Test]
	public async Task AnObjectWithoutMeshesIsNotAnEmptyFile()
	{
		ModelTestGame game = new();
		ITransform hall = game.CreateObject("Hall");
		ITransform sound = game.CreateObject("Sound", hall);
		SceneTestBuilder scene = new(hall);
		scene.Draw(hall, new FixedGeometry("Hall", Shape));
		using MemoryStream stream = new();

		bool isSaved = ObjectModelWriter.TryWrite(scene.Build(), scene.IndexOf(sound), stream, out string? note, out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsFalse();
			await Assert.That(error).IsEqualTo("This object has nothing that can be saved.");
			await Assert.That(note).IsNull();
			await Assert.That(stream.Length).IsEqualTo(0);
		}
	}

	/// <summary>
	/// A web request has a small stack, so this runs on one of the same size.
	/// </summary>
	[Test]
	[Arguments(ObjectModelWriter.MaxDepth, false, true)]
	[Arguments(ObjectModelWriter.MaxDepth, true, true)]
	[Arguments(ObjectModelWriter.MaxDepth + 1, false, false)]
	[Arguments(ObjectModelWriter.MaxDepth + 1, true, false)]
	public async Task ADeepHierarchyDoesNotOverflowTheStack(int depth, bool whole, bool expected)
	{
		ModelTestGame game = new();
		ITransform[] steps = new ITransform[depth];
		for (int i = 0; i < depth; i++)
		{
			steps[i] = game.CreateObject("Step", i == 0 ? null : steps[i - 1], Vector3.UnitY);
		}
		SceneTestBuilder scene = new(steps[0]);
		scene.Draw(steps[^1], new FixedGeometry("Step", Shape));
		ViewerScene built = scene.Build();
		bool isSaved = false;
		string? error = null;
		using MemoryStream stream = new();
		const int StackSize = 1 << 20;

		Thread thread = new(() => isSaved = whole
			? ObjectModelWriter.TryWriteWhole(built, depth / 2, stream, out _, out error)
			: ObjectModelWriter.TryWrite(built, depth / 2, stream, out _, out error), StackSize);
		thread.Start();
		thread.Join();

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsEqualTo(expected).Because(error ?? "it was saved");
			await Assert.That(error).IsEqualTo(expected ? null : "The objects are nested too deeply for a file.");
			await Assert.That(stream.Length > 0).IsEqualTo(expected);
		}
	}

	/// <summary>
	/// glTF multiplies vertex colors with the picture, but games keep other values in them. The viewer does not show them either.
	/// </summary>
	[Test]
	public async Task VertexColorsAndTangentsAreNotSaved()
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		SceneTestBuilder scene = new(chair);
		scene.Draw(chair, new FixedGeometry("Chair", Shape with
		{
			Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
			Tangents = [default, default, default],
			Colors = new AssetRipper.Numerics.ColorFloat[3],
		}));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		await Assert.That(saved.Content.LogicalMeshes.Single().Primitives.Single().VertexAccessors.Keys).IsEquivalentTo(new[] { "POSITION", "NORMAL", "TEXCOORD_0" });
	}

	[Test]
	public async Task AMaterialLooksLikeInTheViewer()
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		SceneTestBuilder scene = new(chair);
		int texture = scene.AddTexture(new ViewerTexture(CreateTexture(game), 0, false), 1, 2, true);
		int glass = scene.AddMaterial($$"""{"name":"Glass","shader":"Game/Glass","color":[2,1,0,0.5],"texture":{{texture}},"st":[2,3,0.25,0.5],"blend":[5,10],"cull":0,"depth":false,"cutoff":0,"queue":3000,"unlit":true}""");
		int fence = scene.AddMaterial("""{"name":"Fence","shader":"Game/Fence","color":[1,1,1,1],"texture":-1,"st":[1,1,0,0],"blend":[1,0],"cull":2,"depth":true,"cutoff":0.3,"queue":2450,"unlit":false}""");
		scene.Draw(chair, chair, new FixedGeometry("Chair", Shape), uint.MaxValue, (0, glass), (0, fence));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		SharpGLTF.Schema2.Material glassMaterial = saved.Content.LogicalMaterials.Single(material => material.Name == "Glass");
		SharpGLTF.Schema2.Material fenceMaterial = saved.Content.LogicalMaterials.Single(material => material.Name == "Fence");
		MaterialChannel channel = glassMaterial.FindChannel("BaseColor")!.Value;
		using (Assert.Multiple())
		{
			// 0.5 as stored is 0.214 in linear light, and the brightest channel is 1.
			await Assert.That(Vector4.Distance(channel.Color, new Vector4(1, 0.2140f, 0, 0.5f))).IsLessThan(Tolerance);
			await Assert.That(glassMaterial.Alpha).IsEqualTo(AlphaMode.BLEND);
			await Assert.That(glassMaterial.DoubleSided).IsTrue();
			await Assert.That(glassMaterial.Unlit).IsTrue();
			await Assert.That(channel.TextureSampler.WrapS).IsEqualTo(TextureWrapMode.CLAMP_TO_EDGE);
			await Assert.That(channel.TextureSampler.WrapT).IsEqualTo(TextureWrapMode.MIRRORED_REPEAT);
			await Assert.That(channel.TextureSampler.MagFilter).IsEqualTo(TextureInterpolationFilter.NEAREST);
			await Assert.That(channel.TextureTransform.Scale).IsEqualTo(new Vector2(2, 3));
			await Assert.That(fenceMaterial.Alpha).IsEqualTo(AlphaMode.MASK);
			await Assert.That(fenceMaterial.AlphaCutoff).IsEqualTo(0.3f);
			await Assert.That(fenceMaterial.DoubleSided).IsFalse();
			await Assert.That(fenceMaterial.Unlit).IsFalse();
			await Assert.That(fenceMaterial.FindChannel("MetallicRoughness")!.Value.GetFactor("MetallicFactor")).IsEqualTo(0f);
		}

		// In the game, the second vertex is at 0.25 * 3 + 0.5 = 1.25 from the bottom, which is -0.25 from the top.
		MeshPrimitive part = saved.Content.LogicalMeshes.Single().Primitives.Single(primitive => primitive.Material == glassMaterial);
		int vertex = part.GetVertexAccessor("POSITION").AsVector3Array().ToList().FindIndex(position => position.Y == 2);
		Vector2 stored = part.GetVertexAccessor("TEXCOORD_0").AsVector2Array()[vertex];
		Vector2 seen = stored * channel.TextureTransform.Scale + channel.TextureTransform.Offset;
		await Assert.That(Vector2.Distance(seen, new Vector2(0.25f, -0.25f))).IsLessThan(Tolerance);
	}

	/// <summary>
	/// The first row of a texture is at the bottom in Unity and at the top in the file.
	/// </summary>
	[Test]
	public async Task APictureStandsUpright()
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		SceneTestBuilder scene = new(chair);
		int texture = scene.AddTexture(new ViewerTexture(CreateTexture(game), 0, false));
		int paint = scene.AddMaterial(SceneTestBuilder.White.Replace("\"texture\":-1", $"\"texture\":{texture}", StringComparison.Ordinal));
		scene.Draw(chair, chair, new FixedGeometry("Chair", Shape), uint.MaxValue, (0, paint));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		ImageResult image = ImageResult.FromMemory(saved.Content.LogicalImages.Single().Content.Content.ToArray(), ColorComponents.RedGreenBlueAlpha);
		using (Assert.Multiple())
		{
			await Assert.That((image.Width, image.Height)).IsEqualTo((1, 2));
			await Assert.That(Convert.ToHexString(image.Data)).IsEqualTo("0000FF80" + "FF0000FF").Because("blue is above red");
		}
	}

	/// <summary>
	/// A half of the light is 188 of 255 as a color, and alpha is the same in both.
	/// </summary>
	[Test]
	[Arguments("color", "80808080")]
	[Arguments("linear", "BCBCBC80")]
	[Arguments("hdr", "BCBCBC80")]
	public async Task APictureMadeOfLightIsSavedWithItsColors(string encoding, string expected)
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		SceneTestBuilder scene = new(chair);
		ITexture2D picture = CreateTexture(game);
		picture.ImageData_C28 = [128, 128, 128, 128, 128, 128, 128, 128];
		int texture = scene.AddTexture(new ViewerTexture(picture, 0, false), encoding: encoding);
		int paint = scene.AddMaterial(SceneTestBuilder.White.Replace("\"texture\":-1", $"\"texture\":{texture}", StringComparison.Ordinal));
		scene.Draw(chair, chair, new FixedGeometry("Chair", Shape), uint.MaxValue, (0, paint));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		ImageResult image = ImageResult.FromMemory(saved.Content.LogicalImages.Single().Content.Content.ToArray(), ColorComponents.RedGreenBlueAlpha);
		await Assert.That(Convert.ToHexString(image.Data.AsSpan(0, 4))).IsEqualTo(expected);
	}

	/// <summary>
	/// The other layers are not even read: the file only has the first two of a thousand.
	/// </summary>
	[Test]
	public async Task OnlyTheUsedLayerOfATextureArrayIsSaved()
	{
		ModelTestGame game = new();
		ITransform ground = game.CreateObject("Ground");
		SceneTestBuilder scene = new(ground);
		ITexture2DArray layers = game.Collection.CreateTexture2DArray();
		layers.Name = "Ground";
		layers.Format = (int)GraphicsFormat.R8G8B8A8_UNorm;
		layers.Width = 1;
		layers.Height = 2;
		layers.Depth = 1000;
		layers.MipCount = 1;
		layers.DataSize = 8000;
		layers.ImageData = [0xFF, 0, 0, 0xFF, 0xFF, 0, 0, 0xFF, 0, 0xFF, 0, 0xFF, 0, 0, 0xFF, 0x80];
		int texture = scene.AddTexture(new ViewerTexture(layers, 1, false));
		int grass = scene.AddMaterial(SceneTestBuilder.White.Replace("\"texture\":-1", $"\"texture\":{texture}", StringComparison.Ordinal));
		scene.Draw(ground, ground, new FixedGeometry("Ground", Shape), uint.MaxValue, (0, grass));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		ImageResult image = ImageResult.FromMemory(saved.Content.LogicalImages.Single().Content.Content.ToArray(), ColorComponents.RedGreenBlueAlpha);
		using (Assert.Multiple())
		{
			await Assert.That((image.Width, image.Height)).IsEqualTo((1, 2));
			await Assert.That(Convert.ToHexString(image.Data)).IsEqualTo("0000FF80" + "00FF00FF").Because("blue is above green");
		}
	}

	[Test]
	public async Task ATextureThatCannotBeReadIsInTheNote()
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		SceneTestBuilder scene = new(chair);
		ITexture2D broken = CreateTexture(game);
		broken.ImageData_C28 = [];
		int texture = scene.AddTexture(new ViewerTexture(broken, 0, false));
		int paint = scene.AddMaterial(SceneTestBuilder.White.Replace("\"texture\":-1", $"\"texture\":{texture}", StringComparison.Ordinal));
		scene.Draw(chair, chair, new FixedGeometry("Chair", Shape), uint.MaxValue, (0, paint));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		using (Assert.Multiple())
		{
			await Assert.That(saved.Content.LogicalImages).IsEmpty();
			await Assert.That(saved.GetTriangles().Count).IsEqualTo(1);
			await Assert.That(saved.Note).IsEqualTo("One texture could not be read and is missing.");
		}
	}

	/// <summary>
	/// Two sprites with one material and different colors, and an object without a material.
	/// </summary>
	[Test]
	public async Task ASpriteHasTheColorOfItsRenderer()
	{
		ModelTestGame game = new();
		ITransform[] sprites = [game.CreateObject("Red"), game.CreateObject("Clear")];
		SceneTestBuilder scene = new(sprites);
		FixedGeometry mesh = new("Sprite", Shape);
		scene.Draw(sprites[0], sprites[0], mesh, 0xFF0000FF, (0, 0));
		scene.Draw(sprites[1], sprites[1], mesh, 0x80FFFFFF, (0, 0));
		ViewerScene built = scene.Build();

		Vector4 red = SavedObject.Save(built, 0).Content.LogicalMaterials.Single().FindChannel("BaseColor")!.Value.Color;
		Vector4 clear = SavedObject.Save(built, 1).Content.LogicalMaterials.Single().FindChannel("BaseColor")!.Value.Color;

		using (Assert.Multiple())
		{
			await Assert.That(red).IsEqualTo(new Vector4(1, 0, 0, 1));
			await Assert.That(Vector4.Distance(clear, new Vector4(1, 1, 1, 128 / 255f))).IsLessThan(Tolerance);
		}
	}

	/// <summary>
	/// The exporter that writes skeletons does not know sprites, so the file had only empty objects.
	/// </summary>
	[Test]
	[Arguments(false, "Sprites are saved without their animations. One texture could not be read and is missing.")]
	[Arguments(true, "The sprites are not in this file. They are there when the object is saved without skeletons.")]
	public async Task AWholeObjectWithSpritesIsNotEmpty(bool hasMesh, string expectedNote)
	{
		ModelTestGame game = new();
		ITransform ship = game.CreateObject("Ship");
		game.AddSprite(game.CreateObject("Picture", ship), game.CreateSprite("Picture"));
		if (hasMesh)
		{
			game.AddMesh(game.CreateObject("Chair", ship), game.CreateMesh("Chair", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Wood"));
		}
		ViewerScene scene = ViewerSceneBuilder.Build("Ship", true, [ship], []);
		using MemoryStream stream = new();

		bool isSaved = ObjectModelWriter.TryWriteWhole(scene, 0, stream, out string? note, out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsTrue().Because(error ?? "there is no error");
			await Assert.That(ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())).LogicalMeshes.Count).IsEqualTo(1);
			await Assert.That(note).IsEqualTo(expectedNote);
		}
	}

	/// <summary>
	/// An export leaves a damaged mesh out of the file and puts it into its report. Here nobody reads that report, and an export that runs
	/// at the same time has nothing to do with it.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AWholeObjectSaysThatADamagedMeshIsMissing(bool isCharacter)
	{
		ModelTestGame game = new();
		ITransform ship = game.CreateObject("Ship");
		AddDamagedMesh(game, game.CreateObject("Sail", ship), isCharacter);
		game.AddMesh(game.CreateObject("Chair", ship), game.CreateMesh("Chair", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Wood"));
		using MemoryStream stream = new();

		bool isSaved = ObjectModelWriter.TryWriteWhole(ViewerSceneBuilder.Build("Ship", true, [ship], []), 0, stream, out string? note, out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsTrue().Because(error ?? "there is no error");
			await Assert.That(ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())).LogicalMeshes.Count).IsEqualTo(1);
			await Assert.That(note).IsEqualTo("One mesh or texture could not be read and is missing.");
			await Assert.That(SkipReport.ForExport(ship).Count).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AWholeObjectWithOnlyADamagedMeshIsNotSaved(bool isCharacter)
	{
		ModelTestGame game = new();
		ITransform ship = game.CreateObject("Ship");
		AddDamagedMesh(game, ship, isCharacter);
		using MemoryStream stream = new();

		bool isSaved = ObjectModelWriter.TryWriteWhole(ViewerSceneBuilder.Build("Ship", true, [ship], []), 0, stream, out _, out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsFalse();
			await Assert.That(error).IsEqualTo("The meshes of this object could not be read.");
		}
	}

	/// <summary>
	/// Such a place is a number, so loading a damaged game keeps it. But the one of its child is too large for a float.
	/// </summary>
	[Test]
	public async Task AnObjectThatIsVeryFarAwayDoesNotStopTheOthers()
	{
		ModelTestGame game = new();
		ITransform far = game.CreateObject("Far", null, new Vector3(2e19f, 0, 0), null, new Vector3(3e20f));
		game.AddMesh(far, game.CreateMesh("Rock", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Rock"));
		game.AddMesh(game.CreateObject("Farther", far, new Vector3(2e19f, 0, 0), null, new Vector3(3e20f)), game.CreateMesh("Stone", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Stone"));
		ITransform near = game.CreateObject("Near");
		game.AddMesh(near, game.CreateMesh("Chair", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)), game.CreateMaterial("Wood"));

		ViewerScene scene = ViewerSceneBuilder.Build("Main", false, [far, near], []);

		SceneDescriptionReader description = new(scene);
		using (Assert.Multiple())
		{
			for (int i = 0; i < scene.Objects.Count; i++)
			{
				Matrix4x4 world = description.GetWorld(i);
				await Assert.That(Enumerable.Range(0, 16).All(number => float.IsFinite(world[number / 4, number % 4]))).IsTrue().Because(scene.Objects[i].Name);
				int index = i;
				await Assert.That(() => ObjectModelWriter.TryWrite(scene, index, new MemoryStream(), out _, out _)).ThrowsNothing();
			}
			await Assert.That(SavedObject.Save(scene, 2).GetTriangles().Count).IsEqualTo(1);
		}
	}

	/// <summary>
	/// It is the file that an export makes for a prefab: the object keeps its rotation and stands at the origin.
	/// </summary>
	[Test]
	public async Task AWholeObjectStandsAtTheOrigin()
	{
		ModelTestGame game = new();
		ITransform ship = game.CreateObject("Ship", null, new Vector3(5, 6, 7), Quaternion.CreateFromYawPitchRoll(0, MathF.PI / 2, 0));
		game.AddMesh(ship, game.CreateMesh("Ship", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Wood"));
		using MemoryStream stream = new();

		ObjectModelWriter.TryWriteWhole(ViewerSceneBuilder.Build("Level", false, [ship], []), 0, stream, out _, out string? error);

		Node node = ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())).LogicalNodes.Single(node => node.Name == "Ship");
		using (Assert.Multiple())
		{
			await Assert.That(error).IsNull();
			await Assert.That(node.LocalTransform.GetDecomposed().Translation).IsEqualTo(Vector3.Zero);
			await Assert.That(node.LocalTransform.GetDecomposed().Rotation).IsNotEqualTo(Quaternion.Identity);
		}
	}

	/// <summary>
	/// The first try can end in the middle of the file. The second one, without skeletons, starts at its beginning again.
	/// </summary>
	[Test]
	public async Task AFailedFileWithSkeletonsLeavesNothingBehind()
	{
		ModelTestGame game = new();
		ITransform ship = game.CreateObject("Ship");
		game.AddMesh(ship, game.CreateMesh("Ship", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Wood"));
		using HalfStream stream = new();

		bool isSaved = ObjectModelWriter.TryWriteWhole(ViewerSceneBuilder.Build("Ship", true, [ship], []), 0, stream, out string? note, out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsTrue().Because(error ?? "there is no error");
			await Assert.That(note).IsEqualTo("The skeletons and animations could not be saved. The characters have the pose of the scene.");
			await Assert.That(ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())).LogicalMeshes.Count).IsEqualTo(1);
		}
	}

	/// <summary>
	/// Fails once, after the first bytes are written.
	/// </summary>
	private sealed class HalfStream : MemoryStream
	{
		private bool hasFailed;

		public override void Write(byte[] buffer, int offset, int count)
		{
			if (!hasFailed)
			{
				hasFailed = true;
				base.Write(buffer, offset, count / 2);
				throw new IOException("Simulated failure.");
			}
			base.Write(buffer, offset, count);
		}

		public override void Write(ReadOnlySpan<byte> buffer)
		{
			// The one of the base class would end up here again.
			Write(buffer.ToArray(), 0, buffer.Length);
		}
	}

	/// <summary>
	/// The first triangle names a vertex that the mesh does not have.
	/// </summary>
	private static void AddDamagedMesh(ModelTestGame game, ITransform transform, bool isCharacter)
	{
		IMesh mesh = game.CreateMesh("Sail", SkinTestMesh.CreateTwoParts());
		mesh.IndexBuffer = [99, 0, 0, 0, .. mesh.IndexBuffer.Skip(4)];
		if (isCharacter)
		{
			game.AddSkinnedMesh(transform, mesh).MaterialsP.Add(game.CreateMaterial("Cloth"));
		}
		else
		{
			game.AddMesh(transform, mesh, game.CreateMaterial("Cloth"));
		}
	}

	/// <summary>
	/// Red below half transparent blue.
	/// </summary>
	private static ITexture2D CreateTexture(ModelTestGame game)
	{
		ITexture2D texture = game.Collection.CreateTexture2D();
		texture.Name = "Picture";
		texture.Width_C28 = 1;
		texture.Height_C28 = 2;
		texture.Format_C28E = TextureFormat.RGBA32;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = 1;
		texture.Dimension_C28 = 2;
		texture.ImageData_C28 = [0xFF, 0, 0, 0xFF, 0, 0, 0xFF, 0x80];
		if (texture.Has_CompleteImageSize_C28_UInt32())
		{
			texture.CompleteImageSize_C28_UInt32 = 8;
		}
		else
		{
			texture.CompleteImageSize_C28_Int32 = 8;
		}
		return texture;
	}
}
