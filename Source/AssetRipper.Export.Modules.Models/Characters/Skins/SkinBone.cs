using AssetRipper.SourceGenerated.Classes.ClassID_4;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// A bone of a skinned renderer.
/// </summary>
/// <param name="Transform">The object that is the bone, or null when it does not exist any more, see <see cref="MissingBone"/>.</param>
/// <param name="InverseBindMatrix">What brings a vertex of the mesh into the space of the bone, in the coordinate system of glTF.</param>
internal readonly record struct SkinBone(ITransform? Transform, Matrix4x4 InverseBindMatrix);
