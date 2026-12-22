using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// An object of a file that can play clips, and what the clips move in the file.
/// </summary>
internal sealed class AnimatedObject
{
	private readonly List<PlayedClip> clips = [];
	private readonly List<(PlayedClip Clip, string Reason)> leftOutClips = [];
	private readonly Dictionary<(uint PathHash, TransformType Property), (ITransform Transform, int ClipCount)> movedProperties = new();
	private readonly Dictionary<uint, CharacterRenderer> movedRenderers = new();

	private AnimatedObject(ITransform transform, string name, ClipTargets targets, bool hasRootMotion)
	{
		Transform = transform;
		Name = name;
		Targets = targets;
		HasRootMotion = hasRootMotion;
	}

	/// <summary>
	/// The object with the Animator or Animation component.
	/// </summary>
	public ITransform Transform { get; }

	public string Name { get; }

	/// <summary>
	/// The objects below this one.
	/// </summary>
	public ClipTargets Targets { get; }

	/// <summary>
	/// Whether the clips of an Animator move the object on from where it stands, see <see cref="RootMotion"/>.
	/// </summary>
	public bool HasRootMotion { get; }

	/// <summary>
	/// The clips that move something in the file, in the order of the controller or component.
	/// </summary>
	public IReadOnlyList<PlayedClip> Clips => clips;

	/// <summary>
	/// All other clips, each with a reason that is the end of a sentence that starts with "because".
	/// </summary>
	public IReadOnlyList<(PlayedClip Clip, string Reason)> LeftOutClips => leftOutClips;

	/// <summary>
	/// What the clips move, with an object for each of its properties.
	/// </summary>
	public IEnumerable<ITransform> MovedTransforms => movedProperties.Values.Select(moved => moved.Transform);

	/// <summary>
	/// The largest number of tracks that the clips can have, because each one has a key for everything that any of them moves.
	/// </summary>
	public int TrackCount => clips.Count * (movedProperties.Count + movedRenderers.Count);

	/// <summary>
	/// Reads what the clips of an object move.
	/// </summary>
	/// <param name="transform">Any object of the file.</param>
	/// <param name="model">The file, with every node and renderer that it will have.</param>
	/// <param name="reader">Has the curves of the clips that other objects play as well.</param>
	/// <returns>Null for an object without clips, which most objects are.</returns>
	public static AnimatedObject? Find(ITransform transform, CharacterModel model, ClipReader reader)
	{
		IGameObject? gameObject = transform.GameObject_C4P;
		IReadOnlyList<PlayedClip> playedClips = gameObject is null ? [] : PlayedClips.Find(gameObject);
		if (gameObject is null || playedClips.Count == 0)
		{
			return null;
		}

		bool hasRootMotion = gameObject.TryGetComponent(out IAnimator? animator) && animator.ApplyRootMotion;
		AnimatedObject result = new(transform, gameObject.Name, new ClipTargets(transform, model), hasRootMotion);
		foreach (PlayedClip played in playedClips)
		{
			if (!reader.TryRead(played, out ClipCurves? curves, out string? reason))
			{
				result.leftOutClips.Add((played, reason));
			}
			else if (!result.TryAddTargets(curves))
			{
				result.leftOutClips.Add((played, ClipSampler.NoTargetReason));
			}
			else
			{
				result.clips.Add(played);
			}
		}
		return result;
	}

	/// <summary>
	/// Whether any clip moves one of some objects.
	/// </summary>
	public bool MovesAnyOf(IReadOnlySet<ITransform> transforms) => MovedTransforms.Any(transforms.Contains);

	/// <summary>
	/// Whether any clip moves the blend shapes of a mesh.
	/// </summary>
	public bool MovesShapesOf(CharacterRenderer renderer) => movedRenderers.ContainsValue(renderer);

	/// <summary>
	/// Everything that decides which keys the clips of this object get. Two objects with equal parts have equal animations.
	/// </summary>
	/// <param name="model">The file, which has the rest pose.</param>
	public IEnumerable<AnimationKeyPart> GetKeyParts(CharacterModel model)
	{
		foreach (PlayedClip played in clips)
		{
			yield return new AnimationKeyPart(played);
		}
		foreach (((uint pathHash, TransformType property), (ITransform transform, int clipCount)) in movedProperties)
		{
			// A clip that does not move the property gets a key with the rest pose instead, see CompleteClips.
			bool needsRestPose = clipCount < clips.Count;
			yield return new AnimationKeyPart(property, pathHash, needsRestPose ? GetRestPose(model, transform, property) : default);
			if (HasRootMotion && transform == Transform)
			{
				foreach (TransformType part in (TransformType[])[TransformType.Translation, TransformType.Rotation, TransformType.Scaling])
				{
					yield return new AnimationKeyPart(nameof(HasRootMotion), pathHash, GetRestPose(model, transform, part));
				}
			}
		}
		foreach ((uint pathHash, CharacterRenderer renderer) in movedRenderers)
		{
			// A track always has the weights of all shapes, also of those that no clip moves.
			yield return new AnimationKeyPart(renderer.BlendShapes!, pathHash);
			foreach (float weight in BlendShapeWeightsCurve.GetRestWeights(renderer))
			{
				yield return new AnimationKeyPart(nameof(CharacterRenderer.BlendShapes), pathHash, new Vector4(weight));
			}
		}
	}

	private bool TryAddTargets(ClipCurves curves)
	{
		bool isFound = false;
		foreach (TransformCurve curve in curves.Transforms)
		{
			if (Targets.TryGetNode(curve.PathHash, out ITransform? transform, out _))
			{
				movedProperties[curve.Target] = (transform, movedProperties.GetValueOrDefault(curve.Target).ClipCount + 1);
				isFound = true;
			}
		}
		foreach (BlendShapeCurve curve in curves.BlendShapes)
		{
			if (Targets.TryGetBlendShape(curve.PathHash, curve.ShapeHash, out CharacterRenderer? renderer, out _))
			{
				movedRenderers[curve.PathHash] = renderer;
				isFound = true;
			}
		}
		return isFound;
	}

	private static Vector4 GetRestPose(CharacterModel model, ITransform transform, TransformType property)
	{
		if (!model.TryGetNode(transform, out NodeBuilder? node))
		{
			throw new ArgumentException("The Transform has no node in the file.", nameof(transform));
		}
		RestPose rest = RestPose.FromNode(node);
		return property switch
		{
			TransformType.Translation => new Vector4(rest.Position, 0),
			TransformType.Scaling => new Vector4(rest.Scale, 0),
			_ => new Vector4(rest.Rotation.X, rest.Rotation.Y, rest.Rotation.Z, rest.Rotation.W),
		};
	}
}
