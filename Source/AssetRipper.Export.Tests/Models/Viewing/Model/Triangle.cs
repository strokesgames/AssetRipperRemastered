using System.Globalization;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Model;

/// <summary>
/// A triangle in Unity's coordinates. From its front, the corners go around with the clock.
/// </summary>
internal readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C)
{
	/// <summary>
	/// Moves a triangle of a mesh to its place. The game turns the triangles of a mirrored object around, so that their front stays outside.
	/// </summary>
	public Triangle Transform(Matrix4x4 matrix)
	{
		Triangle moved = new(Vector3.Transform(A, matrix), Vector3.Transform(B, matrix), Vector3.Transform(C, matrix));
		return matrix.GetDeterminant() < 0 ? new Triangle(moved.C, moved.B, moved.A) : moved;
	}

	/// <summary>
	/// The triangles as text, rounded and in a fixed order, so that two ways to calculate them can be compared.
	/// </summary>
	public static IReadOnlyList<string> Describe(IEnumerable<Triangle> triangles)
	{
		return triangles.Select(triangle => triangle.Normalize().ToString()).Order(StringComparer.Ordinal).ToArray();
	}

	/// <summary>
	/// The same triangle with the smallest corner first.
	/// </summary>
	private Triangle Normalize()
	{
		Triangle[] same = [this, new(B, C, A), new(C, A, B)];
		return same.MinBy(triangle => Describe(triangle.A), StringComparer.Ordinal);
	}

	public override string ToString()
	{
		return $"{Describe(A)} {Describe(B)} {Describe(C)}";
	}

	private static string Describe(Vector3 position)
	{
		return string.Create(CultureInfo.InvariantCulture, $"({Round(position.X)}, {Round(position.Y)}, {Round(position.Z)})");
	}

	/// <summary>
	/// Rounds to 0.01 and has no negative zero.
	/// </summary>
	private static string Round(float value)
	{
		return (MathF.Round(value * 100) / 100 + 0f).ToString("0.00", CultureInfo.InvariantCulture);
	}
}
