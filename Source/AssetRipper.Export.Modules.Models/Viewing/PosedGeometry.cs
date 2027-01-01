using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The mesh of a character in the pose of the scene. Its vertices are always in the space of the world.
/// </summary>
/// <remarks>
/// Blend shapes are not applied.
/// </remarks>
/// <param name="Renderer">The renderer with the bones.</param>
public sealed record class PosedGeometry(ISkinnedMeshRenderer Renderer) : GeometrySource
{
	/// <inheritdoc/>
	public override string Name => Renderer.MeshP?.Name ?? "";

	/// <inheritdoc/>
	public override ISkinnedMeshRenderer PosedRenderer => Renderer;

	/// <inheritdoc/>
	public override long EstimatedSize => Renderer.MeshP is { } mesh ? MeshGeometry.EstimateSize(mesh) : 0;

	/// <inheritdoc/>
	public override (Vector3 Center, Vector3 Extent) EstimatedBounds
	{
		get
		{
			if (Renderer.MeshP is not { } mesh)
			{
				return default;
			}
			Matrix4x4 world = GetWorldMatrix(new ScenePlaceFinder(), Renderer.GameObject_C2P?.TryGetComponent<ITransform>());
			return (Vector3.Transform(mesh.LocalAABB.Center.CastToStruct(), world), Vector3.TransformNormal(mesh.LocalAABB.Extent.CastToStruct(), world));
		}
	}

	/// <inheritdoc/>
	public override bool TryRead(out MeshData data)
	{
		if (Renderer.MeshP is not { } mesh || !MeshGeometry.TryRead(mesh, out data))
		{
			data = MeshData.Empty;
			return false;
		}

		ScenePlaceFinder places = new();
		if (HasUsableBones(data))
		{
			BlendShapes? blendShapes = null;
			data = PoseBaker.Bake(Renderer, data, bone => GetWorldMatrix(places, bone), ref blendShapes);
		}
		else
		{
			// Without bones, Unity takes the object of the renderer, also when the renderer has a root bone.
			data = Move(data, GetWorldMatrix(places, Renderer.GameObject_C2P?.TryGetComponent<ITransform>()));
		}
		return true;
	}

	/// <summary>
	/// Whether the weights only name bones that the renderer has, and at least one of these bones still exists.
	/// </summary>
	private bool HasUsableBones(MeshData data)
	{
		int count = Math.Min(Renderer.BonesP.Count, data.BindPose?.Length ?? 0);
		if (!data.HasSkin || count == 0)
		{
			return false;
		}

		bool[] exists = Renderer.BonesP.Take(count).Select(static bone => bone is not null).ToArray();
		bool hasBone = false;
		for (uint i = 0; i < data.Skin.Length; i++)
		{
			BoneWeight4 weights = data.TryGetSkinAtIndex(i);
			for (int j = 0; j < BoneWeight4.Count; j++)
			{
				if (weights.Weights[j] == 0)
				{
					continue;
				}
				if (!float.IsFinite(weights.Weights[j]) || weights.Indices[j] < 0 || weights.Indices[j] >= count)
				{
					return false;
				}
				hasBone |= exists[weights.Indices[j]];
			}
		}
		return hasBone;
	}

	private static MeshData Move(MeshData data, Matrix4x4 world)
	{
		return data with
		{
			Vertices = Array.ConvertAll(data.Vertices, vertex => Vector3.Transform(vertex, world)),
			Normals = data.HasNormals ? TurnNormals(data.Normals, world) : null,
		};
	}

	private static Vector3[] TurnNormals(Vector3[] normals, Matrix4x4 world)
	{
		// With an uneven scale, a normal does not turn like a position.
		Matrix4x4 matrix = Matrix4x4.Invert(world, out Matrix4x4 inverse) ? Matrix4x4.Transpose(inverse) : world;
		return Array.ConvertAll(normals, normal => Vector3.TransformNormal(normal, matrix));
	}

	/// <summary>
	/// The place of an object. Unity takes a missing bone as one at the origin of the scene.
	/// </summary>
	private static Matrix4x4 GetWorldMatrix(ScenePlaceFinder places, ITransform? transform)
	{
		return transform is null ? Matrix4x4.Identity : places.Find(transform).World;
	}
}
