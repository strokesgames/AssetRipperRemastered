using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// Which renderers the browser draws, which of them together, and in which order.
/// </summary>
internal class RendererGroupsTests
{
	[Test]
	public async Task EqualRenderersAreDrawnTogetherAndTheShownOnesComeFirst()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Chair");
		IMaterial wood = game.CreateMaterial("Wood");
		ITransform root = game.CreateObject("Root");
		foreach (string name in (string[])["A", "B", "C"])
		{
			game.AddMesh(game.CreateObject(name, root), mesh, wood);
		}
		root.Children_C4P[0]!.GameObject_C4P!.SetIsActive(false);
		root.Children_C4P[1]!.GameObject_C4P!.TryGetComponent<IMeshRenderer>()!.Enabled = false;

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("C | A, B");
			await Assert.That(description.Groups[0].Parts).IsEqualTo("0:0");
			await Assert.That(description.Instances.All(instance => instance.Object == instance.MatrixObject)).IsTrue();
			await Assert.That(description.Header.GetProperty("counts").GetRawText()).IsEqualTo("""{"objects":4,"renderers":3,"shown":1}""");
			await Assert.That(description.Header.GetProperty("chunks").GetArrayLength()).IsEqualTo(1);
		}
	}

	[Test]
	public async Task AnotherMaterialLightMapOrMirroringMakesAnotherGroup()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Chair");
		IMaterial wood = game.CreateMaterial("Wood");
		game.AddLightmaps(game.Collection.CreateTexture2D(), null);
		ITransform root = game.CreateObject("Root");
		game.AddMesh(game.CreateObject("Plain", root), mesh, wood);
		game.AddMesh(game.CreateObject("Metal", root), mesh, game.CreateMaterial("Metal"));
		IMeshRenderer lit = game.AddMesh(game.CreateObject("Lit", root), mesh, wood);
		lit.LightmapIndex_UInt16 = 0;
		lit.LightmapTilingOffset.SetValues(0.5f, 0.25f, 0.1f, 0.2f);
		game.AddMesh(game.CreateObject("Mirrored", root, default, null, new Vector3(-1, 1, 1)), mesh, wood);
		game.AddMesh(game.CreateObject("Mirrored twice", root, default, null, new Vector3(-1, -1, 1)), mesh, wood);
		// The second light map has no texture, and there is no third one.
		game.AddMesh(game.CreateObject("Unlit", root), mesh, wood).LightmapIndex_UInt16 = 1;
		game.AddMesh(game.CreateObject("Unknown", root), mesh, wood).LightmapIndex_UInt16 = 2;

		SceneDescription description = SceneDescription.Build(game, root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("Plain, Mirrored twice, Unlit, Unknown |; Metal |; Lit |; Mirrored |");
			await Assert.That(string.Join(", ", description.Groups.Select(group => group.Lightmap))).IsEqualTo("-1, -1, 0, -1");
			await Assert.That(string.Join(", ", description.Groups.Select(group => group.IsMirrored))).IsEqualTo("False, False, False, True");
			await Assert.That(description.LightmapPlaces[description.Groups[2].First]).IsEqualTo(new Vector4(0.5f, 0.25f, 0.1f, 0.2f));
			await Assert.That(description.Header.GetProperty("lightmaps").GetRawText()).IsEqualTo("[0,-1]");
		}
	}

	/// <summary>
	/// Unity draws the last submesh again for each material that is left over, for example for an outline.
	/// </summary>
	[Test]
	public async Task SubmeshesGetTheirMaterials()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Two parts", SkinTestMesh.CreateTwoParts());
		IMaterial red = game.CreateMaterial("Red");
		IMaterial green = game.CreateMaterial("Green");
		ITransform root = game.CreateObject("Root");
		game.AddMesh(game.CreateObject("As many", root), mesh, red, green);
		game.AddMesh(game.CreateObject("More", root), mesh, red, green, red);
		game.AddMesh(game.CreateObject("Empty place", root), mesh, null, green);

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(string.Join("; ", description.Groups.Select(group => group.Parts))).IsEqualTo("0:0 1:1; 0:0 1:1 1:0; 0:-1 1:1");
	}

	/// <summary>
	/// Unity does not draw a submesh without a place in the list of materials, and nothing at all when the list is empty.
	/// </summary>
	[Test]
	public async Task SubmeshesWithoutAMaterialAreNotDrawn()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Two parts", SkinTestMesh.CreateTwoParts());
		ITransform root = game.CreateObject("Root");
		game.AddMesh(game.CreateObject("Fewer", root), mesh, game.CreateMaterial("Red"));
		game.AddMesh(game.CreateObject("None", root), mesh);

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("Fewer |");
			await Assert.That(description.Groups[0].Parts).IsEqualTo("0:0");
		}
	}

	/// <summary>
	/// Games have large sprites and meshes that only say where something else is drawn. They would cover everything.
	/// </summary>
	[Test]
	public async Task MasksAreNotDrawn()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Two parts", SkinTestMesh.CreateTwoParts());
		IMaterial red = game.CreateMaterial("Red");
		IMaterial mask = game.CreateMaterial("Mask");
		IShader shader = game.Collection.CreateShader();
		shader.ParsedForm!.SubShaders.AddNew().Passes.AddNew().State.RtBlend0.ColMask.Value = 0;
		mask.Shader_C21P = shader;
		ISprite sprite = game.CreateSprite("Sprite");
		ITransform root = game.CreateObject("Root");
		game.AddMesh(game.CreateObject("Half", root), mesh, mask, red);
		game.AddMesh(game.CreateObject("Hole", root), mesh, mask, mask);
		game.AddSprite(game.CreateObject("Picture", root), sprite).MaterialsP.Add(red);
		game.AddSprite(game.CreateObject("Area", root), sprite).MaterialsP.Add(mask);

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("Half |; Picture |");
			await Assert.That(description.Groups[0].Parts).IsEqualTo("1:0");
		}
	}

	/// <summary>
	/// The mesh of a renderer that is a part of a combined mesh is already in its place, turned around where it is mirrored, and
	/// with its place in the light map.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ACombinedMeshIsInTheSpaceOfItsRoot(bool hasRoot)
	{
		ModelTestGame game = new();
		game.AddLightmaps(game.Collection.CreateTexture2D());
		ITransform root = game.CreateObject("Root", null, new Vector3(5, 0, 0));
		ITransform wall = game.CreateObject("Wall", root, new Vector3(1, 1, 1), null, new Vector3(-1, 1, 1));
		IMeshRenderer renderer = game.AddMesh(wall, game.CreateMesh("Combined", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Red"));
		renderer.StaticBatchInfo!.FirstSubMesh = 1;
		renderer.StaticBatchInfo.SubMeshCount = 1;
		renderer.StaticBatchRootP = hasRoot ? root : null;
		renderer.LightmapIndex_UInt16 = 0;
		renderer.LightmapTilingOffset.SetValues(0.5f, 0.25f, 0.1f, 0.2f);

		SceneDescription description = SceneDescription.Build(game, root);

		using (Assert.Multiple())
		{
			await Assert.That(description.Instances.SequenceEqual([(1, hasRoot ? 0 : -1)])).IsTrue().Because(description.Instances[0].ToString());
			await Assert.That(description.Groups[0].Parts).IsEqualTo("1:0");
			await Assert.That(description.Groups[0].IsMirrored).IsFalse();
			await Assert.That(description.Groups[0].Lightmap).IsEqualTo(0);
			await Assert.That(description.LightmapPlaces[0]).IsEqualTo(new Vector4(1, 1, 0, 0));
		}
	}

	[Test]
	public async Task ACombinedMeshWithSubmeshesThatDoNotExistIsLeftOut()
	{
		ModelTestGame game = new();
		ITransform wall = game.CreateObject("Wall");
		IMeshRenderer renderer = game.AddMesh(wall, game.CreateMesh("Combined"), game.CreateMaterial("Red"));
		renderer.StaticBatchInfo!.FirstSubMesh = 7;
		renderer.StaticBatchInfo.SubMeshCount = 2;

		await Assert.That(SceneDescription.Build(wall).Groups).IsEmpty();
	}

	/// <summary>
	/// Old versions have a list of the submeshes, which can have any number in a damaged file.
	/// </summary>
	[Test]
	public async Task ACombinedMeshOfAnOldVersionUsesOnlySubmeshesThatExist()
	{
		ModelTestGame game = new(UnityVersion.Parse("5.3.0f4"));
		ITransform wall = game.CreateObject("Wall");
		IMesh mesh = game.Collection.CreateMesh();
		mesh.FillWithCompressedMeshData(SkinTestMesh.CreateTwoParts());
		IMeshRenderer renderer = game.AddMesh(wall, mesh, game.CreateMaterial("Red"));
		renderer.SubsetIndices!.AddRange([uint.MaxValue, 2, 1]);

		SceneDescription description = SceneDescription.Build(wall);

		using (Assert.Multiple())
		{
			await Assert.That(description.Groups[0].Parts).IsEqualTo("1:0");
			await Assert.That(description.Instances[0]).IsEqualTo((0, -1));
		}
	}

	/// <summary>
	/// While the group is off, the game shows all versions at once.
	/// </summary>
	[Test]
	[Arguments(true, "Near |; | Far")]
	[Arguments(false, "Near |; Far |")]
	public async Task OnlyTheBestLevelOfDetailIsShown(bool isOn, string expected)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Tree");
		IMaterial material = game.CreateMaterial("Bark");
		IRenderer near = game.AddMesh(game.CreateObject("Near", root), game.CreateMesh("Near"), material);
		IRenderer far = game.AddMesh(game.CreateObject("Far", root), game.CreateMesh("Far"), material);
		game.AddLevels(root, near, far).Enabled = isOn;

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);

		using (Assert.Multiple())
		{
			await Assert.That(SceneDescription.Read(scene).DescribeGroups()).IsEqualTo(expected);
			await Assert.That(scene.LowerDetails.Contains(far)).IsEqualTo(isOn);
			await Assert.That(scene.LowerDetails.Contains(near)).IsFalse();
		}
	}

	/// <summary>
	/// A script can set the mesh of the best level later. Until then, the next one is the best that there is.
	/// </summary>
	[Test]
	public async Task ALevelWithoutAMeshDoesNotHideTheOthers()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Tree");
		IMaterial material = game.CreateMaterial("Bark");
		IRenderer empty = game.AddMesh(game.CreateObject("Empty", root), game.Collection.CreateMesh(), material);
		IRenderer near = game.AddMesh(game.CreateObject("Near", root), game.CreateMesh("Near"), material);
		IRenderer far = game.AddMesh(game.CreateObject("Far", root), game.CreateMesh("Far"), material);
		game.AddLevels(root, empty, near, far);

		await Assert.That(SceneDescription.Build(root).DescribeGroups()).IsEqualTo("Near |; | Far");
	}

	[Test]
	public async Task ACharacterIsInTheSpaceOfTheScene()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(5, 0, 0));
		IMesh mesh = game.CreateMesh("Body", SkinTestMesh.CreateSkinned());
		foreach (string name in (string[])["Body", "Twin"])
		{
			ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject(name, root), mesh, root);
			renderer.MaterialsP.Add(null);
		}

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		SceneDescription description = SceneDescription.Read(scene);

		using (Assert.Multiple())
		{
			await Assert.That(description.Instances.SequenceEqual([(1, -1), (2, -1)])).IsTrue();
			await Assert.That(scene.Meshes.Count).IsEqualTo(2).Because("two characters with the same mesh can have different poses");
			await Assert.That(scene.Meshes[0]).IsTypeOf<PosedGeometry>();
		}
	}

	/// <summary>
	/// Unity 2022.3 drew a square with one bone in each of these cases, and this is when it turned the triangles around.
	/// </summary>
	[Test]
	[Arguments("root bone", false, false, false)]
	[Arguments("root bone", false, true, true)]
	[Arguments("root bone", true, false, false)]
	[Arguments("root bone", true, true, true)]
	[Arguments("no root bone", false, true, false)]
	[Arguments("no root bone", true, false, true)]
	[Arguments("no bones", false, true, false)]
	[Arguments("no bones", true, false, true)]
	public async Task TheRootBoneSaysWhetherACharacterIsMirrored(string kind, bool isObjectMirrored, bool isRootMirrored, bool expected)
	{
		ModelTestGame game = new();
		ITransform top = game.CreateObject("Top");
		ITransform body = game.CreateObject("Body", top, default, null, new Vector3(isObjectMirrored ? -1 : 1, 1, 1));
		ITransform hips = game.CreateObject("Hips", top, default, null, new Vector3(isRootMirrored ? -1 : 1, 1, 1));
		IMesh mesh = game.CreateMesh("Body", kind is "no bones" ? ModelTestGame.CreateTriangles(SkinTestMesh.Triangle) : SkinTestMesh.CreateSkinned());
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(body, mesh, kind is "no bones" ? [] : [hips]);
		renderer.RootBoneP = kind is "no root bone" ? null : hips;
		renderer.MaterialsP.Add(null);

		SceneDescription description = SceneDescription.Build(top);

		await Assert.That(description.Groups.Single().IsMirrored).IsEqualTo(expected);
	}

	/// <summary>
	/// The browser shows an object that is off while it is selected. All versions of it would be at the same place.
	/// </summary>
	[Test]
	[Arguments("tree off")]
	[Arguments("forest off")]
	[Arguments("version off")]
	public async Task TheLevelsOfDetailOfAHiddenObjectAreKnown(string flaw)
	{
		ModelTestGame game = new();
		ITransform forest = game.CreateObject("Forest");
		ITransform tree = game.CreateObject("Tree", forest);
		IMaterial material = game.CreateMaterial("Bark");
		IRenderer near = game.AddMesh(game.CreateObject("Near", tree), game.CreateMesh("Near"), material);
		IRenderer middle = game.AddMesh(game.CreateObject("Middle", tree), game.CreateMesh("Middle"), material);
		IRenderer far = game.AddMesh(game.CreateObject("Far", tree), game.CreateMesh("Far"), material);
		game.AddLevels(tree, near, middle, far);
		(flaw is "forest off" ? forest : tree).GameObject_C4P!.SetIsActive(false);
		if (flaw is "version off")
		{
			near.GameObject_C2P!.SetIsActive(false);
		}

		SceneDescription description = SceneDescription.Build(forest);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("| Near; | Middle; | Far");
			await Assert.That(description.DescribeFlags()).IsEqualTo(flaw is "version off" ? "Far: LowerDetail" : "Middle: LowerDetail, Far: LowerDetail");
		}
	}

	/// <summary>
	/// The group of an object that is off can name a renderer that is somewhere else, where the game shows it.
	/// </summary>
	[Test]
	public async Task AHiddenGroupDoesNotHideWhatTheGameShows()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ITransform tree = game.CreateObject("Tree", root);
		IMaterial material = game.CreateMaterial("Bark");
		IRenderer near = game.AddMesh(game.CreateObject("Near", tree), game.CreateMesh("Near"), material);
		IRenderer elsewhere = game.AddMesh(game.CreateObject("Elsewhere", root), game.CreateMesh("Elsewhere"), material);
		game.AddLevels(tree, near, elsewhere);
		tree.GameObject_C4P!.SetIsActive(false);

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("| Near; Elsewhere |");
			await Assert.That(description.DescribeFlags()).IsEmpty();
		}
	}

	[Test]
	public async Task SomethingThatOnlyCastsAShadowIsNotShown()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		IMaterial material = game.CreateMaterial("Skin");
		IMeshRenderer shadow = game.AddMesh(game.CreateObject("Shadow", root), game.CreateMesh("Shadow"), material);
		shadow.CastShadows_Byte = (byte)ShadowCastingMode.ShadowsOnly;
		IMeshRenderer head = game.AddMesh(game.CreateObject("Head", root), game.CreateMesh("Head"), material);
		head.CastShadows_Byte = (byte)ShadowCastingMode.TwoSided;
		// A version that nobody sees cannot stand for the other one.
		game.AddLevels(root, shadow, head);

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("| Shadow; Head |");
			await Assert.That(description.DescribeFlags()).IsEqualTo("Shadow: OnlyShadow");
			await Assert.That(description.Header.GetProperty("counts").GetProperty("shown").GetInt32()).IsEqualTo(1);
		}
	}

	[Test]
	[Arguments("no mesh")]
	[Arguments("no vertices")]
	[Arguments("no submeshes")]
	[Arguments("lines")]
	[Arguments("empty submeshes")]
	public async Task NothingToDrawIsNoInstance(string kind)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		IMesh? mesh = kind switch
		{
			"no mesh" => null,
			"no vertices" => game.Collection.CreateMesh(),
			"lines" => CreateMesh(submesh => submesh with { Topology = MeshTopology.Lines }),
			"empty submeshes" => CreateMesh(submesh => submesh with { IndexCount = 0 }),
			_ => game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle) with { SubMeshes = [] }),
		};
		game.AddMesh(root, mesh!, game.CreateMaterial("Wall"));

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.Groups).IsEmpty();
			await Assert.That(description.Header.GetProperty("counts").GetProperty("shown").GetInt32()).IsEqualTo(1).Because("it is still a renderer that is on");
		}

		IMesh CreateMesh(Func<SubMeshData, SubMeshData> change)
		{
			MeshData data = ModelTestGame.CreateTriangles(SkinTestMesh.Triangle);
			return game.CreateMesh("Mesh", data with { SubMeshes = [change(data.SubMeshes[0])] });
		}
	}

	/// <summary>
	/// The camera of a 2D game looks along the z axis, so larger numbers are behind.
	/// </summary>
	[Test]
	public async Task SpritesAreInTheOrderInWhichTheyAreDrawn()
	{
		ModelTestGame game = new();
		ISprite sprite = game.CreateSprite("Sprite");
		ISprite other = game.CreateSprite("Other");
		ITransform root = game.CreateObject("Root");
		Add("Top layer", sprite, 2, -5, 0);
		Add("Front", sprite, 0, 0, -1);
		Add("Later", sprite, 0, 0, -1);
		Add("Other", other, 0, 0, 0);
		Add("Back", sprite, 0, 0, 1);
		Add("Higher order", sprite, 0, 1, 9);
		game.AddMesh(game.CreateObject("Mesh", root), game.CreateMesh("Mesh"), game.CreateMaterial("Wall"));

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("Mesh |; Back |; Other |; Front, Later, Higher order, Top layer |").Because("only neighbors can be drawn together");
			await Assert.That(string.Join(", ", description.Groups.Select(group => group.Order))).IsEqualTo("0, 1, 2, 3");
			await Assert.That(description.Groups[1].Mesh).IsEqualTo(description.Groups[3].Mesh);
		}

		void Add(string name, ISprite picture, short layer, short order, float z)
		{
			game.AddSprite(game.CreateObject(name, root, new Vector3(0, 0, z)), picture, layer, order);
		}
	}

	/// <summary>
	/// Between ordinary objects, somebody can look at sprites from behind. Then the page has to know which ones have the same order.
	/// </summary>
	[Test]
	public async Task SpritesBetweenOtherObjectsShareTheNumberOfTheirOrder()
	{
		ModelTestGame game = new();
		ISprite sprite = game.CreateSprite("Sprite");
		ITransform root = game.CreateObject("Root");
		game.AddSprite(game.CreateObject("Near", root, new Vector3(0, 0, -1)), sprite, 0, 0);
		game.AddSprite(game.CreateObject("Far", root, new Vector3(0, 0, 1)), sprite, 0, 0);
		game.AddSprite(game.CreateObject("Higher order", root), sprite, 0, 1);
		IMesh mesh = game.CreateMesh("Mesh");
		IMaterial wall = game.CreateMaterial("Wall");
		foreach (string name in (string[])["A", "B", "C"])
		{
			game.AddMesh(game.CreateObject(name, root), mesh, wall);
		}

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("A, B, C |; Far |; Near |; Higher order |");
			await Assert.That(string.Join(", ", description.Groups.Select(group => group.Order))).IsEqualTo("0, 1, 1, 2");
		}
	}

	/// <summary>
	/// Glass and smoke have no order. Sprites and texts that have none either are sorted with them by the page, and it has to know which ones these are.
	/// </summary>
	[Test]
	[Arguments(-1, 0, 1, "1, 2, 3", 2)]
	[Arguments(0, 0, 0, "1, 1, 1", 1)]
	[Arguments(1, 2, 2, "2, 3, 3", 1)]
	[Arguments(-2, -2, -1, "1, 1, 2", 3)]
	public async Task TheHeaderNamesTheOrderOfSpritesWithoutAnOrder(short first, short second, short third, string orders, int middle)
	{
		ModelTestGame game = new();
		ISprite sprite = game.CreateSprite("Sprite");
		ITransform root = game.CreateObject("Root");
		game.AddSprite(game.CreateObject("First", root), sprite, 0, first);
		game.AddSprite(game.CreateObject("Second", root), sprite, 0, second);
		game.AddSprite(game.CreateObject("Third", root), sprite, 0, third);
		IMesh mesh = game.CreateMesh("Mesh");
		IMaterial wall = game.CreateMaterial("Wall");
		foreach (string name in (string[])["A", "B", "C", "D"])
		{
			game.AddMesh(game.CreateObject(name, root), mesh, wall);
		}

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", description.Groups.Skip(1).Select(group => group.Order))).IsEqualTo(orders);
			await Assert.That(description.Header.GetProperty("middle").GetInt32()).IsEqualTo(middle);
		}
	}

	[Test]
	public async Task SpritesHaveTheirOwnColorsAndMeshes()
	{
		ModelTestGame game = new();
		ISprite sprite = game.CreateSprite("Sprite");
		ITransform root = game.CreateObject("Root");
		game.AddSprite(game.CreateObject("Red", root), sprite).Color.SetValues(1, 0, 0, 0.5f);
		// The size only counts for a sprite that is stretched. Unity stores it for all of them.
		game.AddSprite(game.CreateObject("White", root), sprite).Size!.CopyValues(new Vector2(7, 7));
		game.AddSprite(game.CreateObject("Flipped", root), sprite).FlipX = true;
		ISpriteRenderer sliced = game.AddSprite(game.CreateObject("Sliced", root), sprite);
		sliced.DrawModeE = SpriteDrawMode.Sliced;
		sliced.Size!.CopyValues(new Vector2(7, 7));
		game.AddSprite(game.CreateObject("Nothing", root), null);
		ISpriteRenderer flat = game.AddSprite(game.CreateObject("Neck that a script stretches", root), sprite);
		flat.DrawModeE = SpriteDrawMode.Sliced;
		flat.Size!.CopyValues(new Vector2(7, 0));
		ISpriteRenderer backwards = game.AddSprite(game.CreateObject("Backwards", root), sprite);
		backwards.DrawModeE = SpriteDrawMode.Tiled;
		backwards.Size!.CopyValues(new Vector2(-7, 7));

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.DescribeGroups()).IsEqualTo("Red, White |; Flipped |; Sliced |; Backwards |");
			await Assert.That(string.Join(", ", description.Colors)).IsEqualTo("FF000080, FFFFFFFF, FFFFFFFF, FFFFFFFF, FFFFFFFF");
		}
	}
}
