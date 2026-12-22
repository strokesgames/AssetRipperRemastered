using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class BitwiseRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task OperandsAreFlatSortedAndUnique()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term z = factory.Unknown(32, 2);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(factory.And(x, y), z)).IsSameReferenceAs(factory.And(y, factory.And(z, x)));
			await Assert.That(factory.Or(factory.Or(x, y), x)).IsSameReferenceAs(factory.Or(y, x));
			await Assert.That(factory.And(x, x)).IsSameReferenceAs(x);
			await Assert.That(factory.Xor(factory.Xor(x, y), x)).IsSameReferenceAs(y);
			await Assert.That(factory.Xor(x, x)).IsSameReferenceAs(factory.Int32(0));
		}
	}

	[Test]
	public async Task ConstantsAreCombined()
	{
		Term x = factory.Unknown(32);
		Term minusOne = factory.Int32(-1);
		Term zero = factory.Int32(0);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(factory.And(x, factory.Constant(0xF0F0F0F0, 32)), factory.Constant(0xFF00FF00, 32))).IsSameReferenceAs(factory.And(x, factory.Constant(0xF000F000, 32)));
			await Assert.That(factory.Or(factory.Or(x, factory.Int32(1)), factory.Int32(2))).IsSameReferenceAs(factory.Or(x, factory.Int32(3)));
			await Assert.That(factory.And(x, zero)).IsSameReferenceAs(zero);
			await Assert.That(factory.And(x, minusOne)).IsSameReferenceAs(x);
			await Assert.That(factory.Or(x, zero)).IsSameReferenceAs(x);
			await Assert.That(factory.Or(x, minusOne)).IsSameReferenceAs(minusOne);
			await Assert.That(factory.Xor(x, zero)).IsSameReferenceAs(x);
		}
	}

	[Test]
	public async Task AMaskOfLowBitsIsAnExtension()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(x, factory.Int32(0xFF))).IsSameReferenceAs(factory.ZeroExtend(factory.Truncate(x, 8), 32));
			await Assert.That(factory.And(x, factory.Int32(0xF0))).IsSameReferenceAs(factory.ZeroExtend(factory.And(factory.Truncate(x, 8), factory.Constant(0xF0, 8)), 32));
		}
	}

	[Test]
	public async Task OperationsOnWidenedValuesAreNarrow()
	{
		Term x = factory.Unknown(8);
		Term y = factory.Unknown(8, 1);
		Term wide = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(factory.ZeroExtend(x, 32), wide)).IsSameReferenceAs(factory.ZeroExtend(factory.And(x, factory.Truncate(wide, 8)), 32));
			await Assert.That(factory.Or(factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.ZeroExtend(factory.Or(x, y), 32));
			await Assert.That(factory.Xor(factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.ZeroExtend(factory.Xor(x, y), 32));
			await Assert.That(factory.And(factory.SignExtend(x, 32), factory.SignExtend(y, 32))).IsSameReferenceAs(factory.SignExtend(factory.And(x, y), 32));
			await Assert.That(factory.Or(factory.SignExtend(x, 32), factory.SignExtend(y, 32))).IsSameReferenceAs(factory.SignExtend(factory.Or(x, y), 32));
			await Assert.That(factory.Xor(factory.SignExtend(x, 32), factory.SignExtend(y, 32))).IsSameReferenceAs(factory.SignExtend(factory.Xor(x, y), 32));
			await Assert.That(factory.Or(factory.ZeroExtend(x, 32), wide).Kind).IsEqualTo(TermKind.Or).Because("only one operand is narrow");
		}
	}

	[Test]
	public async Task InvertingAllBitsIsASubtraction()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Complement(x)).IsSameReferenceAs(factory.Subtract(factory.Int32(-1), x));
			await Assert.That(factory.Complement(factory.Complement(x))).IsSameReferenceAs(x);
			await Assert.That(factory.Add(factory.Complement(x), factory.Int32(1))).IsSameReferenceAs(factory.Negate(x));
			await Assert.That(factory.Xor(factory.Complement(x), y)).IsSameReferenceAs(factory.Complement(factory.Xor(x, y)));
			await Assert.That(factory.Xor(factory.Complement(x), factory.Complement(y))).IsSameReferenceAs(factory.Xor(x, y));
		}
	}

	[Test]
	public async Task OneOfSeveralConditionsIsWrittenWithNot()
	{
		Term a = factory.Unknown(1);
		Term b = factory.Unknown(1, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Or(a, b)).IsSameReferenceAs(factory.Not(factory.And(factory.Not(a), factory.Not(b))));
			await Assert.That(factory.Or(factory.Not(a), factory.Not(b))).IsSameReferenceAs(factory.Not(factory.And(a, b)));
			await Assert.That(factory.Or(a, factory.True)).IsSameReferenceAs(factory.True);
			await Assert.That(factory.Or(a, factory.False)).IsSameReferenceAs(a);
		}
	}

	[Test]
	public async Task OppositeConditionsExcludeEachOther()
	{
		Term a = factory.Unknown(1);
		Term b = factory.Unknown(1, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(factory.And(a, b), factory.Not(a))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.Or(factory.Or(a, b), factory.Not(a))).IsSameReferenceAs(factory.True);
			await Assert.That(factory.Xor(a, factory.Not(a))).IsSameReferenceAs(factory.True);
			await Assert.That(factory.Xor(a, factory.Not(b))).IsSameReferenceAs(factory.Not(factory.Xor(a, b)));
		}
	}

	[Test]
	public async Task AConditionThatIsAlreadyDecidedIsLeftOut()
	{
		Term a = factory.Unknown(1);
		Term b = factory.Unknown(1, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(a, factory.Or(a, b))).IsSameReferenceAs(a);
			await Assert.That(factory.And(a, factory.Not(factory.And(a, b)))).IsSameReferenceAs(factory.And(a, factory.Not(b)));
			await Assert.That(factory.Or(a, factory.And(factory.Not(a), b))).IsSameReferenceAs(factory.Or(a, b));
		}
	}

	[Test]
	public async Task EqualAndNotUnorderedIsEqual()
	{
		// ucomiss sets ZF for "equal or unordered" and PF for "unordered", and the compiler tests both.
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term zero = factory.FloatCompare(TermKind.FloatEqualOrUnordered, x, y);
		Term parity = factory.FloatCompare(TermKind.FloatUnordered, y, x);
		Term equal = factory.FloatCompare(TermKind.FloatEqual, x, y);

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(zero, factory.Not(parity))).IsSameReferenceAs(equal);
			await Assert.That(factory.Or(factory.Not(zero), parity)).IsSameReferenceAs(factory.Not(equal));
			await Assert.That(factory.And(zero, factory.Not(factory.FloatCompare(TermKind.FloatUnordered, x, x))).Kind).IsEqualTo(TermKind.And).Because("the operands differ");
		}
	}

	[Test]
	public async Task OperationsOnAChoiceBetweenConstantsAreComputed()
	{
		Term condition = factory.Unknown(1);
		Term choice = factory.IfThenElse(condition, factory.Int32(6), factory.Int32(9));

		using (Assert.Multiple())
		{
			await Assert.That(factory.And(choice, factory.Int32(4))).IsSameReferenceAs(factory.IfThenElse(condition, factory.Int32(4), factory.Int32(0)));
			await Assert.That(factory.Or(choice, factory.Int32(1))).IsSameReferenceAs(factory.IfThenElse(condition, factory.Int32(7), factory.Int32(9)));
			await Assert.That(factory.Xor(choice, factory.Int32(15))).IsSameReferenceAs(factory.IfThenElse(condition, factory.Int32(9), factory.Int32(6)));
			await Assert.That(factory.Xor(factory.ZeroExtend(condition, 32), factory.Constant(0x80000000, 32)))
				.IsSameReferenceAs(factory.IfThenElse(condition, factory.Constant(0x80000001, 32), factory.Constant(0x80000000, 32)));
		}
	}
}
