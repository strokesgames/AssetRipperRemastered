using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class ConditionRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task NotTwiceIsNothing()
	{
		Term a = factory.Unknown(1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Not(factory.Not(a))).IsSameReferenceAs(a);
			await Assert.That(factory.Not(factory.True)).IsSameReferenceAs(factory.False);
		}
	}

	[Test]
	public async Task NotMovesIntoAChoice()
	{
		Term c = factory.Unknown(1);
		Term a = factory.Unknown(1, 1);
		Term b = factory.Unknown(1, 2);
		Term choice = factory.IfThenElse(c, a, b);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Not(choice)).IsSameReferenceAs(factory.IfThenElse(c, factory.Not(a), factory.Not(b)));
			await Assert.That(factory.Not(factory.Not(choice))).IsSameReferenceAs(choice);
		}
	}

	[Test]
	public async Task ADecidedChoiceDisappears()
	{
		Term c = factory.Unknown(1);
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IfThenElse(factory.True, x, y)).IsSameReferenceAs(x);
			await Assert.That(factory.IfThenElse(factory.False, x, y)).IsSameReferenceAs(y);
			await Assert.That(factory.IfThenElse(c, x, x)).IsSameReferenceAs(x);
			await Assert.That(factory.IfThenElse(factory.Not(c), x, y)).IsSameReferenceAs(factory.IfThenElse(c, y, x));
		}
	}

	[Test]
	public async Task AChoiceThatWasAlreadyMadeIsNotRepeated()
	{
		Term c = factory.Unknown(1);
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term z = factory.Unknown(32, 2);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IfThenElse(c, factory.IfThenElse(c, x, z), y)).IsSameReferenceAs(factory.IfThenElse(c, x, y));
			await Assert.That(factory.IfThenElse(c, x, factory.IfThenElse(c, z, y))).IsSameReferenceAs(factory.IfThenElse(c, x, y));
		}
	}

	[Test]
	public async Task AChoiceBetweenConditionsIsLogic()
	{
		Term c = factory.Unknown(1);
		Term a = factory.Unknown(1, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IfThenElse(c, factory.True, factory.False)).IsSameReferenceAs(c);
			await Assert.That(factory.IfThenElse(c, factory.False, factory.True)).IsSameReferenceAs(factory.Not(c));
			await Assert.That(factory.IfThenElse(c, a, factory.False)).IsSameReferenceAs(factory.And(c, a));
			await Assert.That(factory.IfThenElse(c, a, factory.True)).IsSameReferenceAs(factory.Or(factory.Not(c), a));
			await Assert.That(factory.IfThenElse(c, factory.True, a)).IsSameReferenceAs(factory.Or(c, a));
			await Assert.That(factory.IfThenElse(c, factory.False, a)).IsSameReferenceAs(factory.And(factory.Not(c), a));
			await Assert.That(factory.IfThenElse(c, c, a)).IsSameReferenceAs(factory.Or(c, a));
			await Assert.That(factory.IfThenElse(c, a, c)).IsSameReferenceAs(factory.And(c, a));
			await Assert.That(factory.IfThenElse(c, a, factory.Not(a))).IsSameReferenceAs(factory.Not(factory.Xor(c, a)));
		}
	}

	[Test]
	public async Task AChoiceBetweenConstantsIsASum()
	{
		// "c ? 5 : 3" compiles to "lea eax, [rcx*2+3]".
		Term c = factory.Unknown(1);
		Term computed = factory.Add(factory.Scale(factory.ZeroExtend(c, 32), 2), factory.Int32(3));

		await Assert.That(factory.IfThenElse(c, factory.Int32(5), factory.Int32(3))).IsSameReferenceAs(computed);
	}

	[Test]
	public async Task ChoosingBetweenEqualValuesIsNoChoice()
	{
		Term x = factory.Unknown(64);
		Term y = factory.Unknown(64, 1);
		Term equal = factory.Equal(x, y);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IfThenElse(equal, x, y)).IsSameReferenceAs(y);
			await Assert.That(factory.IfThenElse(equal, y, x)).IsSameReferenceAs(x);
			await Assert.That(factory.IfThenElse(factory.IsZero(x), factory.Null(), x)).IsSameReferenceAs(x);
			await Assert.That(factory.IfThenElse(factory.IsZero(x), y, x).Kind).IsEqualTo(TermKind.IfThenElse);
		}
	}

	[Test]
	public async Task AChoiceBetweenWidenedValuesIsNarrow()
	{
		Term c = factory.Unknown(1);
		Term x = factory.Unknown(8);
		Term y = factory.Unknown(8, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.IfThenElse(c, factory.ZeroExtend(x, 32), factory.ZeroExtend(y, 32))).IsSameReferenceAs(factory.ZeroExtend(factory.IfThenElse(c, x, y), 32));
			await Assert.That(factory.IfThenElse(c, factory.SignExtend(x, 32), factory.Int32(-1))).IsSameReferenceAs(factory.SignExtend(factory.IfThenElse(c, x, factory.Constant(0xFF, 8)), 32));
		}
	}
}
