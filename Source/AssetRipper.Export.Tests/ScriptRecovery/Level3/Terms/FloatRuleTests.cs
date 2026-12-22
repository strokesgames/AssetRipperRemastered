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
	public async Task NothingIsComputed()
	{
		Term one = factory.Constant(BitConverter.SingleToUInt32Bits(1), 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.FloatOperation(TermKind.FloatAdd, one, one).Kind).IsEqualTo(TermKind.FloatAdd);
			await Assert.That(factory.FloatCompare(TermKind.FloatEqual, one, one).Kind).IsEqualTo(TermKind.FloatEqual).Because("a value that is not a number does not equal itself");
			await Assert.That(factory.Not(factory.FloatCompare(TermKind.FloatGreater, one, one)).Kind).IsEqualTo(TermKind.Not).Because("not greater does not mean less or equal");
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
}
