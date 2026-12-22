using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// A skinned renderer that is in the file.
/// </summary>
/// <param name="Transform">The object that has the renderer. A clip finds the blend shapes through its path.</param>
/// <param name="Renderer">The renderer.</param>
/// <param name="Instance">
/// The mesh in the file. When <paramref name="BlendShapes"/> is not null, its default weights are already set.
/// </param>
/// <param name="MovedBy">
/// The Transforms that move the mesh directly: the bones that it uses, or <paramref name="Transform"/> when it became a rigid
/// mesh. A clip also moves the mesh when it moves a parent of one of them. Empty when nothing in the file moves the mesh.
/// </param>
/// <param name="BlendShapes">The morph targets of the mesh in the file, or null when it has none.</param>
/// <param name="IsHidden">Whether the game does not show the renderer, because it or its object is off.</param>
internal sealed record class CharacterRenderer(
	ITransform Transform,
	ISkinnedMeshRenderer Renderer,
	InstanceBuilder Instance,
	IReadOnlyList<ITransform> MovedBy,
	BlendShapeLayout? BlendShapes,
	bool IsHidden);
