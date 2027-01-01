using AssetRipper.Export.Modules.Models.Viewing;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Model;

/// <summary>
/// A saved object after it was read again, with validation.
/// </summary>
/// <param name="Content">The file.</param>
/// <param name="Note">What the viewer says about it.</param>
internal sealed record class SavedObject(ModelRoot Content, string? Note)
{
	/// <summary>
	/// Saves an object of a scene that can be saved.
	/// </summary>
	public static SavedObject Save(ViewerScene scene, int index)
	{
		using MemoryStream stream = new();
		if (!ObjectModelWriter.TryWrite(scene, index, stream, out string? note, out string? error))
		{
			throw new InvalidOperationException(error);
		}
		return new SavedObject(ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())), note);
	}

	/// <summary>
	/// The names of all nodes, parents before children.
	/// </summary>
	public string Names => string.Join(' ', Content.LogicalNodes.Select(node => node.Name));

	/// <summary>
	/// The triangles as they are seen from their front, in Unity's coordinates.
	/// </summary>
	public IReadOnlyList<string> GetTriangles()
	{
		return Triangle.Describe(Content.LogicalNodes.Where(node => node.Mesh is not null).SelectMany(GetTriangles));
	}

	private static IEnumerable<Triangle> GetTriangles(Node node)
	{
		Matrix4x4 world = node.WorldMatrix;
		foreach (MeshPrimitive primitive in node.Mesh.Primitives)
		{
			Vector3[] positions = primitive.GetVertexAccessor("POSITION").AsVector3Array().Select(position => Vector3.Transform(position, world) * new Vector3(-1, 1, 1)).ToArray();
			foreach ((int a, int b, int c) in primitive.GetTriangleIndices())
			{
				// The front is where the corners go around against the clock, unless the node is mirrored. In Unity's coordinates that is with the clock.
				yield return world.GetDeterminant() < 0 ? new Triangle(positions[a], positions[b], positions[c]) : new Triangle(positions[c], positions[b], positions[a]);
			}
		}
	}
}
