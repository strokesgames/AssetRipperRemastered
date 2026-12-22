using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// A clip that was sampled for one animated object. Every track is in Unity's coordinate system and starts at 0.
/// </summary>
/// <param name="Clip">The clip.</param>
/// <param name="Length">The length in seconds, which is 0 for a pose.</param>
/// <param name="Transforms">What moves in the hierarchy, with each Transform once.</param>
/// <param name="BlendShapes">What moves in meshes, with each renderer once.</param>
internal sealed record class SampledClip(
	IAnimationClip Clip,
	float Length,
	IReadOnlyList<SampledTransform> Transforms,
	IReadOnlyList<SampledBlendShapes> BlendShapes);

/// <summary>
/// The movement of one Transform. A track is null when the clip does not touch that property.
/// </summary>
/// <param name="Target">The Transform, which has a node in the file.</param>
/// <param name="Position">Local positions.</param>
/// <param name="Rotation">Local rotations of length 1. Curves of Euler angles are already converted.</param>
/// <param name="Scale">Local scales.</param>
internal sealed record class SampledTransform(
	ITransform Target,
	KeyedTrack<Vector3>? Position,
	KeyedTrack<Quaternion>? Rotation,
	KeyedTrack<Vector3>? Scale);

/// <summary>
/// The movement of all blend shapes of one mesh. glTF has one track for all targets of a mesh together.
/// </summary>
/// <param name="Target">The renderer, whose <see cref="CharacterRenderer.BlendShapes"/> are not null.</param>
/// <param name="Weights">The weights of all targets from <see cref="BlendShapeLayout.SetWeight"/>, not slider positions.</param>
internal sealed record class SampledBlendShapes(
	CharacterRenderer Target,
	KeyedTrack<ArraySegment<float>> Weights);
