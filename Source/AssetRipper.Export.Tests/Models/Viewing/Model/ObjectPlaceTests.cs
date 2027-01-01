using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Model;

/// <summary>
/// Where the vertices of a saved object are: at their place in the scene minus the place of the object.
/// </summary>
internal class ObjectPlaceTests
{
	private static readonly MeshData Shape = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 2, 0), new(1, 0, 0), new(0, 0, 0), new(1, 0, 0), new(0, 0, 3));
	private static readonly Triangle[] ShapeTriangles = [new(new(0, 0, 0), new(0, 2, 0), new(1, 0, 0)), new(new(0, 0, 0), new(1, 0, 0), new(0, 0, 3))];

	/// <remarks>
	/// The parents are turned and have uneven scales, so together they are skewed. No node can have such a matrix.
	/// </remarks>
	[Test]
	public async Task TheSizeAndRotationOfTheParentsStay()
	{
		ModelTestGame game = new();
		ITransform hall = game.CreateObject("Hall", null, new(5, 6, 7), Quaternion.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f), new(100, 50, 25));
		ITransform group = game.CreateObject("Group", hall, new(1, 2, 3));
		ITransform table = game.CreateObject("Table", group, new(1, 0, 1), Quaternion.CreateFromYawPitchRoll(0.7f, -0.4f, 0));
		ITransform chair = game.CreateObject("Chair", table, new(0.1f, 0.2f, 0.3f), Quaternion.CreateFromYawPitchRoll(-1, 0, 0.5f), new(0.5f, 1, 1));
		ITransform leg = game.CreateObject("Leg", chair, new(1, 1, 1), null, new(1, 3, 1));
		game.CreateObject("Lamp", table);
		SceneTestBuilder scene = new(hall);
		scene.Draw(chair, new FixedGeometry("Chair", Shape));
		scene.Draw(leg, new FixedGeometry("Leg", Shape));

		SavedObject saved = SavedObject.Save(scene.Build(), scene.IndexOf(chair));

		using (Assert.Multiple())
		{
			await Assert.That(saved.GetTriangles()).IsEquivalentTo(GetExpected(scene, chair, (chair, scene.GetWorld(chair)), (leg, scene.GetWorld(leg))));
			await Assert.That(saved.Names).IsEqualTo("Hall Table Chair Leg").Because("the group is not turned, and the lamp is not below the chair");
		}
	}

	[Test]
	public async Task AnObjectAtTheTopIsTheOnlyRoot()
	{
		ModelTestGame game = new();
		ITransform house = game.CreateObject("House", null, new(5, 6, 7), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0), new(2, 2, 2));
		ITransform door = game.CreateObject("Door", house, new(1, 0, 0));
		ITransform other = game.CreateObject("Other");
		SceneTestBuilder scene = new(house, other);
		scene.Draw(door, new FixedGeometry("Door", Shape));
		scene.Draw(other, new FixedGeometry("Other", Shape));

		SavedObject saved = SavedObject.Save(scene.Build(), scene.IndexOf(house));

		using (Assert.Multiple())
		{
			await Assert.That(saved.Names).IsEqualTo("House Door");
			await Assert.That(saved.GetTriangles()).IsEquivalentTo(GetExpected(scene, house, (door, scene.GetWorld(door))));
		}
	}

	/// <summary>
	/// The vertices of a combined mesh are in the space of the object that was combined, or in the space of the scene. So are those of a
	/// character in its pose.
	/// </summary>
	[Test]
	[Arguments(false, false)]
	[Arguments(false, true)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task VerticesInAnotherSpaceStayAtTheirPlace(bool hasBatchRoot, bool isMirrored)
	{
		ModelTestGame game = new();
		ITransform street = game.CreateObject("Street", null, new(5, 6, 7), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0), new(2, 2, 2));
		ITransform wall = game.CreateObject("Wall", street, new(1, 2, 3), Quaternion.CreateFromYawPitchRoll(1, 0, 0), new(isMirrored ? -1 : 1, 1, 1));
		SceneTestBuilder scene = new(street);
		scene.Draw(wall, hasBatchRoot ? street : null, new FixedGeometry("Combined Mesh", Shape), uint.MaxValue, (0, 0));

		SavedObject saved = SavedObject.Save(scene.Build(), scene.IndexOf(wall));

		await Assert.That(saved.GetTriangles()).IsEquivalentTo(GetExpected(scene, wall, (wall, hasBatchRoot ? scene.GetWorld(street) : Matrix4x4.Identity)));
	}

	/// <summary>
	/// The game turns the triangles of a character around when its root bone is mirrored, and a reader of the file does it when the node is.
	/// </summary>
	[Test]
	[Arguments(false, false)]
	[Arguments(false, true)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task ACharacterHasTheSameFrontAsInTheGame(bool isObjectMirrored, bool isRootBoneMirrored)
	{
		ModelTestGame game = new();
		ITransform stage = game.CreateObject("Stage", null, new(5, 6, 7), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0), new(2, 2, 2));
		ITransform body = game.CreateObject("Body", stage, new(1, 2, 3), null, new(isObjectMirrored ? -1 : 1, 1, 1));
		SceneTestBuilder scene = new(stage);
		if (isRootBoneMirrored)
		{
			scene.SetMirrored(body);
		}
		scene.Draw(body, null, new FixedGeometry("Body", Shape), uint.MaxValue, (0, 0));

		SavedObject saved = SavedObject.Save(scene.Build(), scene.IndexOf(body));

		Matrix4x4 place = Matrix4x4.CreateTranslation(-scene.GetWorld(body).Translation);
		IEnumerable<Triangle> expected = ShapeTriangles.Select(triangle => triangle.Transform(place)).Select(triangle => isRootBoneMirrored ? new Triangle(triangle.C, triangle.B, triangle.A) : triangle);
		await Assert.That(saved.GetTriangles()).IsEquivalentTo(Triangle.Describe(expected));
	}

	/// <summary>
	/// The matrix of such an object cannot be turned around, and the vertices do not depend on it.
	/// </summary>
	[Test]
	public async Task VerticesInTheSpaceOfTheSceneDoNotNeedAnObjectWithASize()
	{
		ModelTestGame game = new();
		ITransform wall = game.CreateObject("Wall", null, new(1, 2, 3), null, Vector3.Zero);
		SceneTestBuilder scene = new(wall);
		scene.Draw(wall, null, new FixedGeometry("Combined Mesh", Shape), uint.MaxValue, (0, 0));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		await Assert.That(saved.GetTriangles()).IsEquivalentTo(GetExpected(scene, wall, (wall, Matrix4x4.Identity)));
	}

	[Test]
	public async Task AMirroredObjectKeepsItsFrontOutside()
	{
		ModelTestGame game = new();
		ITransform hall = game.CreateObject("Hall", null, default, null, new(1, -1, 1));
		ITransform chair = game.CreateObject("Chair", hall, new(1, 2, 3));
		SceneTestBuilder scene = new(hall);
		scene.Draw(chair, new FixedGeometry("Chair", Shape));

		SavedObject saved = SavedObject.Save(scene.Build(), scene.IndexOf(chair));

		await Assert.That(saved.GetTriangles()).IsEquivalentTo(GetExpected(scene, chair, (chair, scene.GetWorld(chair))));
	}

	/// <summary>
	/// The data of a RectTransform has no place. The description has the one that follows from the anchors.
	/// </summary>
	[Test]
	public async Task ARectTransformIsWhereTheViewerShowsIt()
	{
		ModelTestGame game = new();
		ITransform menu = game.CreateObject("Menu", null, new(5, 6, 7), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0), new(2, 2, 2));
		ITransform button = CreateRectangle(game, "Button", menu);
		SceneTestBuilder scene = new(menu);
		scene.SetWorld(button, Matrix4x4.CreateTranslation(10, 20, 30) * scene.GetWorld(menu));
		scene.Draw(button, new FixedGeometry("Button", Shape));

		SavedObject saved = SavedObject.Save(scene.Build(), 0);

		await Assert.That(saved.GetTriangles()).IsEquivalentTo(GetExpected(scene, menu, (button, scene.GetWorld(button))));
	}

	private static ITransform CreateRectangle(ModelTestGame game, string name, ITransform parent)
	{
		IGameObject gameObject = game.Collection.CreateGameObject();
		gameObject.Name = name;
		ITransform rectangle = (ITransform)game.Collection.CreateRectTransform();
		rectangle.LocalRotation_C4.CopyValues(Quaternion.Identity);
		rectangle.LocalScale_C4.CopyValues(Vector3.One);
		rectangle.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.RectTransform, rectangle);
		rectangle.Father_C4P = parent;
		parent.Children_C4P.Add(rectangle);
		return rectangle;
	}

	/// <summary>
	/// The place of the triangles in the scene minus the place of the object, calculated without the code of the program.
	/// </summary>
	private static IReadOnlyList<string> GetExpected(SceneTestBuilder scene, ITransform transform, params (ITransform Transform, Matrix4x4 Matrix)[] shapes)
	{
		Matrix4x4 place = Matrix4x4.CreateTranslation(-scene.GetWorld(transform).Translation);
		return Triangle.Describe(shapes.SelectMany(shape => ShapeTriangles.Select(triangle => triangle.Transform(shape.Matrix * place))));
	}
}
