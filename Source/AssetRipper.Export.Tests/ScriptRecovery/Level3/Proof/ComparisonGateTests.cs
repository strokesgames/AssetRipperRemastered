using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

internal class ComparisonGateTests
{
	[Test]
	public async Task OnlyCorrectBodiesOpenTheGate()
	{
		ComparisonGate gate = new();
		gate.Add("A::a", BodyComparison.Identical, null);
		gate.Add("A::b", BodyComparison.Equivalent, "expanded: B::b");

		using (Assert.Multiple())
		{
			await Assert.That(gate.FindProblems([])).IsEmpty();
			await Assert.That(gate.GetSummary()).IsEqualTo("Identical 1, Equivalent 1");
		}
	}

	[Test]
	public async Task ADifferentBodyClosesTheGateEvenIfItIsListed()
	{
		ComparisonGate gate = new();
		gate.Add("A::a", BodyComparison.Different, "returns 1");

		await Assert.That(gate.FindProblems(["A::a"])).IsEquivalentTo(["different: A::a: returns 1", "no longer undecided: A::a"]);
	}

	[Test]
	public async Task AnUndecidedBodyMustBeReviewed()
	{
		ComparisonGate gate = new();
		gate.Add("A::a", BodyComparison.Undecided, "Math.Abs");
		gate.Add("A::b", BodyComparison.Undecided, "a loop");

		using (Assert.Multiple())
		{
			await Assert.That(gate.FindProblems(["# Math.Abs has no IL", "", "A::a"])).IsEquivalentTo(["not reviewed: A::b: a loop"]);
			await Assert.That(gate.FindProblems(["A::a", " A::b "])).IsEmpty();
		}
	}

	[Test]
	public async Task TheListCanOnlyShrink()
	{
		ComparisonGate gate = new();
		gate.Add("A::a", BodyComparison.Equivalent, null);

		await Assert.That(gate.FindProblems(["A::a", "A::removed"])).IsEquivalentTo(["no longer undecided: A::a", "no longer undecided: A::removed"]);
	}
}
