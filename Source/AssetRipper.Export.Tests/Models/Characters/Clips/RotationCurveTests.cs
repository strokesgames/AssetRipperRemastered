using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Enums;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Rotations with curves for the components of a quaternion or for three angles.
/// </summary>
internal class RotationCurveTests
{
	private const int CaseCount = 200;

	[Test]
	public async Task TheLengthIsSetAfterTheComponentsAreCalculated()
	{
		// Halfway between no turn and a quarter turn around X, the sum of the two quaternions is shorter than 1.
		float share = MathF.Sqrt(0.5f);
		RotationCurve curve = new([Line(0, share), ScalarCurve.Constant(0), ScalarCurve.Constant(0), Line(1, share)]);

		Quaternion rotation = curve.Evaluate(0.25f);

		using (Assert.Multiple())
		{
			await Assert.That(rotation.Length()).IsEqualTo(1).Within(1e-6f);
			await Assert.That(rotation.X / rotation.W).IsEqualTo(0.25f * share / (0.75f + 0.25f * share)).Within(1e-6f);
			await Assert.That(RotationTolerance.GetAngle(curve.EvaluateBefore(1), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2))).IsLessThan(1e-3f);
		}
	}

	[Test]
	public async Task FourZerosAreNoRotation()
	{
		RotationCurve curve = new([.. Enumerable.Repeat(ScalarCurve.Constant(0), 4)]);

		using (Assert.Multiple())
		{
			await Assert.That(curve.Evaluate(0)).IsEqualTo(Quaternion.Identity);
			await Assert.That(curve.GetTurn(0, 1)).IsEqualTo(0);
		}
	}

	/// <summary>
	/// The limit has to hold for any two times, and it must not be so large that every curve gets far too many keys.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task NoTwoRotationsAreFurtherApartThanTheTurn(bool isEuler)
	{
		RandomCurves random = new(3);
		int usefulCount = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			ValueCurve<Quaternion> curve = isEuler
				? new EulerCurve(random.Create(3, 1, 200, true), RotationOrder.OrderZXY)
				: new RotationCurve(random.Create(4, 1, 1, true));
			float from = random.Next(0, 0.9f);
			float to = from + random.Next(0.001f, 0.1f);
			Quaternion[] rotations = Enumerable.Range(0, 41).Select(step => curve.Evaluate(from + (to - from) * step / 40.001f)).Append(curve.EvaluateBefore(to)).ToArray();

			float turn = curve.GetTurn(from, to);

			float largest = rotations.Max(left => rotations.Max(right => RotationTolerance.GetAngle(left, right)));
			if (largest > turn + 0.01f)
			{
				Assert.Fail($"The turn is {turn} but two rotations are {largest} apart (case {i}).");
			}
			usefulCount += turn < 6 * largest + 1 ? 1 : 0;
		}

		await Assert.That(usefulCount).IsGreaterThan(CaseCount * 3 / 4);
	}

	private static ScalarCurve Line(float start, float end) => new([0, 1], [CubicPiece.Line(start, end, 1), CubicPiece.Constant(end)]);
}
