using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// Tests for the search of a part in a term.
/// </summary>
internal class TermSearchTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	[Test]
	public async Task PartsAreFoundAtEveryDepth()
	{
		Term a = terms.Argument(0, game.Single);
		Term b = terms.Argument(1, game.Single);
		Term sum = terms.FloatOperation(TermKind.FloatAdd, a, b);
		Term product = terms.FloatOperation(TermKind.FloatMultiply, sum, a);

		using (Assert.Multiple())
		{
			await Assert.That(TermSearch.Mentions(product, product)).IsTrue();
			await Assert.That(TermSearch.Mentions(product, sum)).IsTrue();
			await Assert.That(TermSearch.Mentions(product, b)).IsTrue();
			await Assert.That(TermSearch.Mentions(sum, product)).IsFalse();
			await Assert.That(TermSearch.Mentions(product, terms.Argument(2, game.Single))).IsFalse();
			await Assert.That(TermSearch.Mentions(sum, terms.FloatOperation(TermKind.FloatAdd, b, b))).IsFalse();
		}
	}

	/// <summary>
	/// Each step uses the last one three times, so there are 3^60 ways to the innermost value. One look at each part is enough.
	/// </summary>
	[Test]
	public async Task SharedPartsAreLookedAtOnce()
	{
		Term first = terms.Argument(0, game.Single);
		Term unused = terms.Argument(1, game.Single);
		Term value = first;
		for (int i = 0; i < 60; i++)
		{
			value = terms.FloatOperation(TermKind.FloatAdd, value, terms.FloatOperation(TermKind.FloatMultiply, value, value));
		}

		await Assert.That(TermSearch.Mentions(value, first)).IsTrue();
		await Assert.That(TermSearch.Mentions(value, unused)).IsFalse();
	}

	[Test]
	public async Task ParametersOfBlocksAreFoundInAllTerms()
	{
		Term first = terms.Symbol(1, 0, 32, null);
		Term second = terms.Symbol(1, 1, 32, null);
		Term third = terms.Symbol(2, 0, 32, null);
		Term sum = terms.Add(terms.Multiply(first, terms.Argument(0, game.Int32)), first);

		using (Assert.Multiple())
		{
			await Assert.That(TermSearch.FindSymbols([sum, terms.ZeroExtend(second, 64), terms.Int32(3)]).SetEquals([first, second])).IsTrue();
			await Assert.That(TermSearch.FindSymbols([terms.Argument(0, game.Int32)])).IsEmpty();
			await Assert.That(TermSearch.Mentions(sum, first)).IsTrue();
			await Assert.That(TermSearch.Mentions(sum, third)).IsFalse();
		}
	}

	/// <summary>
	/// A property is looked for in every part once, no matter how often the part occurs.
	/// </summary>
	[Test]
	public async Task APropertyIsAskedOnceForEachPart()
	{
		Term first = terms.Argument(0, game.Single);
		Term value = first;
		for (int i = 0; i < 60; i++)
		{
			value = terms.FloatOperation(TermKind.FloatAdd, value, terms.FloatOperation(TermKind.FloatMultiply, value, value));
		}
		int count = 0;

		using (Assert.Multiple())
		{
			await Assert.That(TermSearch.Exists(value, t => t == value)).IsTrue();
			await Assert.That(TermSearch.Exists(value, t => t.Kind is TermKind.Argument)).IsTrue();
			await Assert.That(TermSearch.Exists(value, t =>
			{
				count++;
				return t.Kind is TermKind.Load;
			})).IsFalse();
			await Assert.That(count).IsEqualTo(121);
		}
	}
}
