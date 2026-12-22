using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// A GLB file with the skinned renderers of some objects, which can be looked at in Unity's coordinate system.
/// </summary>
internal sealed class SkinTestFile
{
	private SkinTestFile(CharacterModel model, ModelRoot content)
	{
		Model = model;
		Content = content;
	}

	/// <summary>
	/// What the file was made from.
	/// </summary>
	public CharacterModel Model { get; }

	/// <summary>
	/// The file after it was written and read again, with validation.
	/// </summary>
	public ModelRoot Content { get; }

	/// <summary>
	/// The lines that the export writes to the log.
	/// </summary>
	public string Report => string.Join('\n', Model.Report.GetLines());

	public static SkinTestFile CreatePrefab(ITransform root) => Create(false, root);

	public static SkinTestFile CreateScene(params ITransform[] roots) => Create(true, roots);

	/// <summary>
	/// The node with a mesh. The object of the renderer has a node of the same name without one.
	/// </summary>
	public Node GetMeshNode(string name) => Content.LogicalNodes.Single(node => node.Name == name && node.Mesh is not null);

	/// <summary>
	/// The place of every corner of every triangle, in the order of the mesh in the game.
	/// </summary>
	public Vector3[] GetCorners(string name) => GetCorners(GetMeshNode(name));

	/// <inheritdoc cref="GetCorners(string)"/>
	public static Vector3[] GetCorners(Node node)
	{
		return node.Mesh.Primitives.SelectMany(primitive => GetCorners(node, primitive)).ToArray();
	}

	private static SkinTestFile Create(bool isScene, params ITransform[] roots)
	{
		CharacterModel model = GlbLevelBuilder.BuildCharacterModel(roots.Select(root => root.GameObject_C4P!), isScene);
		new SkinStep().AddTo(model);
		using MemoryStream stream = new();
		if (!GlbWriter.TryWrite(model.Scene, model.NodeNames.Restore, stream, out string? errorMessage))
		{
			throw new InvalidOperationException(errorMessage);
		}
		return new SkinTestFile(model, ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())));
	}

	private static IEnumerable<Vector3> GetCorners(Node node, MeshPrimitive primitive)
	{
		Vector3[] positions = primitive.GetVertexAccessor("POSITION").AsVector3Array().ToArray();
		for (int target = 0; target < primitive.MorphTargetsCount; target++)
		{
			IList<Vector3> deltas = primitive.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array();
			for (int i = 0; i < positions.Length; i++)
			{
				positions[i] += deltas[i] * node.Mesh.MorphWeights[target];
			}
		}

		if (node.Skin is null)
		{
			positions = Array.ConvertAll(positions, position => Vector3.Transform(position, GetWorldMatrix(node)));
		}
		else
		{
			Matrix4x4[] matrices = new Matrix4x4[node.Skin.JointsCount];
			for (int i = 0; i < matrices.Length; i++)
			{
				(Node joint, Matrix4x4 inverseBindMatrix) = node.Skin.GetJoint(i);
				matrices[i] = inverseBindMatrix * GetWorldMatrix(joint);
			}
			IList<Vector4> joints = primitive.GetVertexAccessor("JOINTS_0").AsVector4Array();
			IList<Vector4> weights = primitive.GetVertexAccessor("WEIGHTS_0").AsVector4Array();
			for (int i = 0; i < positions.Length; i++)
			{
				Vector3 result = default;
				for (int j = 0; j < 4; j++)
				{
					result += Vector3.Transform(positions[i], matrices[(int)joints[i][j]]) * weights[i][j];
				}
				positions[i] = result;
			}
		}

		// The x axis points the other way in glTF, and so the triangles go around in the opposite direction.
		foreach ((int a, int b, int c) in primitive.GetTriangleIndices())
		{
			foreach (int index in (int[])[c, b, a])
			{
				yield return new Vector3(-positions[index].X, positions[index].Y, positions[index].Z);
			}
		}
	}

	/// <summary>
	/// Calculates the place of a node. SharpGLTF can do that as well, but not for a scale of zero.
	/// </summary>
	public static Matrix4x4 GetWorldMatrix(Node node)
	{
		Matrix4x4 result = Matrix4x4.Identity;
		for (Node? current = node; current is not null; current = current.VisualParent)
		{
			AffineTransform local = current.LocalTransform.GetDecomposed();
			result *= Matrix4x4.CreateScale(local.Scale) * Matrix4x4.CreateFromQuaternion(local.Rotation) * Matrix4x4.CreateTranslation(local.Translation);
		}
		return result;
	}
}
