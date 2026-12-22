using SharpGLTF.Geometry;
using SharpGLTF.Materials;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The mesh of one or more skinned renderers, ready for the file.
/// </summary>
/// <param name="Builder">The mesh.</param>
/// <param name="BlendShapes">Its blend shapes, or null when it has none in the file.</param>
/// <param name="BlendShapeProblem">What the blend shapes lack, as the end of a sentence that starts with "because", or null.</param>
internal sealed record class CharacterMesh(IMeshBuilder<MaterialBuilder> Builder, BlendShapeLayout? BlendShapes, string? BlendShapeProblem);
