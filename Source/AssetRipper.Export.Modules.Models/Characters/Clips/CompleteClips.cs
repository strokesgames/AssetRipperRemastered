using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Gives every clip of an object a key for everything that any of its clips moves.
/// </summary>
/// <remarks>
/// glTF and Unity return whatever a clip does not move to its rest pose. Blender leaves it where the clip before it put it, so
/// switching from one clip to another would mix their poses.
/// </remarks>
internal static class CompleteClips
{
	/// <param name="clips">All clips of one animated object.</param>
	/// <param name="model">The file, which has the rest pose.</param>
	/// <returns>The same clips, with one key in the rest pose where a clip had no track.</returns>
	public static IReadOnlyList<SampledClip> Create(IReadOnlyList<SampledClip> clips, CharacterModel model)
	{
		if (clips.Count < 2)
		{
			return clips;
		}

		SampledTransform[] allTransforms = clips.SelectMany(clip => clip.Transforms).GroupBy(transform => transform.Target).Select(group => new SampledTransform(
			group.Key,
			group.FirstOrDefault(transform => transform.Position is not null)?.Position,
			group.FirstOrDefault(transform => transform.Rotation is not null)?.Rotation,
			group.FirstOrDefault(transform => transform.Scale is not null)?.Scale)).ToArray();
		SampledTransform[] restTransforms = allTransforms.Select(transform => GetRest(transform, model)).ToArray();
		SampledBlendShapes[] restBlendShapes = clips.SelectMany(clip => clip.BlendShapes).Select(shapes => shapes.Target).Distinct().Select(GetRest).ToArray();
		return clips.Select(clip => Complete(clip, restTransforms, restBlendShapes)).ToArray();
	}

	private static SampledClip Complete(SampledClip clip, SampledTransform[] restTransforms, SampledBlendShapes[] restBlendShapes)
	{
		Dictionary<ITransform, SampledTransform> transforms = clip.Transforms.ToDictionary(transform => transform.Target);
		Dictionary<CharacterRenderer, SampledBlendShapes> blendShapes = clip.BlendShapes.ToDictionary(shapes => shapes.Target);
		return clip with
		{
			Transforms = restTransforms.Select(rest => transforms.TryGetValue(rest.Target, out SampledTransform? own)
				? new SampledTransform(rest.Target, own.Position ?? rest.Position, own.Rotation ?? rest.Rotation, own.Scale ?? rest.Scale)
				: rest).ToArray(),
			BlendShapes = restBlendShapes.Select(rest => blendShapes.GetValueOrDefault(rest.Target) ?? rest).ToArray(),
		};
	}

	/// <summary>
	/// The rest pose of a Transform, for the same properties that a sampled one has.
	/// </summary>
	private static SampledTransform GetRest(SampledTransform moved, CharacterModel model)
	{
		if (!model.TryGetNode(moved.Target, out NodeBuilder? node))
		{
			throw new ArgumentException("A sampled Transform has no node in the file.", nameof(moved));
		}
		RestPose rest = RestPose.FromNode(node);
		return new SampledTransform(
			moved.Target,
			moved.Position is null ? null : KeyedTrack<Vector3>.Constant(rest.Position),
			moved.Rotation is null ? null : KeyedTrack<Quaternion>.Constant(rest.Rotation),
			moved.Scale is null ? null : KeyedTrack<Vector3>.Constant(rest.Scale));
	}

	private static SampledBlendShapes GetRest(CharacterRenderer renderer)
	{
		return new SampledBlendShapes(renderer, KeyedTrack<ArraySegment<float>>.Constant(BlendShapeWeightsCurve.GetRestWeights(renderer)));
	}
}
