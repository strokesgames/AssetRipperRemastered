using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The size of all animations in one file.
/// </summary>
internal class TrackBudgetTests
{
	private const int ByteCount = 2 * 16 + 20 + 3 * 16 + 24;

	[Test]
	[Arguments(4, ByteCount, true)]
	[Arguments(3, ByteCount, false)]
	[Arguments(4, ByteCount - 1, false)]
	public async Task TracksAndKeysAreLimited(int maxTrackCount, int maxByteCount, bool expected)
	{
		await Assert.That(new TrackBudget(maxTrackCount, maxByteCount).TryAdd([CreateClip()])).IsEqualTo(expected);
	}

	[Test]
	public async Task OnlyClipsThatFitAreCounted()
	{
		TrackBudget budget = new(8);
		SampledClip clip = CreateClip();

		using (Assert.Multiple())
		{
			await Assert.That(budget.TryAdd([clip])).IsTrue();
			await Assert.That(budget.TryAdd([clip, clip])).IsFalse();
			await Assert.That(budget.TryAdd([clip])).IsTrue().Because("the two before are not in the file");
			await Assert.That(budget.TryAdd([clip])).IsFalse();
		}
	}

	/// <summary>
	/// A clip with 2 positions, 1 rotation, 3 scales, and 1 key for 5 shapes.
	/// </summary>
	private static SampledClip CreateClip()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		IAnimationClip clip = game.Collection.CreateAnimationClip();
		CharacterRenderer renderer = game.AddRenderer(game.CreateModel(root), root, new BlendShapeLayout([]), false);
		return new SampledClip(clip, 2,
			[new SampledTransform(root, new([0, 1], [default, default]), KeyedTrack<Quaternion>.Constant(Quaternion.Identity), new([0, 1, 2], [Vector3.One, Vector3.One, Vector3.One]))],
			[new SampledBlendShapes(renderer, KeyedTrack<ArraySegment<float>>.Constant(new float[5]))]);
	}
}
