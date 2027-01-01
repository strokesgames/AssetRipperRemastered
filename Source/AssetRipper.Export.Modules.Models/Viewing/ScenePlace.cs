using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The place of an object in the scene, and what its children need to find theirs.
/// </summary>
/// <param name="World">Turns the space of the object into the space of the scene.</param>
/// <param name="Rect">The rectangle of the object.</param>
/// <param name="Canvas">The kind of canvas that the object is, or that it is below.</param>
internal readonly record struct ScenePlace(Matrix4x4 World, RectPlace Rect, CanvasKind Canvas)
{
	/// <summary>
	/// The parent of the objects that have none.
	/// </summary>
	public static ScenePlace Top { get; } = new(Matrix4x4.Identity, default, CanvasKind.None);

	/// <summary>
	/// Gets the place of a child of this object.
	/// </summary>
	/// <param name="child">The child.</param>
	/// <param name="canvas">The canvas component of the child, or null.</param>
	public ScenePlace GetChild(ITransform child, ICanvas? canvas)
	{
		CanvasKind kind = Canvas;
		// A canvas below another one is a part of it, whatever its own mode says.
		if (kind is CanvasKind.None && canvas is not null)
		{
			if (canvas.RenderModeE is not RenderMode_2.World)
			{
				// The running game sets the place and size of such a canvas. In the file, its scale is often 0.
				return new ScenePlace(Matrix4x4.Identity, RectPlaces.Screen, CanvasKind.Screen);
			}
			kind = CanvasKind.World;
		}
		Matrix4x4 local = RectPlaces.GetLocalMatrix(child, Rect, out RectPlace rect);
		return new ScenePlace(local * World, rect, kind);
	}
}
