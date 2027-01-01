using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Cuts a polygon to the size of a rectangle.
/// </summary>
internal static class PolygonCutter
{
	/// <summary>
	/// Gets the part of a polygon that is inside of a rectangle. Its corners stay in their order.
	/// </summary>
	/// <param name="corners">A polygon without dents.</param>
	/// <param name="minimum">The lower left corner of the rectangle.</param>
	/// <param name="maximum">The upper right corner of the rectangle.</param>
	/// <returns>The corners. Fewer than three when nothing is left.</returns>
	public static IReadOnlyList<Vector2> Cut(IReadOnlyList<Vector2> corners, Vector2 minimum, Vector2 maximum)
	{
		corners = Cut(corners, corner => corner.X - minimum.X);
		corners = Cut(corners, corner => maximum.X - corner.X);
		corners = Cut(corners, corner => corner.Y - minimum.Y);
		return Cut(corners, corner => maximum.Y - corner.Y);
	}

	/// <summary>
	/// Cuts along one line.
	/// </summary>
	/// <param name="corners">The polygon.</param>
	/// <param name="getDistance">How far a corner is from the line. What is below 0 goes away.</param>
	private static List<Vector2> Cut(IReadOnlyList<Vector2> corners, Func<Vector2, float> getDistance)
	{
		List<Vector2> result = [];
		for (int i = 0; i < corners.Count; i++)
		{
			Vector2 corner = corners[i];
			Vector2 next = corners[(i + 1) % corners.Count];
			float distance = getDistance(corner);
			float nextDistance = getDistance(next);
			if (distance >= 0)
			{
				result.Add(corner);
			}
			if (distance > 0 && nextDistance < 0 || distance < 0 && nextDistance > 0)
			{
				result.Add(Vector2.Lerp(corner, next, distance / (distance - nextDistance)));
			}
		}
		return result;
	}
}
