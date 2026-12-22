using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Adds the clips of all objects in a file as animations.
/// </summary>
/// <param name="maxTrackCount">The largest number of tracks in one file.</param>
/// <param name="maxTrackCountForLookalikes"><inheritdoc cref="AnimatedObjectGroup.DefaultMaxTrackCount" path="/summary"/></param>
internal sealed class ClipStep(int maxTrackCount = TrackBudget.DefaultTrackCount, int maxTrackCountForLookalikes = AnimatedObjectGroup.DefaultMaxTrackCount) : ICharacterStep
{
	/// <summary>
	/// The reasons in the log, as the end of a sentence that starts with "because".
	/// </summary>
	public const string ErrorReason = "of an error";
	public const string CopyReason = "the clips move a copy of the skeleton";
	public const string NothingVisibleReason = "the clips move no visible mesh";
	public const string NoMeshReason = "the hierarchy has no visible mesh";
	public const string LookalikeReason = "the file has many already and an object with other meshes has the same ones";
	public const string SharedReason = "an equal object has the same ones";
	public const string SeparateRootMotionReason = "it is stored apart from the bones";
	public const string TooLargeReason = "the file would become too large";

	public void AddTo(CharacterModel model)
	{
		MovedMeshes meshes = new(model);
		ClipReader reader = new();
		AnimatedObject[] objects = FindObjects(model, reader);
		Report(model.Report, objects, reader, meshes);

		IReadOnlyList<AnimatedObjectGroup> groups = AnimatedObjectGroup.Create(objects.Where(animatedObject => animatedObject.Clips.Count > 0), model, meshes, maxTrackCountForLookalikes);
		ClipSampler sampler = new(reader);
		AnimationNames names = new(groups.Sum(group => group.Animated.Count) > 1);
		TrackBudget budget = new(maxTrackCount);
		foreach (AnimatedObjectGroup group in groups)
		{
			bool isAnimated = false;
			foreach (AnimatedObject animatedObject in group.Animated)
			{
				try
				{
					isAnimated |= TryAdd(model, animatedObject, sampler, names, budget);
				}
				catch (Exception ex) when (ExportFailure.IsLimitedToOneCollection(ex))
				{
					ReportError(model.Report, animatedObject.Name, ex);
				}
			}
			foreach (AnimatedObject animatedObject in isAnimated ? group.Others : [])
			{
				model.Report.Add(CharacterFinding.SharedClips, animatedObject.Name, SharedReason);
			}
			foreach (AnimatedObject animatedObject in isAnimated ? group.Lookalikes : [])
			{
				model.Report.Add(CharacterFinding.SharedClips, animatedObject.Name, LookalikeReason);
			}
		}
	}

	private static AnimatedObject[] FindObjects(CharacterModel model, ClipReader reader)
	{
		List<AnimatedObject> result = [];
		foreach (ITransform transform in model.Transforms)
		{
			try
			{
				if (AnimatedObject.Find(transform, model, reader) is { } animatedObject)
				{
					result.Add(animatedObject);
				}
			}
			catch (Exception ex) when (ExportFailure.IsLimitedToOneCollection(ex))
			{
				ReportError(model.Report, transform.GameObject_C4P?.Name.String ?? "", ex);
			}
		}
		return result.ToArray();
	}

	/// <summary>
	/// Adds all clips of one object.
	/// </summary>
	/// <returns>Whether the object is animated in the file.</returns>
	private static bool TryAdd(CharacterModel model, AnimatedObject animatedObject, ClipSampler sampler, AnimationNames names, TrackBudget budget)
	{
		List<SampledClip> sampledClips = [];
		foreach (PlayedClip played in animatedObject.Clips)
		{
			if (sampler.TrySample(played, animatedObject.Targets, animatedObject.HasRootMotion, out SampledClip? sampled, out string? reason))
			{
				sampledClips.Add(sampled);
			}
			else
			{
				model.Report.Add(CharacterFinding.LeftOutClip, played.Name, reason);
			}
		}

		IReadOnlyList<SampledClip> clips = CompleteClips.Create(sampledClips, model);
		if (!budget.TryAdd(clips))
		{
			foreach (SampledClip clip in clips)
			{
				model.Report.Add(CharacterFinding.LeftOutClip, clip.Clip.Name_C74, TooLargeReason);
			}
			return false;
		}

		foreach (SampledClip clip in clips)
		{
			Write(model, clip, names.Add(clip.Clip.Name_C74, animatedObject.Name));
		}
		return clips.Count > 0;
	}

	private static void Write(CharacterModel model, SampledClip clip, string name)
	{
		foreach (SampledTransform transform in clip.Transforms)
		{
			if (!model.TryGetNode(transform.Target, out NodeBuilder? node))
			{
				continue;
			}
			if (transform.Position is not null)
			{
				ModelTracks.SetPosition(node, name, transform.Position);
			}
			if (transform.Rotation is not null)
			{
				ModelTracks.SetRotation(node, name, transform.Rotation);
			}
			if (transform.Scale is not null)
			{
				ModelTracks.SetScale(node, name, transform.Scale);
			}
		}
		foreach (SampledBlendShapes shapes in clip.BlendShapes)
		{
			ModelTracks.SetBlendShapes(shapes.Target.Instance, name, shapes.Weights);
		}
	}

	private static void Report(CharacterReport report, AnimatedObject[] objects, ClipReader reader, MovedMeshes meshes)
	{
		// Many objects can play the same clip, but the log should say how many clips are missing.
		foreach ((PlayedClip clip, string reason) in objects.SelectMany(animatedObject => animatedObject.LeftOutClips).Distinct())
		{
			report.Add(CharacterFinding.LeftOutClip, clip.Name, reason);
		}
		foreach (PlayedClip clip in objects.SelectMany(animatedObject => animatedObject.Clips).Distinct())
		{
			if (reader.TryRead(clip, out ClipCurves? curves, out _) && curves.IsRootMotionLost)
			{
				report.Add(CharacterFinding.LeftOutRootMotion, clip.Name, SeparateRootMotionReason);
			}
		}
		foreach (AnimatedObject animatedObject in objects)
		{
			if (animatedObject.Clips.Count > 0 && !meshes.HasVisibleMesh(animatedObject))
			{
				report.Add(CharacterFinding.StillObject, animatedObject.Name, meshes.AreNear(animatedObject) ? NothingVisibleReason : NoMeshReason);
			}
		}
		foreach (CharacterRenderer renderer in meshes.FindStillMeshes(objects))
		{
			report.Add(CharacterFinding.StillMesh, renderer.Transform.GameObject_C4P?.Name.String ?? "", CopyReason);
		}
	}

	private static void ReportError(CharacterReport report, string name, Exception exception)
	{
		Logger.Error(LogCategory.Export, $"The clips of '{name}' could not be converted.", exception);
		report.Add(CharacterFinding.StillObject, name, ErrorReason);
	}
}
