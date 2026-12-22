using AssetRipper.Export.Modules.Models.Characters.Clips;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Curves of one number that are made of several pieces.
/// </summary>
internal class ScalarCurveTests
{
	/// <summary>
	/// Rises from 1 to 3 in the first second after 1, and then jumps to 10.
	/// </summary>
	private static ScalarCurve CreateCurve() => new([1, 2], [CubicPiece.Line(1, 3, 1), CubicPiece.Constant(10)]);

	[Test]
	public async Task AJumpHasAValueOnEachSide()
	{
		ScalarCurve curve = CreateCurve();

		using (Assert.Multiple())
		{
			await Assert.That(curve.Evaluate(1.5f)).IsEqualTo(2);
			await Assert.That(curve.EvaluateBefore(1.5f)).IsEqualTo(2);
			await Assert.That(curve.EvaluateBefore(2)).IsEqualTo(3);
			await Assert.That(curve.Evaluate(2)).IsEqualTo(10);
			await Assert.That(curve.Evaluate(100)).IsEqualTo(10);
		}
	}

	[Test]
	public async Task TheFirstValueCountsBeforeTheFirstKey()
	{
		ScalarCurve curve = CreateCurve();

		using (Assert.Multiple())
		{
			await Assert.That(curve.Evaluate(0)).IsEqualTo(1);
			await Assert.That(curve.Evaluate(0.9f)).IsEqualTo(1);
			await Assert.That(curve.EvaluateBefore(1)).IsEqualTo(1);
		}
	}

	[Test]
	public async Task TheRangeEndsRightBeforeAJump()
	{
		ScalarCurve curve = CreateCurve();

		using (Assert.Multiple())
		{
			await Assert.That(curve.GetRange(0, 1.5f)).IsEqualTo((1, 2));
			await Assert.That(curve.GetRange(1.5f, 2)).IsEqualTo((2, 3));
			await Assert.That(curve.GetRange(1.5f, 3)).IsEqualTo((2, 10));
			await Assert.That(curve.GetRange(2, 3)).IsEqualTo((10, 10));
		}
	}

	[Test]
	public async Task OnlyKeysInsideOfTheClipAreListed()
	{
		ScalarCurve curve = new([float.MinValue, -1, 0, 0.5f, 1, 2], Enumerable.Range(0, 6).Select(i => CubicPiece.Constant(i)));
		SortedSet<float> times = [];

		curve.AddKeyTimes(1, times);

		await Assert.That(string.Join(' ', times)).IsEqualTo("0.5");
	}

	[Test]
	public async Task CrossingsOfEveryPieceAreListed()
	{
		// Up to 10, a jump down to 0, and up again. The first piece starts before the clip.
		ScalarCurve curve = new([-1, 1, 3], [CubicPiece.Line(0, 10, 2), CubicPiece.Line(0, 10, 2), CubicPiece.Constant(4)]);
		SortedSet<float> times = [];

		curve.AddCrossings(7, 2.9f, times);

		await Assert.That(string.Join(' ', times)).IsEqualTo("0.4 2.4");
	}

	[Test]
	public async Task PiecesInTheWrongOrderAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => new ScalarCurve([], [])).Throws<ArgumentException>();
			await Assert.That(() => new ScalarCurve([0], [])).Throws<ArgumentException>();
			await Assert.That(() => new ScalarCurve([1, 1], [CubicPiece.Constant(0), CubicPiece.Constant(1)])).Throws<ArgumentException>();
			await Assert.That(() => new ScalarCurve([float.NaN], [CubicPiece.Constant(0)])).Throws<ArgumentException>();
		}
	}
}
