using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// The places of objects with a RectTransform, whose local position is not in the file.
/// </summary>
internal class RectPlacesTests
{
	private static readonly Vector2 BottomLeft = Vector2.Zero;
	private static readonly Vector2 Middle = new(0.5f);
	private static readonly Vector2 TopRight = Vector2.One;

	[Test]
	public async Task ARectangleBelowAnOrdinaryObjectIsAtItsAnchoredPosition()
	{
		ModelTestGame game = new();
		ITransform wall = game.CreateObject("Wall", null, new Vector3(10, 0, 0), null, new Vector3(2));
		ITransform sign = game.CreateRect("Sign", wall, new Vector2(1, 2), new Vector2(4, 4), BottomLeft, TopRight);
		sign.LocalPosition_C4.Z = 3;

		SceneDescription description = SceneDescription.Build(wall);

		await Assert.That(description.GetPlace("Sign")).IsEqualTo(new Vector3(12, 4, 6)).Because("its parent has no size, so the anchors do not matter");
	}

	/// <summary>
	/// The parent is 100 x 40 around its middle, so its corners are at -50, -20 and 50, 20.
	/// </summary>
	[Test]
	[Arguments("middle", 5f, 7f)]
	[Arguments("corner", 55f, 27f)]
	[Arguments("stretched", 5f, 7f)]
	[Arguments("stretched with the pivot in the corner", -45f, -13f)]
	public async Task AnchorsAreInTheRectangleOfTheParent(string kind, float x, float y)
	{
		(Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot) = kind switch
		{
			"middle" => (Middle, Middle, Middle),
			"corner" => (TopRight, TopRight, Middle),
			"stretched" => (BottomLeft, TopRight, Middle),
			_ => (BottomLeft, TopRight, BottomLeft),
		};
		ModelTestGame game = new();
		ITransform panel = game.CreateRect("Panel", null, Vector2.Zero, new Vector2(100, 40));
		game.CreateRect("Child", panel, new Vector2(5, 7), new Vector2(10, 10), anchorMin, anchorMax, pivot);

		SceneDescription description = SceneDescription.Build(panel);

		await Assert.That(description.GetPlace("Child")).IsEqualTo(new Vector3(x, y, 0));
	}

	/// <summary>
	/// The size of a stretched rectangle depends on its parent, and its own children need it.
	/// </summary>
	[Test]
	public async Task AStretchedRectangleHasTheSizeOfItsParent()
	{
		ModelTestGame game = new();
		ITransform panel = game.CreateRect("Panel", null, Vector2.Zero, new Vector2(100, 40));
		ITransform stretched = game.CreateRect("Stretched", panel, Vector2.Zero, new Vector2(-20, 0), BottomLeft, TopRight);
		game.CreateRect("Corner", stretched, Vector2.Zero, Vector2.Zero, TopRight, TopRight);

		SceneDescription description = SceneDescription.Build(panel);

		await Assert.That(description.GetPlace("Corner")).IsEqualTo(new Vector3(40, 20, 0)).Because("it is 80 x 40");
	}

	[Test]
	[Arguments(RenderMode_2.Overlay)]
	[Arguments(RenderMode_2.OverlayCamera)]
	public async Task ACanvasOnTheScreenHasTheSizeOfAScreenAndIsNotDrawn(RenderMode_2 mode)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root", null, new Vector3(5, 5, 5));
		ITransform canvas = game.CreateRect("Canvas", root, Vector2.Zero, Vector2.Zero);
		canvas.LocalScale_C4.CopyValues(Vector3.Zero);
		game.AddCanvas(canvas, mode);
		ITransform corner = game.CreateRect("Corner", canvas, Vector2.Zero, Vector2.Zero, TopRight, TopRight);
		game.AddMesh(corner, game.CreateMesh("Mesh"), game.CreateMaterial("Wall"));

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.GetPlace("Corner")).IsEqualTo(new Vector3(960, 540, 0));
			await Assert.That(description.Flags.Select(flags => (flags & ViewerObjectFlags.ScreenCanvas) != 0).SequenceEqual([false, true, true])).IsTrue();
			await Assert.That(description.Groups).IsEmpty();
			await Assert.That(description.Header.GetProperty("missing").GetRawText()).IsEqualTo("""[{"kind":"canvas","count":1,"objects":[1]}]""");
		}
	}

	/// <summary>
	/// Only the canvas at the top decides, the mode of the ones below it means nothing.
	/// </summary>
	[Test]
	public async Task ACanvasInTheSceneIsDrawnWithEverythingBelowIt()
	{
		ModelTestGame game = new();
		ITransform canvas = game.CreateRect("Canvas", null, new Vector2(3, 0), new Vector2(10, 10));
		game.AddCanvas(canvas, RenderMode_2.World);
		ITransform inner = game.CreateRect("Inner", canvas, new Vector2(1, 0), Vector2.Zero);
		game.AddCanvas(inner, RenderMode_2.Overlay);
		game.AddMesh(inner, game.CreateMesh("Mesh"), game.CreateMaterial("Wall"));

		SceneDescription description = SceneDescription.Build(canvas);

		using (Assert.Multiple())
		{
			await Assert.That(description.GetPlace("Inner")).IsEqualTo(new Vector3(4, 0, 0));
			await Assert.That(description.DescribeGroups()).IsEqualTo("Inner |");
			await Assert.That(description.Header.GetProperty("missing").GetRawText()).IsEqualTo("""[{"kind":"canvas","count":1,"objects":[0]}]""");
		}
	}

	/// <summary>
	/// The meshes of characters are not in the space of an object, so they look for the places of their bones themselves.
	/// </summary>
	[Test]
	public async Task ThePlaceOfOneObjectIsTheSameWithoutTheRest()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root", null, new Vector3(1, 2, 3), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1), new Vector3(1, 2, 1));
		ITransform canvas = game.CreateRect("Canvas", root, new Vector2(3, 0), new Vector2(10, 10));
		game.AddCanvas(canvas, RenderMode_2.World);
		ITransform corner = game.CreateRect("Corner", canvas, new Vector2(1, 0), Vector2.Zero, TopRight, TopRight);
		SceneWalk walk = new([root]);

		ScenePlaceFinder places = new();
		using (Assert.Multiple())
		{
			await Assert.That(places.Find(canvas)).IsEqualTo(walk.Places[1]);
			await Assert.That(places.Find(corner)).IsEqualTo(walk.Places[2]);
			await Assert.That(places.Find(root)).IsEqualTo(walk.Places[0]);
		}
	}
}
