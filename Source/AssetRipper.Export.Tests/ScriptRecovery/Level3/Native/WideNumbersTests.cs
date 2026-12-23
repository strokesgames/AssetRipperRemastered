using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// When adding to a number and widening it can change places.
/// </summary>
internal class WideNumbersTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private Term Number => terms.Argument(0, game.Int32);

	private Term Other => terms.Argument(1, game.Int32);

	private Term Length => terms.ZeroExtend(terms.ArrayLength(terms.Argument(2, game.Model.GetArrayType(game.Int32))), 32);

	[Test]
	public async Task ANumberThatIsLessThanAnotherOneCanGoUpByOne()
	{
		Term next = terms.SignExtend(terms.Add(Number, terms.Constant(1, 32)), 64);
		Term afterNext = terms.SignExtend(terms.Add(Number, terms.Constant(2, 32)), 64);
		Term wide = terms.Add(terms.SignExtend(Number, 64), terms.Constant(1, 64));

		using (Assert.Multiple())
		{
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(true, Number, Other)], next)).IsSameReferenceAs(wide);
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(false, Number, Length)], next)).IsSameReferenceAs(wide);
			await Assert.That(WideNumbers.Expand(terms, [terms.Not(terms.Equal(Number, terms.Constant(int.MaxValue, 32)))], next)).IsSameReferenceAs(wide);
			await Assert.That(WideNumbers.Expand(terms, [], next)).IsSameReferenceAs(next).Because("it can be the largest number");
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(true, Other, Number)], next)).IsSameReferenceAs(next).Because("that is the wrong direction");
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(false, Number, Other)], next)).IsSameReferenceAs(next).Because("without a sign, a negative number is a large one");
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(true, Number, Other)], afterNext)).IsSameReferenceAs(afterNext).Because("it can be the second largest number");
		}
	}

	[Test]
	public async Task ANumberThatIsNoIndexCanBeNegative()
	{
		Term next = terms.ZeroExtend(terms.Add(Number, terms.Constant(1, 32)), 64);
		Term previous = terms.ZeroExtend(terms.Subtract(Number, terms.Constant(1, 32)), 64);

		using (Assert.Multiple())
		{
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(false, Number, Length)], next)).IsSameReferenceAs(terms.Add(terms.ZeroExtend(Number, 64), terms.Constant(1, 64)));
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(true, Number, Other)], next)).IsSameReferenceAs(next).Because("-1 becomes 0, but not if it is widened first");
			await Assert.That(WideNumbers.Expand(terms, [terms.Less(false, Number, Length)], previous)).IsSameReferenceAs(previous).Because("0 becomes -1");
		}
	}

	[Test]
	public async Task AnAddressFollowsFromTheIndex()
	{
		Term index = terms.SignExtend(Number, 64);
		Term address = terms.Add(terms.Multiply(index, terms.Constant(8, 64)), terms.Constant(40, 64));

		using (Assert.Multiple())
		{
			await Assert.That(LinearRelation.Find(terms, address, index)).IsEqualTo(new LinearRelation(8, 40));
			await Assert.That(LinearRelation.Find(terms, address, terms.Add(index, terms.Constant(1, 64)))).IsEqualTo(new LinearRelation(8, 32));
			await Assert.That(LinearRelation.Find(terms, address, terms.SignExtend(Other, 64))).IsNull();
			await Assert.That(LinearRelation.Find((Constant(1, 32), Constant(40, 64)), (Constant(2, 32), Constant(48, 64)))).IsEqualTo(new LinearRelation(8, 32));
			await Assert.That(LinearRelation.Find((Constant(0, 32), Constant(0, 64)), (Constant(1, 32), Constant(1, 64)))).IsNull().Because("these are two counters");
			await Assert.That(LinearRelation.Find((Constant(1, 32), Constant(40, 64)), (Constant(3, 32), Constant(47, 64)))).IsNull();
			await Assert.That(new LinearRelation(8, 32).Apply(terms, Number)).IsSameReferenceAs(terms.Add(terms.Multiply(index, terms.Constant(8, 64)), terms.Constant(32, 64)));
		}
	}

	private Term Constant(int value, int width)
	{
		return terms.SignedConstant(value, width);
	}
}
