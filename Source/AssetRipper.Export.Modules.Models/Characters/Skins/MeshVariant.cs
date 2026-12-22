using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// What makes two meshes in a file different although they come from the same mesh of the game.
/// </summary>
/// <param name="Materials">The materials of the renderer.</param>
/// <param name="Sliders">The positions of the blend shapes. SharpGLTF stores them in the mesh, so renderers with different ones cannot share it.</param>
/// <param name="IsHidden">Whether the name of the mesh says that the game does not show it.</param>
/// <param name="IsSkinned">Whether the vertices have weights.</param>
/// <param name="JointsByBone"><inheritdoc cref="SkinBinding.JointsByBone" path="/summary"/></param>
internal sealed record class MeshVariant(IMaterial?[] Materials, float[] Sliders, bool IsHidden, bool IsSkinned, int[]? JointsByBone)
{
	public bool IsEqualTo(MeshVariant other)
	{
		return IsHidden == other.IsHidden
			&& IsSkinned == other.IsSkinned
			&& Materials.AsSpan().SequenceEqual(other.Materials)
			&& Sliders.AsSpan().SequenceEqual(other.Sliders)
			&& JointsByBone.AsSpan().SequenceEqual(other.JointsByBone);
	}

	/// <summary>
	/// Replaces the bones of the vertices with the joints of the skeleton, or removes them.
	/// </summary>
	public MeshData ApplyTo(MeshData meshData)
	{
		if (!IsSkinned)
		{
			return meshData with { Skin = null };
		}
		if (JointsByBone is null)
		{
			return meshData;
		}

		BoneWeight4[] skin = new BoneWeight4[meshData.Vertices.Length];
		for (uint i = 0; i < skin.Length; i++)
		{
			BoneWeight4 weights = meshData.TryGetSkinAtIndex(i);
			for (int j = 0; j < BoneWeight4.Count; j++)
			{
				weights.Indices[j] = weights.Weights[j] == 0 ? 0 : JointsByBone[weights.Indices[j]];
			}
			skin[i] = weights;
		}
		return meshData with { Skin = skin };
	}
}
