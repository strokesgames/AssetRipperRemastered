using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.BlendShapeData;
using AssetRipper.SourceGenerated.Subclasses.BlendShapeVertex;
using AssetRipper.SourceGenerated.Subclasses.MeshBlendShape;
using AssetRipper.SourceGenerated.Subclasses.MeshBlendShapeChannel;
using AssetRipper.SourceGenerated.Subclasses.MeshBlendShapeVertex;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The blend shapes of a mesh, as morph targets.
/// </summary>
/// <remarks>
/// Changes of the tangents are left out. Programs that need tangents calculate them from the moved mesh.
/// </remarks>
/// <param name="layout">Which target belongs to which shape.</param>
/// <param name="targets">The changes of each target. Vertices that do not change are not in the list.</param>
internal sealed class BlendShapes(BlendShapeLayout layout, IReadOnlyList<BlendShapeDelta[]> targets)
{
	/// <summary>
	/// The file has every target for every vertex, so a few hundred shapes of a large mesh can take gigabytes.
	/// </summary>
	private const long MaxSize = 1L << 30;

	/// <summary>
	/// The slider position that Unity 4.1 and 4.2 use for every shape. They do not store it.
	/// </summary>
	private const float DefaultFrameWeight = 100;

	public BlendShapeLayout Layout { get; } = layout;

	public IReadOnlyList<BlendShapeDelta[]> Targets { get; } = targets;

	/// <summary>
	/// Whether a mesh has blend shapes at all.
	/// </summary>
	public static bool AreIn(IMesh mesh) => mesh.Has_Shapes() && mesh.Shapes.Shapes.Count > 0 || mesh.Has_ShapesList() && mesh.ShapesList.Count > 0;

	/// <summary>
	/// Reads the blend shapes of a mesh.
	/// </summary>
	/// <param name="mesh">The mesh.</param>
	/// <param name="vertexCount">The number of its vertices.</param>
	/// <param name="problem">What is missing in the result, as the end of a sentence that starts with "because", or null.</param>
	/// <param name="maxSize">The size in the file from which on the shapes are left out. The normals already go at half of it.</param>
	/// <returns>Null when the mesh has no shapes or they cannot be used.</returns>
	public static BlendShapes? Read(IMesh mesh, int vertexCount, out string? problem, long maxSize = MaxSize)
	{
		problem = null;
		List<BlendShapeChannel> channels = [];
		List<BlendShapeDelta[]> targets = [];
		bool isComplete = !mesh.Has_Shapes() || TryRead(mesh.Shapes, vertexCount, channels, targets);
		if (mesh.Has_ShapesList())
		{
			isComplete = TryRead(mesh, vertexCount, channels, targets);
		}

		if (!isComplete)
		{
			problem = "the data of the shapes is damaged";
			return null;
		}
		if (targets.Count == 0)
		{
			return null;
		}

		long size = (long)targets.Count * vertexCount * (2 * 3 * sizeof(float));
		if (size > maxSize)
		{
			problem = "the shapes would take too much space";
			return null;
		}
		if (size > maxSize / 2)
		{
			problem = "the normals of the shapes would take too much space";
			targets = targets.ConvertAll(deltas => Array.ConvertAll(deltas, delta => delta with { Normal = default }));
		}
		return new BlendShapes(new BlendShapeLayout(channels), targets);
	}

	/// <summary>
	/// The same shapes for a mesh whose vertices were moved.
	/// </summary>
	/// <param name="vertexTransforms">What moved each vertex.</param>
	public BlendShapes Transform(IReadOnlyList<Matrix4x4> vertexTransforms)
	{
		BlendShapeDelta[][] result = new BlendShapeDelta[Targets.Count][];
		for (int i = 0; i < result.Length; i++)
		{
			result[i] = Array.ConvertAll(Targets[i], delta => new BlendShapeDelta(
				delta.Vertex,
				Vector3.TransformNormal(delta.Position, vertexTransforms[delta.Vertex]),
				Vector3.TransformNormal(delta.Normal, vertexTransforms[delta.Vertex])));
		}
		return new BlendShapes(Layout, result);
	}

	private static bool TryRead(IBlendShapeData data, int vertexCount, List<BlendShapeChannel> channels, List<BlendShapeDelta[]> targets)
	{
		foreach (MeshBlendShapeChannel channel in data.Channels)
		{
			if (!IsInside(channel.FrameIndex, channel.FrameCount, Math.Min(data.Shapes.Count, data.FullWeights.Count)))
			{
				return false;
			}

			float[] frameWeights = new float[channel.FrameCount];
			for (int i = 0; i < frameWeights.Length; i++)
			{
				int frame = channel.FrameIndex + i;
				frameWeights[i] = data.FullWeights[frame];
				MeshBlendShape_4_3 shape = data.Shapes[frame];
				if (!float.IsFinite(frameWeights[i]) || !IsInside(shape.FirstVertex, shape.VertexCount, data.Vertices.Count))
				{
					return false;
				}

				List<BlendShapeDelta> deltas = [];
				for (uint j = 0; j < shape.VertexCount; j++)
				{
					BlendShapeVertex vertex = data.Vertices[(int)(shape.FirstVertex + j)];
					if (!TryAdd(deltas, vertex.Index, vertex.Vertex.CastToStruct(), vertex.Normal.CastToStruct(), vertexCount))
					{
						return false;
					}
				}
				targets.Add(deltas.ToArray());
			}
			channels.Add(new BlendShapeChannel(channel.Name.String, channel.NameHash, frameWeights));
		}
		return true;
	}

	/// <summary>
	/// Reads the format of Unity 4.1 and 4.2, where a shape has one frame and keeps its own name.
	/// </summary>
	private static bool TryRead(IMesh mesh, int vertexCount, List<BlendShapeChannel> channels, List<BlendShapeDelta[]> targets)
	{
		foreach (MeshBlendShape_4_1 shape in mesh.ShapesList!)
		{
			if (!IsInside(shape.FirstVertex, shape.VertexCount, mesh.ShapeVertices!.Count))
			{
				return false;
			}

			List<BlendShapeDelta> deltas = [];
			for (uint i = 0; i < shape.VertexCount; i++)
			{
				MeshBlendShapeVertex vertex = mesh.ShapeVertices[(int)(shape.FirstVertex + i)];
				if (!TryAdd(deltas, vertex.Index, vertex.Vertex.CastToStruct(), vertex.Normal.CastToStruct(), vertexCount))
				{
					return false;
				}
			}
			targets.Add(deltas.ToArray());
			channels.Add(new BlendShapeChannel(shape.Name.String, ClipTargets.HashPath(shape.Name.String), [DefaultFrameWeight]));
		}
		return true;
	}

	/// <returns>False when the data cannot be right.</returns>
	private static bool TryAdd(List<BlendShapeDelta> deltas, long vertex, Vector3 position, Vector3 normal, int vertexCount)
	{
		if (vertex < 0 || vertex >= vertexCount || !IsFinite(position) || !IsFinite(normal))
		{
			return false;
		}
		if (position != default || normal != default)
		{
			deltas.Add(new BlendShapeDelta((int)vertex, position, normal));
		}
		return true;
	}

	private static bool IsInside(long start, long count, int length) => start >= 0 && count >= 0 && start + count <= length;

	private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
