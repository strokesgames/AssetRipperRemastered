using SharpGLTF.Animations;
using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Puts sampled tracks on the nodes and meshes of a file.
/// </summary>
/// <remarks>
/// Tracks have Unity's coordinate system until they get here. This is the only place that converts them, so nothing is
/// converted twice.
/// </remarks>
internal static class ModelTracks
{
	/// <param name="node">The node that moves.</param>
	/// <param name="animation">The name from <see cref="AnimationNames"/>. Tracks with the same name end up in one animation.</param>
	/// <param name="track">Local positions.</param>
	public static void SetPosition(NodeBuilder node, string animation, KeyedTrack<Vector3> track)
	{
		node.SetTranslationTrack(animation, track.Convert(GlbCoordinateConversion.ToGltfVector3Convert));
	}

	/// <param name="node">The node that turns.</param>
	/// <param name="animation"><inheritdoc cref="SetPosition" path="/param[@name='animation']"/></param>
	/// <param name="track">Local rotations.</param>
	public static void SetRotation(NodeBuilder node, string animation, KeyedTrack<Quaternion> track)
	{
		node.SetRotationTrack(animation, track.Convert(GlbCoordinateConversion.ToGltfQuaternionConvert));
	}

	/// <param name="node">The node that changes its size.</param>
	/// <param name="animation"><inheritdoc cref="SetPosition" path="/param[@name='animation']"/></param>
	/// <param name="track">Local scales, which are the same in both coordinate systems.</param>
	public static void SetScale(NodeBuilder node, string animation, KeyedTrack<Vector3> track)
	{
		node.SetScaleTrack(animation, track);
	}

	/// <param name="instance">The mesh, which must already have its default weights, one for each target.</param>
	/// <param name="animation"><inheritdoc cref="SetPosition" path="/param[@name='animation']"/></param>
	/// <param name="track">The weights of all targets, in the order of <see cref="BlendShapeLayout"/>.</param>
	public static void SetBlendShapes(InstanceBuilder instance, string animation, KeyedTrack<ArraySegment<float>> track)
	{
		AnimatableProperty<ArraySegment<float>> weights = instance.Content.UseMorphing();
		if (track.Values.Any(value => value.Count != weights.Value.Count))
		{
			throw new ArgumentException($"The mesh has {weights.Value.Count} targets, and every key needs that number of weights.", nameof(track));
		}
		weights.SetTrack(animation, track);
	}
}
