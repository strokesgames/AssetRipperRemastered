using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class SliceRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task NestedExtensionsBecomeOne()
	{
		Term x = factory.Unknown(8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ZeroExtend(factory.ZeroExtend(x, 16), 64)).IsSameReferenceAs(factory.ZeroExtend(x, 64));
			await Assert.That(factory.SignExtend(factory.SignExtend(x, 16), 64)).IsSameReferenceAs(factory.SignExtend(x, 64));
			await Assert.That(factory.SignExtend(factory.ZeroExtend(x, 16), 64)).IsSameReferenceAs(factory.ZeroExtend(x, 64)).Because("the sign of a widened unsigned number is zero");
			await Assert.That(factory.ZeroExtend(factory.SignExtend(x, 16), 64).Arguments[0]).IsSameReferenceAs(factory.SignExtend(x, 16)).Because("this one really has two steps");
			await Assert.That(factory.SignExtend(x, 8)).IsSameReferenceAs(x);
		}
	}

	[Test]
	public async Task ExtensionsOfConstantsAreComputed()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.ZeroExtend(factory.Constant(0x80, 8), 32)).IsSameReferenceAs(factory.Int32(0x80));
			await Assert.That(factory.SignExtend(factory.Constant(0x80, 8), 32)).IsSameReferenceAs(factory.Int32(-128));
			await Assert.That(factory.SignExtend(factory.Constant(0x7F, 8), 128)).IsSameReferenceAs(factory.Constant(0x7F, 128));
		}
	}

	[Test]
	public async Task ASliceOfAnExtensionIsASliceOfTheOriginal()
	{
		Term x = factory.Unknown(16);
		Term zero = factory.ZeroExtend(x, 64);
		Term sign = factory.SignExtend(x, 64);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Truncate(zero, 16)).IsSameReferenceAs(x);
			await Assert.That(factory.Truncate(sign, 8)).IsSameReferenceAs(factory.Truncate(x, 8));
			await Assert.That(factory.Truncate(sign, 32)).IsSameReferenceAs(factory.SignExtend(x, 32));
			await Assert.That(factory.Extract(zero, 32, 32)).IsSameReferenceAs(factory.Int32(0));
			await Assert.That(factory.Extract(zero, 8, 32)).IsSameReferenceAs(factory.ZeroExtend(factory.Extract(x, 8, 8), 32));
			await Assert.That(factory.Extract(sign, 32, 32)).IsSameReferenceAs(factory.SignExtend(factory.Extract(x, 15, 1), 32));
		}
	}

	[Test]
	public async Task SlicesOfSlicesBecomeOne()
	{
		Term x = factory.Unknown(64);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Extract(factory.Extract(x, 16, 32), 8, 8)).IsSameReferenceAs(factory.Extract(x, 24, 8));
			await Assert.That(factory.Extract(x, 0, 64)).IsSameReferenceAs(x);
			await Assert.That(factory.Extract(factory.Constant(0x123456, 64), 8, 8)).IsSameReferenceAs(factory.Constant(0x34, 8));
		}
	}

	[Test]
	public async Task LowBitsOfArithmeticOnlyNeedLowBits()
	{
		Term x = factory.Unknown(64);
		Term y = factory.Unknown(64, 1);
		Term a = factory.Truncate(x, 32);
		Term b = factory.Truncate(y, 32);
		Term n = factory.Unknown(8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Truncate(factory.Add(factory.Scale(x, 4), factory.Constant(0x1_0000_0005, 64)), 32)).IsSameReferenceAs(factory.Add(factory.Scale(a, 4), factory.Int32(5)));
			await Assert.That(factory.Truncate(factory.Multiply(x, y), 32)).IsSameReferenceAs(factory.Multiply(a, b));
			await Assert.That(factory.Truncate(factory.ShiftLeft(x, n), 32)).IsSameReferenceAs(factory.ShiftLeft(a, n));
			await Assert.That(factory.Truncate(factory.ShiftRight(x, n), 32).Kind).IsEqualTo(TermKind.Extract).Because("higher bits move down");
			await Assert.That(factory.Extract(factory.Add(x, y), 32, 32).Kind).IsEqualTo(TermKind.Extract).Because("the lower half can carry");
		}
	}

	[Test]
	public async Task HighBitsOfAMultipleOfAPowerOfTwoAreASmallerMultiple()
	{
		Term x = factory.Unknown(64);
		Term sum = factory.Add(factory.Scale(x, 0x300), factory.Constant(0x5FF, 64));

		await Assert.That(factory.Extract(sum, 8, 32)).IsSameReferenceAs(factory.Add(factory.Scale(factory.Truncate(x, 32), 3), factory.Int32(5)));
	}

	[Test]
	public async Task ASliceMovesIntoBitwiseOperationsAndChoices()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term condition = factory.Unknown(1);
		Term a = factory.Extract(x, 8, 8);
		Term b = factory.Extract(y, 8, 8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Extract(factory.And(x, y), 8, 8)).IsSameReferenceAs(factory.And(a, b));
			await Assert.That(factory.Extract(factory.Or(x, y), 8, 8)).IsSameReferenceAs(factory.Or(a, b));
			await Assert.That(factory.Extract(factory.Xor(x, y), 8, 8)).IsSameReferenceAs(factory.Xor(a, b));
			await Assert.That(factory.Extract(factory.IfThenElse(condition, x, y), 8, 8)).IsSameReferenceAs(factory.IfThenElse(condition, a, b));
		}
	}

	[Test]
	public async Task NeighboringSlicesAreJoined()
	{
		Term x = factory.Unknown(64);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Concat(factory.Extract(x, 32, 32), factory.Truncate(x, 32))).IsSameReferenceAs(x);
			await Assert.That(factory.Concat(factory.Extract(x, 48, 16), factory.Extract(x, 16, 32), factory.Extract(x, 0, 16))).IsSameReferenceAs(x);
			await Assert.That(factory.Concat(factory.Truncate(x, 32), factory.Extract(x, 32, 32)).Kind).IsEqualTo(TermKind.Concat).Because("the halves are swapped");
			await Assert.That(factory.Concat(factory.Constant(0x12, 8), factory.Constant(0x34, 8))).IsSameReferenceAs(factory.Constant(0x1234, 16));
		}
	}

	[Test]
	public async Task JoinedPartsOfASumAreTheSum()
	{
		// The lower half of a sum is itself a sum in normal form, so it has to be recognized by its value.
		Term sum = factory.Add(factory.Unknown(64), factory.Constant(5, 64));

		await Assert.That(factory.Concat(factory.Extract(sum, 32, 32), factory.Truncate(sum, 32))).IsSameReferenceAs(sum);
	}

	[Test]
	public async Task ZerosAboveAValueAreAnExtension()
	{
		Term x = factory.Unknown(8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Concat(factory.Constant(0, 24), x)).IsSameReferenceAs(factory.ZeroExtend(x, 32));
			await Assert.That(factory.Concat(factory.Constant(3, 24), x).Kind).IsEqualTo(TermKind.ZeroExtend).Because("the upper bits of 3 are zeros too");
		}
	}

	[Test]
	public async Task CopiesOfTheSignAboveAValueAreAnExtension()
	{
		// This is what cdq makes of eax, before edx and eax are divided together.
		Term x = factory.Unknown(32);
		Term edx = factory.ShiftRightSigned(x, factory.Constant(31, 8));

		using (Assert.Multiple())
		{
			await Assert.That(factory.Concat(edx, x)).IsSameReferenceAs(factory.SignExtend(x, 64));
			await Assert.That(factory.Concat(factory.Extract(x, 31, 1), x)).IsSameReferenceAs(factory.SignExtend(x, 33));
		}
	}

	[Test]
	public async Task WritingAPartOfARegisterIsAMask()
	{
		Term x = factory.Unknown(32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Concat(factory.Extract(x, 8, 24), factory.Constant(0, 8))).IsSameReferenceAs(factory.And(x, factory.Constant(0xFFFFFF00, 32)));
			await Assert.That(factory.Concat(factory.Extract(x, 8, 24), factory.Constant(0xFF, 8))).IsSameReferenceAs(factory.Or(x, factory.Int32(0xFF)));
			await Assert.That(factory.Concat(factory.Extract(x, 8, 24), factory.Constant(1, 8)).Kind).IsEqualTo(TermKind.Concat);
		}
	}

	[Test]
	public async Task ASliceOfAConcatenationTakesTheRightParts()
	{
		Term x = factory.Unknown(16);
		Term y = factory.Unknown(16, 1);
		Term both = factory.Concat(x, y);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Extract(both, 16, 16)).IsSameReferenceAs(x);
			await Assert.That(factory.Extract(both, 0, 8)).IsSameReferenceAs(factory.Truncate(y, 8));
			await Assert.That(factory.Extract(both, 8, 16)).IsSameReferenceAs(factory.Concat(factory.Truncate(x, 8), factory.Extract(y, 8, 8)));
		}
	}

	[Test]
	public async Task ExtendingASingleBitWithItsSignIsANegation()
	{
		Term bit = factory.Unknown(1);

		await Assert.That(factory.SignExtend(bit, 32)).IsSameReferenceAs(factory.Negate(factory.ZeroExtend(bit, 32)));
	}

	[Test]
	public async Task ExtensionsAndSlicesOfAChoiceBetweenConstantsAreComputed()
	{
		Term condition = factory.Unknown(1);
		Term choice = factory.IfThenElse(condition, factory.Constant(0xF0, 8), factory.Constant(0x12, 8));

		using (Assert.Multiple())
		{
			await Assert.That(factory.ZeroExtend(choice, 32)).IsSameReferenceAs(factory.IfThenElse(condition, factory.Int32(0xF0), factory.Int32(0x12)));
			await Assert.That(factory.SignExtend(choice, 32)).IsSameReferenceAs(factory.IfThenElse(condition, factory.Int32(-16), factory.Int32(0x12)));
			await Assert.That(factory.Extract(choice, 4, 4)).IsSameReferenceAs(factory.IfThenElse(condition, factory.Constant(0xF, 4), factory.Constant(1, 4)));
		}
	}
}
