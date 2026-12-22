using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class ComparisonRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task NarrowAndWideComparisonsAreTheSame()
	{
		// Machine code compares bytes, and IL compares the 32-bit slots they were widened to.
		Term x = factory.Unknown(8);
		Term y = factory.Unknown(8, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Equal(factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.Equal(x, y));
			await Assert.That(factory.Equal(factory.SignExtend(x, 32), factory.SignExtend(y, 32))).IsSameReferenceAs(factory.Equal(x, y));
			await Assert.That(factory.Less(true, factory.SignExtend(x, 32), factory.SignExtend(y, 32))).IsSameReferenceAs(factory.Less(true, x, y));
			await Assert.That(factory.Less(false, factory.SignExtend(x, 32), factory.SignExtend(y, 32))).IsSameReferenceAs(factory.Less(false, x, y));
			await Assert.That(factory.Less(false, factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.Less(false, x, y));
			await Assert.That(factory.Less(true, factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.Less(false, x, y)).Because("widened unsigned numbers are never negative");
			await Assert.That(factory.Equal(factory.ZeroExtend(x, 32), factory.SignExtend(y, 32))).IsNotSameReferenceAs(factory.Equal(x, y)).Because("different extensions do not cancel");
		}
	}

	[Test]
	public async Task ManyFieldsCanBeComparedAtOnce()
	{
		Term a = factory.Unknown(32);
		Term b = factory.Unknown(32, 1);
		Term c = factory.Unknown(32, 2);
		Term d = factory.Unknown(32, 3);
		Term differences = factory.Or(factory.Xor(a, b), factory.Xor(c, d));

		using (Assert.Multiple())
		{
			await Assert.That(factory.IsZero(differences)).IsSameReferenceAs(factory.And(factory.Equal(a, b), factory.Equal(c, d)));
			await Assert.That(factory.IsZero(factory.Or(differences, factory.Int32(4)))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Equal(factory.Xor(a, b), factory.Int32(3)).Kind).IsEqualTo(TermKind.Equal).Because("two bits differ");
			await Assert.That(factory.Equal(factory.Xor(a, factory.Int32(5)), factory.Int32(3))).IsSameReferenceAs(factory.Equal(a, factory.Int32(6)));
			await Assert.That(factory.Equal(factory.Or(a, factory.Int32(4)), factory.Int32(6)).IsConstant).IsFalse();
			await Assert.That(factory.Equal(differences, factory.Int32(1)).Kind).IsEqualTo(TermKind.Equal).Because("each bit can come from either of them");
		}
	}

	[Test]
	public async Task ComparisonsWithConstantsAreNarrow()
	{
		Term x = factory.Unknown(8);
		Term wide = factory.ZeroExtend(x, 32);
		Term signed = factory.SignExtend(x, 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Equal(wide, factory.Int32(5))).IsSameReferenceAs(factory.Equal(x, factory.Constant(5, 8)));
			await Assert.That(factory.Equal(signed, factory.Int32(-1))).IsSameReferenceAs(factory.Equal(x, factory.Constant(0xFF, 8)));
			await Assert.That(factory.Less(true, wide, factory.Int32(200))).IsSameReferenceAs(factory.Less(false, x, factory.Constant(200, 8)));
			await Assert.That(factory.Less(true, signed, factory.Int32(-5))).IsSameReferenceAs(factory.Less(true, x, factory.Constant(0xFB, 8)));
		}
	}

	[Test]
	public async Task ComparisonsOutsideOfTheRangeAreDecided()
	{
		Term x = factory.Unknown(8);
		Term wide = factory.ZeroExtend(x, 32);
		Term signed = factory.SignExtend(x, 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Equal(wide, factory.Int32(256))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Equal(signed, factory.Int32(128))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Less(true, wide, factory.Int32(256))).IsSameReferenceAs(factory.True);
			await Assert.That(factory.Less(true, wide, factory.Int32(0))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Less(true, signed, factory.Int32(-128))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Less(true, factory.Int32(-129), signed)).IsSameReferenceAs(factory.True);
			await Assert.That(factory.Less(false, factory.Unknown(32), factory.Int32(0))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Less(false, factory.Int32(-1), factory.Unknown(32))).IsSameReferenceAs(factory.False);
		}
	}

	[Test]
	public async Task EquationsAreBalanced()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term difference = factory.Subtract(x, y);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IsZero(difference)).IsSameReferenceAs(factory.Equal(x, y));
			await Assert.That(factory.Equal(y, x)).IsSameReferenceAs(factory.Equal(x, y));
			await Assert.That(factory.Equal(factory.Add(x, factory.Int32(5)), factory.Int32(8))).IsSameReferenceAs(factory.Equal(x, factory.Int32(3)));
			await Assert.That(factory.Equal(factory.Negate(x), factory.Int32(3))).IsSameReferenceAs(factory.Equal(x, factory.Int32(-3)));
			await Assert.That(factory.Equal(x, factory.Add(y, factory.Int32(5)))).IsSameReferenceAs(factory.Equal(difference, factory.Int32(5)));
			await Assert.That(factory.Equal(factory.Subtract(y, x), factory.Int32(-5))).IsSameReferenceAs(factory.Equal(difference, factory.Int32(5)));
			await Assert.That(factory.Equal(factory.Add(x, factory.Int32(1)), x)).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Equal(factory.Scale(x, 4), factory.Int32(8))).IsNotSameReferenceAs(factory.Equal(x, factory.Int32(2))).Because("4 * x wraps around");
		}
	}

	[Test]
	public async Task EqualityOfConditionsIsLogic()
	{
		Term a = factory.Unknown(1);
		Term b = factory.Unknown(1, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Equal(a, b)).IsSameReferenceAs(factory.Not(factory.Xor(a, b)));
			await Assert.That(factory.IsZero(factory.ZeroExtend(a, 32))).IsSameReferenceAs(factory.Not(a));
			await Assert.That(factory.Equal(factory.ZeroExtend(a, 8), factory.Constant(1, 8))).IsSameReferenceAs(a);
			await Assert.That(factory.Less(false, a, b)).IsSameReferenceAs(factory.And(factory.Not(a), b));
			await Assert.That(factory.Less(true, a, b)).IsSameReferenceAs(factory.And(a, factory.Not(b)));
		}
	}

	[Test]
	public async Task ATestOfASingleBitIsThatBit()
	{
		Term x = factory.Unknown(32);
		Term test = factory.And(x, factory.Int32(0x10));
		Term bit = factory.Extract(x, 4, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IsZero(test)).IsSameReferenceAs(factory.Not(bit));
			await Assert.That(factory.Equal(test, factory.Int32(0x10))).IsSameReferenceAs(bit);
			await Assert.That(factory.Equal(test, factory.Int32(0x11))).IsSameReferenceAs(factory.False);
		}
	}

	[Test]
	public async Task ANegativeNumberHasItsHighestBitSet()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Less(true, x, factory.Int32(0))).IsSameReferenceAs(factory.Extract(x, 31, 1));
			await Assert.That(factory.Less(true, factory.Int32(-1), x)).IsSameReferenceAs(factory.Not(factory.Extract(x, 31, 1)));
		}
	}

	[Test]
	public async Task ConstantsAreOnTheRight()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Less(true, factory.Int32(5), x)).IsSameReferenceAs(factory.Not(factory.Less(true, x, factory.Int32(6))));
			await Assert.That(factory.Less(false, factory.Int32(0), x)).IsSameReferenceAs(factory.Not(factory.IsZero(x))).Because("cgt.un with null is how IL tests a reference");
			await Assert.That(factory.Less(false, x, factory.Int32(1))).IsSameReferenceAs(factory.IsZero(x));
			await Assert.That(factory.Less(false, x, factory.Int32(-1))).IsSameReferenceAs(factory.Not(factory.Equal(x, factory.Int32(-1))));
			await Assert.That(factory.Less(true, x, factory.Int32(int.MinValue + 1))).IsSameReferenceAs(factory.Equal(x, factory.Int32(int.MinValue)));
			await Assert.That(factory.Less(true, x, factory.Int32(int.MaxValue))).IsSameReferenceAs(factory.Not(factory.Equal(x, factory.Int32(int.MaxValue))));
		}
	}

	[Test]
	public async Task ComparisonsOfAChoiceWithConstantsAreDecidedPerArm()
	{
		Term c = factory.Unknown(1);
		Term x = factory.Unknown(32);
		Term choice = factory.IfThenElse(c, factory.Int32(5), factory.Int32(3));
		Term half = factory.IfThenElse(c, factory.Int32(5), x);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Equal(choice, factory.Int32(5))).IsSameReferenceAs(c);
			await Assert.That(factory.Equal(choice, factory.Int32(3))).IsSameReferenceAs(factory.Not(c));
			await Assert.That(factory.Equal(choice, factory.Int32(4))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Less(true, choice, factory.Int32(4))).IsSameReferenceAs(factory.Not(c));
			await Assert.That(factory.Less(true, factory.Int32(4), choice)).IsSameReferenceAs(c);
			await Assert.That(factory.Equal(half, factory.Int32(5))).IsSameReferenceAs(factory.Or(c, factory.Equal(x, factory.Int32(5))));
			await Assert.That(factory.Equal(half, factory.Int32(7))).IsSameReferenceAs(factory.And(factory.Not(c), factory.Equal(x, factory.Int32(7))));
		}
	}

	[Test]
	public async Task LessThanAndGreaterThanAreDifferentConditions()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Less(true, x, y)).IsNotSameReferenceAs(factory.Less(false, x, y));
			await Assert.That(factory.Not(factory.Less(true, x, y))).IsNotSameReferenceAs(factory.Less(true, y, x));
			await Assert.That(factory.Less(true, x, x)).IsSameReferenceAs(factory.False);
		}
	}

	[Test]
	public async Task HandlesAreNeverNull()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.IsZero(factory.StringLiteral("text"))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.IsZero(factory.Unknown(64)).IsConstant).IsFalse();
		}
	}
}
