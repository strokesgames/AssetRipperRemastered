using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class ArithmeticRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task ProductsAreFlatAndSorted()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term z = factory.Unknown(32, 2);

		Term first = factory.Multiply(factory.Multiply(x, y), z);
		Term second = factory.Multiply(z, factory.Multiply(y, x));

		using (Assert.Multiple())
		{
			await Assert.That(first).IsSameReferenceAs(second);
			await Assert.That(first.Arguments.Length).IsEqualTo(3);
			await Assert.That(factory.Multiply(x, x).Arguments.Length).IsEqualTo(2).Because("equal factors do not cancel");
		}
	}

	[Test]
	public async Task ConstantFactorsMoveOutOfAProduct()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Multiply(x, factory.Int32(6))).IsSameReferenceAs(factory.Scale(x, 6));
			await Assert.That(factory.Multiply(factory.Scale(x, 2), factory.Scale(y, 3))).IsSameReferenceAs(factory.Scale(factory.Multiply(x, y), 6));
			await Assert.That(factory.Multiply(x, factory.Int32(0))).IsSameReferenceAs(factory.Int32(0));
			await Assert.That(factory.Multiply(factory.Int32(-3), factory.Int32(7))).IsSameReferenceAs(factory.Int32(-21));
		}
	}

	[Test]
	public async Task ProductsOfSingleBitsAreAnd()
	{
		Term x = factory.Unknown(1);
		Term y = factory.Unknown(1, 1);

		await Assert.That(factory.Multiply(x, y)).IsSameReferenceAs(factory.And(x, y));
	}

	[Test]
	public async Task TheUpperHalfOfAProductIsASliceOfTheWideProduct()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.MultiplyHigh(true, factory.Int32(-1), factory.Int32(1))).IsSameReferenceAs(factory.Int32(-1));
			await Assert.That(factory.MultiplyHigh(false, factory.Int32(-1), factory.Int32(-1))).IsSameReferenceAs(factory.Int32(-2));
			await Assert.That(factory.MultiplyHigh(true, x, factory.Int32(0x55555556)))
				.IsSameReferenceAs(factory.Extract(factory.Scale(factory.SignExtend(x, 64), 0x55555556), 32, 32));
			await Assert.That(factory.MultiplyHigh(false, factory.Constant(ulong.MaxValue, 64), factory.Constant(ulong.MaxValue, 64)))
				.IsSameReferenceAs(factory.Constant(ulong.MaxValue - 1, 64));
		}
	}

	[Test]
	public async Task DivisionByOneDoesNothing()
	{
		Term x = factory.Unknown(32);
		Term one = factory.Int32(1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Divide(true, x, one)).IsSameReferenceAs(x);
			await Assert.That(factory.Divide(false, x, one)).IsSameReferenceAs(x);
			await Assert.That(factory.Remainder(true, x, one)).IsSameReferenceAs(factory.Int32(0));
			await Assert.That(factory.Remainder(false, x, one)).IsSameReferenceAs(factory.Int32(0));
		}
	}

	[Test]
	public async Task UnsignedDivisionByAPowerOfTwoIsAShift()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Divide(false, x, factory.Int32(8))).IsSameReferenceAs(factory.ShiftRight(x, factory.Constant(3, 8)));
			await Assert.That(factory.Remainder(false, x, factory.Int32(8))).IsSameReferenceAs(factory.And(x, factory.Int32(7)));
			await Assert.That(factory.Divide(true, x, factory.Int32(8)).Kind).IsEqualTo(TermKind.DivideSigned).Because("shifting a negative number rounds down and not towards zero");
			await Assert.That(factory.Remainder(true, x, factory.Int32(8)).Kind).IsEqualTo(TermKind.RemainderSigned);
		}
	}

	[Test]
	public async Task DivisionOfConstantsRoundsTowardsZero()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.Divide(true, factory.Int32(-7), factory.Int32(2))).IsSameReferenceAs(factory.Int32(-3));
			await Assert.That(factory.Remainder(true, factory.Int32(-7), factory.Int32(2))).IsSameReferenceAs(factory.Int32(-1));
			await Assert.That(factory.Divide(false, factory.Int32(-7), factory.Int32(2))).IsSameReferenceAs(factory.Int32(0x7FFFFFFC));
			await Assert.That(factory.Divide(true, factory.Int32(int.MinValue), factory.Int32(-1))).IsSameReferenceAs(factory.Int32(int.MinValue));
			await Assert.That(factory.Remainder(true, factory.Int32(int.MinValue), factory.Int32(-1))).IsSameReferenceAs(factory.Int32(0));
		}
	}

	[Test]
	public async Task DivisionByZeroIsNotComputed()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.Divide(true, factory.Int32(7), factory.Int32(0)).IsConstant).IsFalse();
			await Assert.That(factory.Remainder(false, factory.Int32(7), factory.Int32(0)).IsConstant).IsFalse();
		}
	}

	[Test]
	public async Task DivisionOfWidenedUnsignedNumbersIsNarrow()
	{
		Term x = factory.Unknown(8);
		Term y = factory.Unknown(8, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Divide(true, factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.ZeroExtend(factory.Divide(false, x, y), 32));
			await Assert.That(factory.Remainder(true, factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.ZeroExtend(factory.Remainder(false, x, y), 32));
			await Assert.That(factory.Divide(true, factory.SignExtend(x, 32), factory.SignExtend(y, 32)).Kind).IsEqualTo(TermKind.DivideSigned).Because("-128 / -1 does not fit into 8 bits");
		}
	}
}
