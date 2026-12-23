using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// How methods with several blocks look in the source code that the decompiler prints.
/// </summary>
internal class BranchTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	[Test]
	[Arguments("Smaller", "if (P_0 > P_1)\n{\nreturn P_1;\n}\nreturn P_0;")]
	[Arguments("Strike", "if (P_0 != null && P_0.alive)\n{\nP_0.SetHealth(5);\n}")]
	[Arguments("Score", "int health = P_0.GetHealth();\nint num = ((!P_1) ? (health + 5) : (health - 10));\nreturn num * 3;")]
	[Arguments("Clear", "if (P_0)\n{\nRegistry.size = 0;\n}")]
	public async Task SamplesLookLikeTheirSource(string name, string expected)
	{
		BranchingMethod sample = BranchingMethods.GetAll(Game).Single(m => m.Sample.Method.Name == name);

		string source = fixture.Print(sample.Sample.Lift(new TermFactory(EngineLimits.Default)));

		await Assert.That(source).IsEqualTo(expected);
	}

	[Test]
	public async Task EverySampleWithBranchesIsProven()
	{
		foreach (BranchingMethod sample in BranchingMethods.GetAll(Game))
		{
			string source = fixture.Print(sample.Sample.Lift(new TermFactory(EngineLimits.Default)));
			TestContext.Current?.Output.WriteLine($"{sample.Sample.Method}\n{source}\n");

			await Assert.That(source).DoesNotContain("goto");
		}
	}

	/// <summary>
	/// Both variables of a loop get the old value of the other one, so one of them has to be kept.
	/// </summary>
	[Test]
	public async Task ValuesOfALoopAreExchangedAtTheSameMoment()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Int32, Game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		Term first = terms.Argument(1, Game.Int32);
		Term second = terms.Argument(2, Game.Int32);
		Term a = terms.Symbol(1, 0, 32, Game.Int32);
		Term b = terms.Symbol(1, 1, 32, null);
		LiftedMethod lifted = new(method, terms, [],
		[
			CreateBlock(0, BlockExit.Jump(new BlockEdge(1, [first, second]))),
			CreateBlock(1, BlockExit.Branch(terms.Less(true, a, b), new BlockEdge(1, [b, a]), new BlockEdge(2, [])), a, b),
			CreateBlock(2, BlockExit.Return(first)),
		]);

		string source = fixture.Print(lifted);

		await Assert.That(source).IsEqualTo("int num = P_0;\nint num2 = P_1;\nwhile (num < num2)\n{\nint num3 = num;\nnum = num2;\nnum2 = num3;\n}\nreturn P_0;");
	}

	private static LiftedBlock CreateBlock(int index, BlockExit exit, params ImmutableArray<Term> parameters)
	{
		return new LiftedBlock(index, (ulong)index, parameters, [], [], [], exit);
	}
}
