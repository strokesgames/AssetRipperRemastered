using AssetRipper.Export.Modules.Models.Characters;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Unity's blend shapes with frames against the morph targets of glTF.
/// </summary>
internal class BlendShapeLayoutTests
{
	private static readonly BlendShapeLayout Layout = new(
	[
		new BlendShapeChannel("Smile", ClipTargets.HashPath("Smile"), [100]),
		new BlendShapeChannel("Stretch", ClipTargets.HashPath("Stretch"), [40, 60, 100]),
		new BlendShapeChannel("Blink", ClipTargets.HashPath("Blink"), [50]),
	]);

	[Test]
	public async Task EveryFrameIsATarget()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Layout.TargetCount).IsEqualTo(5);
			await Assert.That(string.Join('|', Layout.TargetNames)).IsEqualTo("Smile|Stretch (40)|Stretch (60)|Stretch|Blink");
			await Assert.That(Layout.GetFirstTarget(1)).IsEqualTo(1);
			await Assert.That(Layout.GetFirstTarget(2)).IsEqualTo(4);
			await Assert.That(Layout.TryGetChannel(ClipTargets.HashPath("Blink"), out int channel) ? channel : -1).IsEqualTo(2);
			await Assert.That(Layout.TryGetChannel(ClipTargets.HashPath("Frown"), out _)).IsFalse();
		}
	}

	/// <summary>
	/// The deltas of a frame count fully at the weight of the frame, and Unity goes from frame to frame in a straight line. A built
	/// game stops at 0 and at the last frame, which was measured with sliders at -20 and 130.
	/// </summary>
	[Test]
	[Arguments(0, "0 0 0")]
	[Arguments(20, "0.5 0 0")]
	[Arguments(40, "1 0 0")]
	[Arguments(45, "0.75 0.25 0")]
	[Arguments(60, "0 1 0")]
	[Arguments(70, "0 0.75 0.25")]
	[Arguments(100, "0 0 1")]
	[Arguments(130, "0 0 1")]
	[Arguments(-20, "0 0 0")]
	[Arguments(float.NaN, "0 0 0")]
	public async Task WeightsGoFromFrameToFrame(float weight, string expected)
	{
		float[] targets = [9, 9, 9, 9, 9];

		Layout.SetWeight(1, weight, targets);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', targets[1..4])).IsEqualTo(expected);
			await Assert.That(targets[0]).IsEqualTo(9).Because("the other channels are not touched");
			await Assert.That(targets[4]).IsEqualTo(9);
		}
	}

	[Test]
	public async Task RendererWeightsMayBeShorterThanTheMesh()
	{
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', Layout.GetTargetWeights([50, 60]))).IsEqualTo("0.5 0 1 0 0");
			await Assert.That(string.Join(' ', Layout.GetTargetWeights([]))).IsEqualTo("0 0 0 0 0");
			await Assert.That(string.Join(' ', Layout.GetTargetWeights([0, 0, 25, 70]))).IsEqualTo("0 0 0 0 0.5");
			await Assert.That(string.Join(' ', Layout.GetTargetWeights([130, -20, 60]))).IsEqualTo("1 0 0 0 1");
		}
	}

	[Test]
	public async Task FramesWithoutADistanceDoNotDivideByZero()
	{
		BlendShapeLayout layout = new([new BlendShapeChannel("Switch", 1, [0]), new BlendShapeChannel("Double", 2, [50, 50]), new BlendShapeChannel("Empty", 3, [])]);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', layout.GetTargetWeights([0, 0, 10]))).IsEqualTo("0 0 0");
			await Assert.That(string.Join(' ', layout.GetTargetWeights([30, 60, 10]))).IsEqualTo("1 0 1");
		}
	}
}
