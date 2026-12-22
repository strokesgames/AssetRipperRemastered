using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Moves vertices that are at the same place apart, by the smallest steps that a number can make.
/// </summary>
internal sealed class VertexSeparator(MeshData meshData)
{
	private readonly Dictionary<Vector3, int> stepsByPlace = new();

	/// <summary>
	/// A copy of the vertices, with the ones that were moved.
	/// </summary>
	public Vector3[] Vertices { get; } = (Vector3[])meshData.Vertices.Clone();

	/// <summary>
	/// Gives a vertex a place of its own.
	/// </summary>
	public void Separate(uint vertex)
	{
		// Every vertex of a place gets a different number of steps, so it stays apart from all the others.
		Vector3 place = meshData.Vertices[vertex];
		int steps = stepsByPlace.GetValueOrDefault(place) + 1;
		stepsByPlace[place] = steps;
		Vertices[vertex].X = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(place.X) + steps);
	}
}
