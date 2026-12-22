using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// Checks the hand-written samples with branches themselves.
/// </summary>
internal class BranchingMethodsTests
{
	private readonly SampleGame game = new();

	[Test]
	public async Task TheMeaningOfEverySampleIsWellFormed()
	{
		using (Assert.Multiple())
		{
			foreach (BranchingMethod sample in BranchingMethods.GetAll(game))
			{
				LiftedMethod lifted = sample.Sample.Lift(new TermFactory(EngineLimits.Default));

				await Assert.That(LiftedMethodValidator.FindProblem(lifted)).IsNull().Because(sample.Sample.Method.ToString());
				await Assert.That(lifted.Blocks.Length).IsGreaterThan(1);
			}
		}
	}

	[Test]
	public async Task TheInstructionsOfEverySampleAreProven()
	{
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);

		using (Assert.Multiple())
		{
			foreach (BranchingMethod sample in BranchingMethods.GetAll(game))
			{
				TermFactory terms = new(EngineLimits.Default);
				CheckResult result = checker.Check(sample.Sample.Lift(terms), sample.Sample.Generate(terms));

				await Assert.That(result.IsAccepted).IsTrue().Because($"{sample.Sample.Method}: {result.Obligation} {result.Detail}");
			}
		}
	}
}
