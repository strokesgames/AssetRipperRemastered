using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class FloatRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	[Arguments(TermKind.FloatAdd, true)]
	[Arguments(TermKind.FloatMultiply, true)]
	[Arguments(TermKind.FloatSubtract, false)]
	[Arguments(TermKind.FloatDivide, false)]
	[Arguments(TermKind.FloatRemainder, false)]
	public async Task OnlySumsAndProductsCanSwapTheirOperands(TermKind kind, bool canSwap)
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		Term forward = factory.FloatOperation(kind, x, y);
		Term backward = factory.FloatOperation(kind, y, x);

		await Assert.That(ReferenceEquals(forward, backward)).IsEqualTo(canSwap);
	}

	[Test]
	[Arguments(TermKind.FloatEqual, true)]
	[Arguments(TermKind.FloatEqualOrUnordered, true)]
	[Arguments(TermKind.FloatUnordered, true)]
	[Arguments(TermKind.FloatGreater, false)]
	[Arguments(TermKind.FloatGreaterOrEqual, false)]
	public async Task OnlySymmetricComparisonsCanSwapTheirOperands(TermKind kind, bool canSwap)
	{
		Term x = factory.Unknown(64);
		Term y = factory.Unknown(64, 1);

		Term forward = factory.FloatCompare(kind, x, y);
		Term backward = factory.FloatCompare(kind, y, x);

		await Assert.That(ReferenceEquals(forward, backward)).IsEqualTo(canSwap);
	}

	[Test]
	public async Task NoArithmeticIsComputed()
	{
		Term one = Single(1);
		Term three = Single(3);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatOperation(TermKind.FloatAdd, one, three).Kind).IsEqualTo(TermKind.FloatAdd);
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, one, three).Kind).IsEqualTo(TermKind.FloatDivide);
			await Assert.That(factory.FloatRound(FloatRounding.Floor, one).Kind).IsEqualTo(TermKind.FloatRound);
		}
	}

	[Test]
	public async Task OnlyConstantsThatAreNumbersAreCompared()
	{
		Term one = Single(1);
		Term two = Single(2);
		Term notANumber = factory.Constant(0x7FC00000, 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatCompare(TermKind.FloatEqual, one, one)).IsSameReferenceAs(factory.True);
			await Assert.That(factory.FloatCompare(TermKind.FloatGreater, two, one)).IsSameReferenceAs(factory.True);
			await Assert.That(factory.FloatCompare(TermKind.FloatGreaterOrEqual, one, two)).IsSameReferenceAs(factory.False);
			await Assert.That(factory.FloatCompare(TermKind.FloatUnordered, one, two)).IsSameReferenceAs(factory.False);
			await Assert.That(factory.FloatCompare(TermKind.FloatEqual, Single(0), factory.Constant(0x80000000, 32))).IsSameReferenceAs(factory.True).Because("both zeros are equal");
			await Assert.That(factory.FloatCompare(TermKind.FloatGreater, notANumber, one).IsConstant).IsFalse();
		}
	}

	[Test]
	public async Task AValueEqualsItselfUnlessItIsNotANumber()
	{
		Term x = factory.Unknown(32);
		Term isNotANumber = factory.FloatCompare(TermKind.FloatUnordered, x, x);

		using (Assert.Multiple())
		{
			await Assert.That(isNotANumber.Kind).IsEqualTo(TermKind.FloatUnordered);
			await Assert.That(factory.FloatCompare(TermKind.FloatEqual, x, x)).IsSameReferenceAs(factory.Not(isNotANumber));
			await Assert.That(factory.FloatCompare(TermKind.FloatGreaterOrEqual, x, x)).IsSameReferenceAs(factory.Not(isNotANumber));
			await Assert.That(factory.FloatCompare(TermKind.FloatGreater, x, x)).IsSameReferenceAs(factory.False);
			await Assert.That(factory.FloatCompare(TermKind.FloatEqualOrUnordered, x, x)).IsSameReferenceAs(factory.True);
			await Assert.That(factory.Not(factory.FloatCompare(TermKind.FloatGreater, x, Single(1))).Kind).IsEqualTo(TermKind.Not).Because("not greater does not mean less or equal");
		}
	}

	[Test]
	public async Task OnlyTheValueThatMayNotBeANumberIsTested()
	{
		Term x = factory.Unknown(32);
		Term integer = factory.ConvertIntegerToFloat(true, factory.Unknown(32, 1), 32);
		Term isNotANumber = factory.FloatCompare(TermKind.FloatUnordered, x, x);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatCompare(TermKind.FloatUnordered, x, Single(5))).IsSameReferenceAs(isNotANumber);
			await Assert.That(factory.FloatCompare(TermKind.FloatUnordered, integer, x)).IsSameReferenceAs(isNotANumber);
			await Assert.That(factory.FloatCompare(TermKind.FloatUnordered, integer, integer)).IsSameReferenceAs(factory.False);
			await Assert.That(factory.FloatCompare(TermKind.FloatUnordered, x, factory.Constant(0x7FC00000, 32)).Arguments).Contains(x).And.HasCount(2);
		}
	}

	[Test]
	public async Task AnOrderMakesAComparisonExact()
	{
		// A jump that is taken for "less" is also taken if one is not a number, so compilers test that first.
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term isOrdered = factory.Not(factory.FloatCompare(TermKind.FloatUnordered, x, y));
		Term five = Single(5);
		Term isNumber = factory.Not(factory.FloatCompare(TermKind.FloatUnordered, x, x));

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(isOrdered, factory.FloatCompare(TermKind.FloatEqualOrUnordered, x, y))).IsSameReferenceAs(factory.FloatCompare(TermKind.FloatEqual, x, y));
			await Assert.That(factory.And(isOrdered, factory.Not(factory.FloatCompare(TermKind.FloatGreater, x, y)))).IsSameReferenceAs(factory.FloatCompare(TermKind.FloatGreaterOrEqual, y, x));
			await Assert.That(factory.And(isOrdered, factory.Not(factory.FloatCompare(TermKind.FloatGreaterOrEqual, x, y)))).IsSameReferenceAs(factory.FloatCompare(TermKind.FloatGreater, y, x));
			await Assert.That(factory.And(isNumber, factory.FloatCompare(TermKind.FloatEqualOrUnordered, x, five))).IsSameReferenceAs(factory.FloatCompare(TermKind.FloatEqual, x, five));
			await Assert.That(factory.And(isNumber, factory.FloatCompare(TermKind.FloatEqualOrUnordered, x, y)).Kind).IsEqualTo(TermKind.And).Because("the other one may still not be a number");
		}
	}

	[Test]
	public async Task EqualRoundingMakesOperationsEqual()
	{
		Term x = factory.Unknown(32);
		Term wide = factory.Unknown(64);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatOperation(TermKind.FloatSubtract, x, Single(1.5f))).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatAdd, x, Single(-1.5f)));
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, x, Single(4))).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatMultiply, x, Single(0.25f)));
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, wide, Double(-0.5))).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatMultiply, wide, Double(-2)));
			await Assert.That(factory.FloatOperation(TermKind.FloatAdd, x, x)).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatMultiply, x, Single(2)));
			await Assert.That(factory.FloatOperation(TermKind.FloatMultiply, Single(1), x)).IsSameReferenceAs(x);
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, wide, Double(1))).IsSameReferenceAs(wide);
			await Assert.That(factory.FloatOperation(TermKind.FloatMultiply, x, Single(-1)).Kind).IsEqualTo(TermKind.FloatMultiply);
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, x, Single(3)).Kind).IsEqualTo(TermKind.FloatDivide).Because("1/3 is rounded");
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, x, Single(0)).Kind).IsEqualTo(TermKind.FloatDivide);
			await Assert.That(factory.FloatOperation(TermKind.FloatDivide, x, Single(MathF.ScaleB(1, 127))).Kind).IsEqualTo(TermKind.FloatDivide).Because("the reciprocal has lost bits");
		}
	}

	[Test]
	public async Task OneOperationWithMoreBitsIsTheOneWithFewer()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		(Term wideX, Term wideY) = (factory.ConvertFloat(x, 64), factory.ConvertFloat(y, 64));

		using (Assert.Multiple())
		{
			foreach (TermKind kind in new[] { TermKind.FloatAdd, TermKind.FloatSubtract, TermKind.FloatMultiply, TermKind.FloatDivide, TermKind.FloatRemainder })
			{
				await Assert.That(factory.ConvertFloat(factory.FloatOperation(kind, wideX, wideY), 32)).IsSameReferenceAs(factory.FloatOperation(kind, x, y));
			}
			await Assert.That(factory.ConvertFloat(factory.FloatOperation(TermKind.FloatSquareRoot, wideX), 32)).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatSquareRoot, x));
			await Assert.That(factory.ConvertFloat(factory.FloatOperation(TermKind.FloatMultiply, wideX, Double(0.5)), 32)).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatMultiply, x, Single(0.5f)));
			await Assert.That(factory.ConvertFloat(factory.FloatOperation(TermKind.FloatMultiply, wideX, Double(0.1)), 32).Kind).IsEqualTo(TermKind.ConvertFloat).Because("0.1 has more bits");
			await Assert.That(factory.ConvertFloat(factory.FloatOperation(TermKind.FloatAdd, factory.FloatOperation(TermKind.FloatMultiply, wideX, wideY), wideX), 32).Kind).IsEqualTo(TermKind.ConvertFloat).Because("two operations round only once");
			await Assert.That(factory.ConvertFloat(factory.FloatFunction(NumberFunction.Sine, wideX), 32).Kind).IsEqualTo(TermKind.ConvertFloat).Because("the functions are not exact");
			await Assert.That(factory.FloatCompare(TermKind.FloatGreater, wideX, Double(0.5))).IsSameReferenceAs(factory.FloatCompare(TermKind.FloatGreater, x, Single(0.5f)));
			await Assert.That(factory.FloatCompare(TermKind.FloatGreater, wideX, Double(0.1)).Arguments[0]).IsSameReferenceAs(wideX);
		}
	}

	[Test]
	public async Task ConstantsAreConvertedIfTheyAreNumbers()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.ConvertFloat(Single(0.1f), 64)).IsSameReferenceAs(Double(0.1f));
			await Assert.That(factory.ConvertFloat(Double(0.1), 32)).IsSameReferenceAs(Single(0.1f));
			await Assert.That(factory.ConvertFloat(factory.Constant(0x7FC00000, 32), 64).Kind).IsEqualTo(TermKind.ConvertFloat);
		}
	}

	[Test]
	public async Task RoundingMovesInsideConversions()
	{
		Term x = factory.Unknown(32);
		Term wide = factory.ConvertFloat(x, 64);
		Term floor = factory.FloatRound(FloatRounding.Floor, x);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ConvertFloat(factory.FloatRound(FloatRounding.Floor, wide), 32)).IsSameReferenceAs(floor);
			await Assert.That(factory.ConvertFloatToSigned(factory.FloatRound(FloatRounding.Floor, wide), 32)).IsSameReferenceAs(factory.ConvertFloatToSigned(floor, 32));
			await Assert.That(factory.FloatRound(FloatRounding.Ceiling, floor)).IsSameReferenceAs(floor);
			await Assert.That(factory.ConvertFloatToSigned(factory.FloatRound(FloatRounding.TowardsZero, x), 32)).IsSameReferenceAs(factory.ConvertFloatToSigned(x, 32));
			await Assert.That(factory.ConvertFloatToSigned(wide, 64)).IsSameReferenceAs(factory.ConvertFloatToSigned(x, 64));
			await Assert.That(factory.ConvertFloatToSigned(floor, 32)).IsNotSameReferenceAs(factory.ConvertFloatToSigned(x, 32));
		}
	}

	[Test]
	public async Task ExactFunctionsAreOperations()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatFunction(NumberFunction.Absolute, x)).IsSameReferenceAs(factory.And(x, factory.Constant(0x7FFFFFFF, 32)));
			await Assert.That(FloatFacts.FindAbsolute(factory.FloatFunction(NumberFunction.Absolute, x))).IsSameReferenceAs(x);
			await Assert.That(FloatFacts.FindAbsolute(factory.And(x, factory.Constant(0x3FFFFFFF, 32)))).IsNull();
			await Assert.That(factory.FloatFunction(NumberFunction.Absolute, factory.Xor(x, factory.Constant(0x80000000, 32)))).IsSameReferenceAs(factory.FloatFunction(NumberFunction.Absolute, x));
			await Assert.That(factory.FloatFunction(NumberFunction.SquareRoot, x)).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatSquareRoot, x));
			await Assert.That(factory.FloatFunction(NumberFunction.RoundToEven, x)).IsSameReferenceAs(factory.FloatRound(FloatRounding.ToEven, x));
			await Assert.That(factory.FloatFunction(NumberFunction.Remainder, x, y)).IsSameReferenceAs(factory.FloatOperation(TermKind.FloatRemainder, x, y));
			await Assert.That(factory.FloatFunction(NumberFunction.Sine, x)).IsNotSameReferenceAs(factory.FloatFunction(NumberFunction.Cosine, x));
			await Assert.That(() => factory.FloatFunction(NumberFunction.Power, x)).Throws<ArgumentException>();
		}
	}

	[Test]
	public async Task NegationInvertsTheSign()
	{
		// xorps with a mask, and neg in IL.
		Term x = factory.Unknown(32);
		Term negated = factory.Xor(x, factory.Constant(0x80000000, 32));

		using (Assert.Multiple())
		{
			await Assert.That(negated.Kind).IsEqualTo(TermKind.Xor);
			await Assert.That(factory.Xor(negated, factory.Constant(0x80000000, 32))).IsSameReferenceAs(x);
		}
	}

	[Test]
	public async Task TheMinimumIsTheSecondOperandUnlessTheFirstIsLess()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatMinimum(x, y)).IsSameReferenceAs(factory.IfThenElse(factory.FloatCompare(TermKind.FloatGreater, y, x), x, y));
			await Assert.That(factory.FloatMaximum(x, y)).IsSameReferenceAs(factory.IfThenElse(factory.FloatCompare(TermKind.FloatGreater, x, y), x, y));
			await Assert.That(factory.FloatMinimum(x, y)).IsNotSameReferenceAs(factory.FloatMinimum(y, x)).Because("the results differ if one is not a number");
		}
	}

	[Test]
	public async Task TheWidthOfAConvertedIntegerDoesNotMatter()
	{
		Term number = factory.Unknown(32);
		Term small = factory.Unknown(8);
		Term large = factory.Unknown(64);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ConvertIntegerToFloat(true, factory.SignExtend(number, 64), 32)).IsSameReferenceAs(factory.ConvertIntegerToFloat(true, number, 32));
			await Assert.That(factory.ConvertIntegerToFloat(true, factory.ZeroExtend(small, 64), 32)).IsSameReferenceAs(factory.ConvertIntegerToFloat(true, factory.ZeroExtend(small, 32), 32));
			await Assert.That(factory.ConvertIntegerToFloat(false, number, 64)).IsSameReferenceAs(factory.ConvertIntegerToFloat(true, factory.ZeroExtend(number, 64), 64));
			await Assert.That(factory.ConvertIntegerToFloat(false, number, 64)).IsNotSameReferenceAs(factory.ConvertIntegerToFloat(true, number, 64));
			await Assert.That(factory.ConvertIntegerToFloat(false, large, 64)).IsNotSameReferenceAs(factory.ConvertIntegerToFloat(true, large, 64));
			await Assert.That(factory.ConvertIntegerToFloat(true, factory.Constant(5, 64), 32)).IsSameReferenceAs(factory.ConvertIntegerToFloat(true, factory.Int32(5), 32));
		}
	}

	[Test]
	public async Task ConvertingToTheSameWidthDoesNothing()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ConvertFloat(x, 32)).IsSameReferenceAs(x);
			await Assert.That(factory.ConvertFloat(x, 64).Width).IsEqualTo(64);
			await Assert.That(factory.ConvertFloatToSigned(x, 32).Kind).IsEqualTo(TermKind.ConvertFloatToSigned);
		}
	}

	private Term Single(float value)
	{
		return factory.Constant(BitConverter.SingleToUInt32Bits(value), 32);
	}

	private Term Double(double value)
	{
		return factory.Constant(BitConverter.DoubleToUInt64Bits(value), 64);
	}
}
