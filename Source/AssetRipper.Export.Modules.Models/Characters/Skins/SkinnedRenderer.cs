using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// A skinned renderer of the game that belongs into a file.
/// </summary>
/// <param name="Transform">The object that has the renderer.</param>
/// <param name="Renderer">The renderer, which has a mesh.</param>
/// <param name="MeshData">The mesh of the renderer.</param>
/// <param name="Bones">What moves the mesh.</param>
/// <param name="IsHidden">Whether the game does not show the renderer, because it or its object is off.</param>
internal sealed record class SkinnedRenderer(
	ITransform Transform,
	ISkinnedMeshRenderer Renderer,
	MeshData MeshData,
	SkinBones Bones,
	bool IsHidden)
{
	/// <summary>
	/// The end of the names that a mesh has in the file when the game does not show it.
	/// </summary>
	public const string HiddenSuffix = " (hidden)";

	public string Name => Transform.GameObject_C4P!.Name;
}
