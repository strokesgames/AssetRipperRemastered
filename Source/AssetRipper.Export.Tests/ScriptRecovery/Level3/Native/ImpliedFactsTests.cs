using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Tests for the facts that a condition brings into the next blocks. The checker has to find each of them again.
/// </summary>
internal class ImpliedFactsTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	/// <summary>
	/// A counter below a limit can go up once more, also after the limit is forgotten.
	/// </summary>
	[Test]
	public async Task ACounterBelowALimitIsNotTheLargestNumber()
	{
		Term index = terms.Argument(0, game.Int32);
		Term isSmaller = terms.Less(true, index, terms.Argument(1, game.Int32));

		await Assert.That(Find(isSmaller, true).SetEquals([isSmaller, terms.Not(terms.Equal(index, terms.Constant(int.MaxValue, 32)))])).IsTrue();
	}

	/// <summary>
	/// The length of an array never goes up. Saying that it is not the largest number helps nobody, and the checker compares it with 31
	/// bits, where it does not see why that is true.
	/// </summary>
	[Test]
	public async Task ALengthBelowALimitSaysNothingMore()
	{
		Term length = terms.ArrayLength(terms.Argument(0, game.Model.GetArrayType(game.Int32)));
		Term isShorter = terms.Less(true, length, terms.Argument(1, game.Int32));

		await Assert.That(Find(isShorter, true).SetEquals([isShorter])).IsTrue();
	}

	[Test]
	public async Task AConditionThatDoesNotHoldSaysNothingAboutTheLargestNumber()
	{
		Term isSmaller = terms.Less(true, terms.Argument(0, game.Int32), terms.Argument(1, game.Int32));

		await Assert.That(Find(isSmaller, false)).IsEmpty();
	}

	private HashSet<Term> Find(Term condition, bool isTrue)
	{
		HashSet<Term> result = [];
		ImpliedFacts.AddConditions(terms, result, condition, isTrue);
		return result;
	}
}
