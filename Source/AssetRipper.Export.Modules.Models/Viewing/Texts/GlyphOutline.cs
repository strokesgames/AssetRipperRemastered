using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// One point of an outline. Between two points on the curve there is a line, and a point beside the curve bends it.
/// </summary>
/// <param name="Place">The place.</param>
/// <param name="IsOnCurve">Whether the outline goes through it.</param>
internal readonly record struct GlyphPoint(Vector2 Place, bool IsOnCurve);

/// <summary>
/// The outline of a letter: closed rounds of points. What is inside of them is filled.
/// </summary>
/// <param name="Rounds">The points of each round.</param>
internal sealed record class GlyphOutline(IReadOnlyList<GlyphPoint[]> Rounds)
{
	/// <summary>
	/// Nothing, like a space.
	/// </summary>
	public static GlyphOutline Empty { get; } = new([]);

	/// <summary>
	/// Moves all points.
	/// </summary>
	public GlyphOutline Transform(Func<Vector2, Vector2> move)
	{
		return new([.. Rounds.Select(round => Array.ConvertAll(round, point => point with { Place = move(point.Place) }))]);
	}

	/// <summary>
	/// The box around all points, also the ones beside the curve. That is how the sizes of letters are measured.
	/// </summary>
	public (Vector2 Low, Vector2 High) GetBox()
	{
		Vector2 low = new(float.PositiveInfinity);
		Vector2 high = new(float.NegativeInfinity);
		foreach (GlyphPoint[] round in Rounds)
		{
			foreach (GlyphPoint point in round)
			{
				low = Vector2.Min(low, point.Place);
				high = Vector2.Max(high, point.Place);
			}
		}
		return Rounds.Count == 0 ? default : (low, high);
	}
}
