using AssetRipper.SourceGenerated.Classes.ClassID_224;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The rectangle of an <see cref="IRectTransform"/>, in which its children have their anchors.
/// </summary>
/// <param name="Size">The width and height. Both are 0 for an object that has no rectangle.</param>
/// <param name="Pivot">Where in the rectangle the place of the object is, from 0 to 1.</param>
internal readonly record struct RectPlace(Vector2 Size, Vector2 Pivot);

/// <summary>
/// Calculates the places of <see cref="IRectTransform"/>s.
/// </summary>
/// <remarks>
/// Unity does not store x and y of their local position. Both are 0 in the file, and the place comes from the anchors in the rectangle of the parent.
/// </remarks>
internal static class RectPlaces
{
	/// <summary>
	/// The rectangle of a canvas that covers the screen. How large the screen is, only the running game knows.
	/// </summary>
	public static RectPlace Screen { get; } = new(new Vector2(1920, 1080), new Vector2(0.5f, 0.5f));

	/// <summary>
	/// Gets the matrix from the space of an object to the space of its parent.
	/// </summary>
	/// <param name="transform">The object.</param>
	/// <param name="parent">The rectangle of the parent.</param>
	/// <param name="rect">The rectangle of the object, for its children.</param>
	public static Matrix4x4 GetLocalMatrix(ITransform transform, RectPlace parent, out RectPlace rect)
	{
		Matrix4x4 matrix = transform.ToTransformation();
		if (transform is not IRectTransform rectTransform)
		{
			rect = default;
			return matrix;
		}

		Vector2 anchorMin = rectTransform.AnchorMin.CastToStruct();
		Vector2 pivot = rectTransform.Pivot.CastToStruct();
		Vector2 stretched = (rectTransform.AnchorMax.CastToStruct() - anchorMin) * parent.Size;
		Vector2 anchoredPosition = (rectTransform.Has_AnchoredPosition() ? rectTransform.AnchoredPosition : rectTransform.Position)?.CastToStruct() ?? default;

		rect = new RectPlace(stretched + rectTransform.SizeDelta.CastToStruct(), pivot);
		Vector2 position = (anchorMin - parent.Pivot) * parent.Size + stretched * pivot + anchoredPosition;
		matrix.M41 = position.X;
		matrix.M42 = position.Y;
		return matrix;
	}
}
