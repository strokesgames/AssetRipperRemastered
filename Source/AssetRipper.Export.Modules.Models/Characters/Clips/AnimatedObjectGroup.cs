namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Objects of a file whose clips have the same keys, for example many characters of one kind.
/// </summary>
/// <remarks>
/// The animations are only written for one character. A scene can have hundreds of equal characters with dozens of clips, and the
/// file would become so large that no program could open it.
/// </remarks>
/// <param name="Animated">The objects that get animations. There are only several when they are parts of one character.</param>
/// <param name="Others">The objects that stand still in the file, but could play the same animations.</param>
/// <param name="Lookalikes">
/// More such objects, which have other meshes. They only stand still because the file has too many animations already.
/// </param>
internal sealed record class AnimatedObjectGroup(
	IReadOnlyList<AnimatedObject> Animated,
	IReadOnlyList<AnimatedObject> Others,
	IReadOnlyList<AnimatedObject> Lookalikes)
{
	/// <summary>
	/// With more tracks than this, a file only has animations for one of the objects that have the same clips.
	/// </summary>
	/// <remarks>
	/// In one prefab of an installed game, 150 objects, most of them gloves, have the same clips as others but another mesh. With
	/// animations of their own, the file has more than 98,000 tracks instead of 11,000.
	/// </remarks>
	public const int DefaultMaxTrackCount = 10_000;

	private int TrackCount => Animated.Sum(animatedObject => animatedObject.TrackCount);

	/// <summary>
	/// Finds the objects that can share their animations.
	/// </summary>
	/// <param name="objects">Objects that have clips.</param>
	/// <param name="model">The file.</param>
	/// <param name="meshes">The meshes of the file.</param>
	/// <param name="maxTrackCount">The number of tracks up to which objects with other meshes get animations of their own.</param>
	/// <returns>The groups that move something visible, and after them all others.</returns>
	public static IReadOnlyList<AnimatedObjectGroup> Create(IEnumerable<AnimatedObject> objects, CharacterModel model, MovedMeshes meshes, int maxTrackCount = DefaultMaxTrackCount)
	{
		AnimatedObjectGroup[][] groupsByClips = objects
			.GroupBy(animatedObject => animatedObject.GetKeyParts(model).ToArray(), KeyComparer.Instance)
			.Select(equalObjects => SplitByMeshes(equalObjects, meshes).ToArray())
			.OrderByDescending(groups => meshes.HasVisibleMesh(groups[0].Animated[0]))
			.ToArray();

		List<AnimatedObjectGroup> result = [];
		int trackCount = groupsByClips.Sum(groups => groups[0].TrackCount);
		foreach (AnimatedObjectGroup[] groups in groupsByClips)
		{
			List<AnimatedObjectGroup> own = [];
			List<AnimatedObject> lookalikes = [];
			foreach (AnimatedObjectGroup group in groups[1..])
			{
				if (trackCount + group.TrackCount <= maxTrackCount)
				{
					trackCount += group.TrackCount;
					own.Add(group);
				}
				else
				{
					lookalikes.AddRange(group.Animated.Concat(group.Others));
				}
			}
			result.Add(groups[0] with { Lookalikes = lookalikes });
			result.AddRange(own);
		}
		return result.OrderByDescending(group => meshes.HasVisibleMesh(group.Animated[0])).ToArray();
	}

	/// <summary>
	/// Separates objects whose clips have the same keys by the meshes that they move. The doors of a car can have equal clips, but
	/// nobody would call them equal.
	/// </summary>
	private static IEnumerable<AnimatedObjectGroup> SplitByMeshes(IEnumerable<AnimatedObject> equalObjects, MovedMeshes meshes)
	{
		// The first one should show the movement. The limit for errors depends on the size, so the keys for the largest object
		// are good enough for all others.
		List<(AnimatedObject Object, AnimationKeyPart[] Meshes)> rest = equalObjects
			.OrderByDescending(meshes.HasVisibleSkin)
			.ThenByDescending(meshes.HasVisibleMesh)
			.ThenByDescending(animatedObject => ClipSampler.GetScale(animatedObject.Transform))
			.Select(animatedObject => (animatedObject, meshes.FindMovedBy(animatedObject).Select(mesh => new AnimationKeyPart(mesh)).ToArray()))
			.ToList();
		while (rest.Count > 0)
		{
			AnimatedObject first = rest[0].Object;
			HashSet<AnimatedObject> animated = [first, .. meshes.FindPartners(first, rest.Skip(1).Select(pair => pair.Object))];
			HashSet<AnimationKeyPart[]> animatedMeshes = rest.Where(pair => animated.Contains(pair.Object)).Select(pair => pair.Meshes).ToHashSet(KeyComparer.Instance);
			// A scene does not have the meshes that the game hides. What is left of such an object needs no animations of its own.
			AnimatedObject[] others = rest
				.Where(pair => !animated.Contains(pair.Object) && (pair.Meshes.Length == 0 || animatedMeshes.Contains(pair.Meshes)))
				.Select(pair => pair.Object)
				.ToArray();
			yield return new AnimatedObjectGroup(animated.ToArray(), others, []);
			rest.RemoveAll(pair => animated.Contains(pair.Object) || others.Contains(pair.Object));
		}
	}

	private sealed class KeyComparer : IEqualityComparer<AnimationKeyPart[]>
	{
		public static KeyComparer Instance { get; } = new();

		public bool Equals(AnimationKeyPart[]? left, AnimationKeyPart[]? right) => left.AsSpan().SequenceEqual(right);

		public int GetHashCode(AnimationKeyPart[] parts)
		{
			HashCode result = new();
			foreach (AnimationKeyPart part in parts)
			{
				result.Add(part.Subject);
				result.Add(part.PathHash);
			}
			return result.ToHashCode();
		}
	}
}
