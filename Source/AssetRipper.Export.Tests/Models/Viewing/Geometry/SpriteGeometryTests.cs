using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using AssetRipper.SourceGenerated.Subclasses.SpriteVertex;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// The meshes of sprites. The texture has 200 x 400 pixels, and a unit has 100 pixels.
/// </summary>
internal class SpriteGeometryTests
{
	/// <summary>
	/// Unity cuts away transparent corners, so a sprite is seldom a rectangle.
	/// </summary>
	[Test]
	public async Task ASimpleSpriteHasTheOutlineOfTheGame()
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		SetOutline(sprite, [new(-0.5f, -0.5f, 0), new(0, 0.5f, 0), new(0.5f, -0.5f, 0)], [0, 1, 2]);
		// From a position to a pixel: 100 pixels for each unit, and the object is at the pixel 150, 350.
		sprite.RD.UvTransform!.SetValues(100, 150, 100, 350);

		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Positions.SequenceEqual([new(-0.5f, -0.5f, 0), new(0, 0.5f, 0), new(0.5f, -0.5f, 0)])).IsTrue();
			await Assert.That(answer.UV0!.SequenceEqual([new(0.5f, 0.75f), new(0.75f, 1), new(1, 0.75f)])).IsTrue();
			await Assert.That(answer.Indices.SequenceEqual([0, 1, 2])).IsTrue();
			await Assert.That(answer.Normals![0]).IsEqualTo("0 0 -127 0").Because("it looks at the camera of a 2D game");
		}
	}

	/// <summary>
	/// Before Unity 5.6, the vertices were objects of their own, with or without texture coordinates.
	/// </summary>
	[Test]
	public async Task ASpriteOfAnOldVersionHasItsOutline()
	{
		ModelTestGame game = new(UnityVersion.Parse("5.3.0f4"));
		ISprite sprite = game.CreateSprite("Sprite");
		foreach (Vector3 position in (Vector3[])[new(-0.5f, -0.5f, 0), new(0, 0.5f, 0), new(0.5f, -0.5f, 0)])
		{
			ISpriteVertex vertex = sprite.RD.Vertices!.AddNew();
			vertex.Pos.CopyValues(position);
		}
		foreach (ushort index in (ushort[])[0, 1, 2])
		{
			sprite.RD.Indices!.Add(index);
		}

		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Positions.Length).IsEqualTo(3);
			await Assert.That(answer.UV0!.SequenceEqual([new(0, 0), new(0.25f, 0.25f), new(0.5f, 0)])).IsTrue().Because("the picture is in the lower left corner of the texture");
		}
	}

	[Test]
	public async Task WithoutAnOutlineItIsARectangle()
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		sprite.Rect.SetValues(200, 100, 100, 200);
		sprite.Pivot!.SetValues(0, 1);

		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Box.SequenceEqual([new(0, -2, 0), new(1, 0, 0)])).IsTrue().Because("the object is in the upper left corner of 100 x 200 pixels");
			await Assert.That(answer.UV0!.Min(uv => uv.X)).IsEqualTo(0.5f);
			await Assert.That(answer.UV0!.Max(uv => uv.X)).IsEqualTo(1);
			await Assert.That(answer.UV0!.Min(uv => uv.Y)).IsEqualTo(0.5f);
			await Assert.That(answer.UV0!.Max(uv => uv.Y)).IsEqualTo(1);
			await Assert.That(IsClockwise(answer)).IsTrue();
		}
	}

	[Test]
	[Arguments(true, false, 0.2f, 0.7f)]
	[Arguments(false, true, -0.2f, -0.7f)]
	[Arguments(true, true, 0.2f, -0.7f)]
	public async Task AFlippedSpriteTurnsAroundItsObject(bool flipX, bool flipY, float x, float y)
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		SetOutline(sprite, [new(-0.2f, 0.7f, 0), new(1, 1, 0), new(1, 0, 0)], [0, 1, 2]);
		GeometryAnswer straight = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));

		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, flipX, flipY));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Positions[0]).IsEqualTo(new Vector3(x, y, 0));
			await Assert.That(answer.UV0!.SequenceEqual(straight.UV0!)).IsTrue();
		}
	}

	/// <summary>
	/// The border is 10 pixels on the left, 20 at the bottom, 30 on the right and 40 at the top.
	/// </summary>
	[Test]
	public async Task ASlicedSpriteKeepsTheSizeOfItsBorder()
	{
		ISprite sprite = CreateWithBorder();

		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Sliced, new Vector2(4, 6), false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Indices.Length).IsEqualTo(9 * 6);
			await Assert.That(GetSteps(answer.Positions.Select(position => position.X))).IsEqualTo("-2, -1.9, 1.7, 2");
			await Assert.That(GetSteps(answer.Positions.Select(position => position.Y))).IsEqualTo("-3, -2.8, 2.6, 3");
			await Assert.That(GetSteps(answer.UV0!.Select(uv => uv.X * 200))).IsEqualTo("0, 10, 70, 100");
			await Assert.That(GetSteps(answer.UV0!.Select(uv => uv.Y * 400))).IsEqualTo("0, 20, 60, 100");
			await Assert.That(IsClockwise(answer)).IsTrue();
		}
	}

	[Test]
	public async Task ABorderThatDoesNotFitGetsSmaller()
	{
		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(CreateWithBorder(), SpriteDrawMode.Sliced, new Vector2(0.2f, 6), false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Indices.Length).IsEqualTo(6 * 6).Because("there is no middle between left and right");
			await Assert.That(GetSteps(answer.Positions.Select(position => position.X))).IsEqualTo("-0.1, -0.05, 0.1");
		}
	}

	/// <summary>
	/// The middle has 60 x 40 pixels. 3.6 and 5.4 units are 6 and 13.5 of them.
	/// </summary>
	[Test]
	public async Task ATiledSpriteRepeatsItsMiddle()
	{
		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(CreateWithBorder(), SpriteDrawMode.Tiled, new Vector2(4, 6), false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Indices.Length).IsEqualTo((6 + 2) * (14 + 2) * 6);
			await Assert.That(answer.Box.SequenceEqual([new(-2, -3, 0), new(2, 3, 0)])).IsTrue();
			await Assert.That(GetSteps(answer.UV0!.Select(uv => uv.Y * 400))).IsEqualTo("0, 20, 40, 60, 100").Because("the last one is cut in the middle");
		}
	}

	/// <summary>
	/// A tile of 60 x 40 pixels is 0.6 x 0.4 units large. Unity 2022.3 adds one more of them when more than a half of 0.6 or 0.4 of a tile is left over.
	/// </summary>
	[Test]
	[Arguments(2.7f, 0.5f, "4 columns", 0.575f)]
	[Arguments(2.35f, 0.5f, "3 columns", 0.65f)]
	[Arguments(2.35f, 0.1f, "4 columns", 0.4875f)]
	[Arguments(2.35f, null, "4 columns", 0.6f)]
	public async Task AnAdaptiveSpriteStretchesItsTiles(float width, float? limit, string expected, float firstTile)
	{
		// The border needs 0.4 units.
		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(CreateWithBorder(), SpriteDrawMode.Tiled, new Vector2(width, 1), false, false, limit));

		float[] steps = answer.Positions.Select(position => MathF.Round(position.X, 4)).Distinct().Order().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That($"{steps.Length - 3} columns").IsEqualTo(expected);
			await Assert.That(steps[2] - steps[1]).IsBetween(firstTile - 0.001f, firstTile + 0.001f);
			await Assert.That(answer.Box[1].X - answer.Box[0].X).IsBetween(width - 0.001f, width + 0.001f);
		}
	}

	[Test]
	[Arguments(1, 0.5f)]
	[Arguments(0, null)]
	public async Task TheTileModeOfTheRendererIsRead(int mode, float? expected)
	{
		ModelTestGame game = new();
		ISpriteRenderer renderer = game.AddSprite(game.CreateObject("Wall"), CreateWithBorder());
		renderer.DrawModeE = SpriteDrawMode.Tiled;
		renderer.Size!.CopyValues(new Vector2(4, 6));
		renderer.SpriteTileMode = mode;
		renderer.AdaptiveModeThreshold = 0.5f;

		await Assert.That(SpriteGeometry.Create(renderer, renderer.SpriteP!).StretchLimit).IsEqualTo(expected);
	}

	/// <summary>
	/// Unity 2022.3 draws a sprite with the size -2 x 1 on the other side of its object, and does not flip the picture.
	/// </summary>
	[Test]
	public async Task ASizeBelowZeroIsOnTheOtherSide()
	{
		ModelTestGame game = new();
		ISpriteRenderer renderer = game.AddSprite(game.CreateObject("Wall"), CreateWithBorder());
		renderer.SpriteP!.Pivot!.SetValues(0.25f, 0.5f);
		renderer.DrawModeE = SpriteDrawMode.Sliced;
		renderer.Size!.CopyValues(new Vector2(-2, 1));

		SpriteGeometry geometry = SpriteGeometry.Create(renderer, renderer.SpriteP);
		GeometryAnswer answer = GeometryAnswer.Write(geometry);

		using (Assert.Multiple())
		{
			await Assert.That(geometry.IsEmpty).IsFalse();
			await Assert.That(GetSteps(answer.Positions.Select(position => position.X))).IsEqualTo("-1.5, -1.4, 0.2, 0.5");
			await Assert.That(answer.UV0![0].X).IsEqualTo(0).Because("the left end still has the left end of the picture");
			await Assert.That(IsClockwise(answer)).IsTrue();
		}
	}

	/// <summary>
	/// The middle is 0.6 units wide, and there is only space for a half of it.
	/// </summary>
	[Test]
	public async Task ASingleTileIsCutAndNotStretched()
	{
		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(CreateWithBorder(), SpriteDrawMode.Tiled, new Vector2(0.7f, 1), false, false));

		using (Assert.Multiple())
		{
			await Assert.That(GetSteps(answer.Positions.Select(position => position.X))).IsEqualTo("-0.35, -0.25, 0.05, 0.35");
			await Assert.That(GetSteps(answer.UV0!.Select(uv => uv.X * 200))).IsEqualTo("0, 10, 40, 70, 100");
		}
	}

	/// <summary>
	/// The picture has 100 x 100 pixels, and Unity cut off 5 clear ones on the left, 10 at the bottom, 15 on the right and 20 at the top. The
	/// border is 10, 20, 30 and 40. The rest is at 60, 200 in the texture.
	/// </summary>
	[Test]
	[Arguments(SpriteDrawMode.Sliced)]
	[Arguments(SpriteDrawMode.Tiled)]
	public async Task AClearMarginStillTakesItsSpace(SpriteDrawMode mode)
	{
		ISprite sprite = CreateCropped();

		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, mode, new Vector2(4, 6), false, false));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Box.SequenceEqual([new(-1.95f, -2.9f, 0), new(1.85f, 2.8f, 0)])).IsTrue().Because(string.Join(", ", answer.Box));
			await Assert.That(GetSteps(answer.UV0!.Select(uv => uv.X * 200))).IsEqualTo("60, 65, 125, 140");
			await Assert.That(GetSteps(answer.UV0!.Select(uv => uv.Y * 400))).IsEqualTo(mode is SpriteDrawMode.Sliced ? "200, 210, 250, 270" : "200, 210, 230, 250, 270");
			await Assert.That(IsClockwise(answer)).IsTrue();
		}
	}

	/// <summary>
	/// Without a border there is a gap between the tiles, and a sprite without an outline is as large as what is left of it.
	/// </summary>
	[Test]
	public async Task AClearMarginIsAGapBetweenTiles()
	{
		ISprite sprite = CreateCropped(Vector4.Zero);

		GeometryAnswer tiled = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Tiled, new Vector2(2, 1), false, false));
		GeometryAnswer simple = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));

		using (Assert.Multiple())
		{
			await Assert.That(GetSteps(tiled.Positions.Select(position => position.X))).IsEqualTo("-0.95, -0.15, 0.05, 0.85");
			await Assert.That(GetSteps(simple.Positions.Select(position => position.X))).IsEqualTo("-0.45, 0.35");
			await Assert.That(GetSteps(simple.Positions.Select(position => position.Y))).IsEqualTo("-0.4, 0.3");
		}
	}

	/// <summary>
	/// The packer of an atlas can turn a sprite around, so that more of them fit. The first corner is at 100, 200 without that.
	/// </summary>
	[Test]
	[Arguments(SpritePackingRotation.None, 100, 200)]
	[Arguments(SpritePackingRotation.FlipHorizontal, 200, 200)]
	[Arguments(SpritePackingRotation.FlipVertical, 100, 300)]
	[Arguments(SpritePackingRotation.Rotate180, 200, 300)]
	public async Task ASpriteThatWasTurnedInItsAtlasShowsItsOwnPixels(SpritePackingRotation rotation, float x, float y)
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		sprite.Rect.SetValues(100, 100, 100, 200);
		SetOutline(sprite, [new(-0.5f, -0.5f, 0), new(0, 0.5f, 0), new(0.5f, -0.5f, 0)], [0, 1, 2]);
		sprite.RD.UvTransform!.SetValues(100, 150, 100, 250);
		sprite.RD.SettingsRaw = 1 | (uint)rotation << 2;

		GeometryAnswer outline = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));
		GeometryAnswer sliced = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Sliced, new Vector2(3, 3), false, false));

		using (Assert.Multiple())
		{
			await Assert.That(outline.UV0![0] * new Vector2(200, 400)).IsEqualTo(new Vector2(x, y));
			await Assert.That(sliced.UV0![0] * new Vector2(200, 400)).IsEqualTo(new Vector2(x, y));
		}
	}

	/// <summary>
	/// The visible pixels are a triangle over the whole picture of 100 x 100. In a tight atlas, another sprite can be in its empty corner.
	/// </summary>
	[Test]
	[Arguments("no atlas", 0u, 1.5f)]
	[Arguments("tight", 1u, 0.875f)]
	[Arguments("rectangles", 3u, 1.5f)]
	public async Task TilesOfATightAtlasShowNothingOfTheirNeighbors(string packing, uint settings, float expectedArea)
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		SetOutline(sprite, [new(-0.5f, -0.5f, 0), new(-0.5f, 0.5f, 0), new(0.5f, 0.5f, 0)], [0, 1, 2]);
		sprite.RD.UvTransform!.SetValues(100, 50, 100, 50);
		sprite.RD.SettingsRaw = settings;

		// One tile and a half of the next one.
		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Tiled, new Vector2(1.5f, 1), false, false));

		float area = answer.Indices.Chunk(3).Sum(triangle => Vector3.Cross(answer.Positions[triangle[1]] - answer.Positions[triangle[0]], answer.Positions[triangle[2]] - answer.Positions[triangle[0]]).Length() / 2);
		using (Assert.Multiple())
		{
			// The whole triangle has a half of the first tile, and its left half has three eighths of the second one.
			await Assert.That(area).IsBetween(expectedArea - 0.001f, expectedArea + 0.001f).Because(packing);
			await Assert.That(IsClockwise(answer)).IsTrue();
			await Assert.That(answer.Positions.Zip(answer.UV0!).All(pair => IsInItsPicture(pair.First, pair.Second))).IsTrue();
		}

		// The first tile starts at -0.75. Its pixels are the lower left 100 x 100 of 200 x 400.
		static bool IsInItsPicture(Vector3 position, Vector2 uv)
		{
			float x = position.X + 0.75f;
			float y = position.Y + 0.5f;
			return (Math.Abs(uv.X * 2 - x) < 0.001f || Math.Abs(uv.X * 2 - (x - 1)) < 0.001f) && Math.Abs(uv.Y * 4 - y) < 0.001f;
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ASpriteOnItsSideIsAProblem(bool isPacked)
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		sprite.RD.SettingsRaw = (isPacked ? 1u : 0) | (uint)SpritePackingRotation.Rotate90 << 2;

		await Assert.That(GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false)).Problem)
			.IsEqualTo(isPacked ? "The sprite lies on its side in the atlas, and the viewer cannot turn it back." : null).Because("the bits mean nothing without an atlas");
	}

	[Test]
	public async Task TooManyTilesAreStretched()
	{
		GeometryAnswer answer = GeometryAnswer.Write(new SpriteGeometry(CreateWithBorder(), SpriteDrawMode.Tiled, new Vector2(1e4f, 1e4f), false, false));

		await Assert.That(answer.Indices.Length).IsEqualTo(9 * 6);
	}

	/// <summary>
	/// The place in the texture is not known without its size. The page then shows the sprite in its color.
	/// </summary>
	[Test]
	public async Task ASpriteWithoutATextureHasAShape()
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		sprite.RD.Texture.SetAsset(sprite.Collection, null);

		await Assert.That(GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false)).Positions.Length).IsEqualTo(4);
	}

	[Test]
	public async Task ADamagedOutlineIsAProblem()
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		SetOutline(sprite, [new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)], [0, 1, 2]);
		sprite.RD.VertexData!.VertexCount = 100_000_000;

		await Assert.That(GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false)).Problem).IsEqualTo("There is not enough data for 100000000 vertices.");
	}

	private static ISprite CreateWithBorder()
	{
		ISprite sprite = new ModelTestGame().CreateSprite("Sprite");
		sprite.Border!.SetValues(10, 20, 30, 40);
		return sprite;
	}

	/// <summary>
	/// A sprite whose clear margin was cut off when the game was loaded.
	/// </summary>
	private static ISprite CreateCropped(Vector4? border = null)
	{
		ModelTestGame game = new();
		ISprite sprite = game.CreateSprite("Sprite");
		sprite.Border!.CopyValues(border ?? new Vector4(10, 20, 30, 40));
		sprite.RD.TextureRect.SetValues(70, 80, 60, 200);
		sprite.RD.TextureRectOffset.SetValues(5, 10);
		new SpriteProcessor().Process(new GameData((GameBundle)game.Collection.Bundle, game.Collection.Version, new BaseManager(static _ => { }), null));
		return sprite;
	}

	private static void SetOutline(ISprite sprite, Vector3[] vertices, ushort[] indices)
	{
		VertexDataBlob blob = VertexDataBlob.Create(ModelTestGame.CreateTriangles(vertices), sprite.Collection.Version, EndianType.LittleEndian);
		sprite.RD.VertexData!.Data = blob.Data;
		sprite.RD.VertexData.VertexCount = (uint)blob.VertexCount;
		sprite.RD.VertexData.Channels!.Clear();
		foreach (ChannelInfo channel in blob.Channels)
		{
			sprite.RD.VertexData.Channels.AddNew().CopyValues(channel);
		}
		sprite.RD.IndexBuffer = indices.SelectMany(BitConverter.GetBytes).ToArray();
	}

	private static string GetSteps(IEnumerable<float> values)
	{
		return string.Join(", ", values.Select(value => MathF.Round(value, 3)).Distinct().Order().Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
	}

	/// <summary>
	/// Whether all triangles are clockwise for a camera that looks along the z axis, which is the front in Unity.
	/// </summary>
	private static bool IsClockwise(GeometryAnswer answer)
	{
		return answer.Indices.Chunk(3).All(triangle =>
		{
			(Vector3 a, Vector3 b, Vector3 c) = (answer.Positions[triangle[0]], answer.Positions[triangle[1]], answer.Positions[triangle[2]]);
			return Vector3.Cross(b - a, c - a).Z < 0;
		});
	}
}
