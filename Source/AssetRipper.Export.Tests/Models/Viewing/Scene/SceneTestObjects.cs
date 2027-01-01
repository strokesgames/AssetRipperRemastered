using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_157;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_224;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.LOD;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// More objects for a <see cref="ModelTestGame"/>, everything is on.
/// </summary>
internal static class SceneTestObjects
{
	/// <summary>
	/// A mesh with one triangle.
	/// </summary>
	public static IMesh CreateMesh(this ModelTestGame game, string name)
	{
		return game.CreateMesh(name, ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)));
	}

	public static IMaterial CreateMaterial(this ModelTestGame game, string name)
	{
		IMaterial material = game.Collection.CreateMaterial();
		material.Name = name;
		return material;
	}

	public static IMeshRenderer AddMesh(this ModelTestGame game, ITransform transform, IMesh mesh, params IMaterial?[] materials)
	{
		IMeshRenderer renderer = game.AddMesh(transform, mesh);
		renderer.Enabled = true;
		renderer.LightmapIndex_UInt16 = ushort.MaxValue;
		renderer.MaterialsP.AddRange(materials);
		return renderer;
	}

	/// <summary>
	/// Adds a sprite of 100 x 100 pixels, which is one unit large and has its object in the middle.
	/// </summary>
	public static ISprite CreateSprite(this ModelTestGame game, string name)
	{
		ITexture2D texture = game.Collection.CreateTexture2D();
		texture.Name = name;
		texture.Width_C28 = 200;
		texture.Height_C28 = 400;
		ISprite sprite = game.Collection.CreateSprite();
		sprite.Name = name;
		sprite.PixelsToUnits = 100;
		sprite.Rect.SetValues(100, 100, 0, 0);
		// Old versions only store how far the object is from the middle, which is not at all.
		sprite.Pivot?.CopyValues(new Vector2(0.5f));
		sprite.RD.Texture.SetAsset(sprite.Collection, texture);
		return sprite;
	}

	public static ISpriteRenderer AddSprite(this ModelTestGame game, ITransform transform, ISprite? sprite, short layer = 0, short order = 0)
	{
		ISpriteRenderer renderer = ModelTestGame.AddComponent(transform, ClassIDType.SpriteRenderer, game.Collection.CreateSpriteRenderer());
		renderer.Enabled = true;
		renderer.SpriteP = sprite;
		renderer.SortingLayer = layer;
		renderer.SortingOrder = order;
		renderer.Color.SetAsWhite();
		return renderer;
	}

	/// <summary>
	/// Adds an object with a rectangle. By default, its anchors and its pivot are in the middle.
	/// </summary>
	public static ITransform CreateRect(this ModelTestGame game, string name, ITransform? parent, Vector2 position, Vector2 size, Vector2? anchorMin = null, Vector2? anchorMax = null, Vector2? pivot = null)
	{
		IGameObject gameObject = game.Collection.CreateGameObject();
		gameObject.Name = name;
		gameObject.SetIsActive(true);
		IRectTransform rect = game.Collection.CreateRectTransform();
		rect.AnchoredPosition!.CopyValues(position);
		rect.SizeDelta.CopyValues(size);
		rect.AnchorMin.CopyValues(anchorMin ?? new Vector2(0.5f));
		rect.AnchorMax.CopyValues(anchorMax ?? new Vector2(0.5f));
		rect.Pivot.CopyValues(pivot ?? new Vector2(0.5f));
		ITransform transform = (ITransform)rect;
		// This is what Unity stores: x and y of the local position are 0.
		transform.LocalPosition_C4.CopyValues(Vector3.Zero);
		transform.LocalRotation_C4.CopyValues(Quaternion.Identity);
		transform.LocalScale_C4.CopyValues(Vector3.One);
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.RectTransform, transform);
		if (parent is not null)
		{
			transform.Father_C4P = parent;
			parent.Children_C4P.Add(transform);
		}
		return transform;
	}

	public static ICanvas AddCanvas(this ModelTestGame game, ITransform transform, RenderMode_2 mode)
	{
		ICanvas canvas = ModelTestGame.AddComponent(transform, ClassIDType.Canvas, game.Collection.CreateCanvas());
		canvas.Enabled = 1;
		canvas.RenderModeE = mode;
		return canvas;
	}

	/// <summary>
	/// Gives the scene as many light maps as there are textures.
	/// </summary>
	public static void AddLightmaps(this ModelTestGame game, params ITexture2D?[] textures)
	{
		ILightmapSettings settings = game.Collection.CreateLightmapSettings();
		foreach (ITexture2D? texture in textures)
		{
			settings.Lightmaps.AddNew().Lightmap.SetAsset(settings.Collection, texture);
		}
	}

	/// <summary>
	/// Adds a group with one renderer for each level, the most detailed one first.
	/// </summary>
	public static ILODGroup AddLevels(this ModelTestGame game, ITransform transform, params IRenderer[] levels)
	{
		ILODGroup group = ModelTestGame.AddComponent(transform, ClassIDType.LODGroup, game.Collection.CreateLODGroup());
		group.Enabled = true;
		foreach (IRenderer renderer in levels)
		{
			ILOD level = group.LODs.AddNew();
			level.Renderers.AddNew().Renderer.SetAsset(group.Collection, renderer);
		}
		return group;
	}
}
