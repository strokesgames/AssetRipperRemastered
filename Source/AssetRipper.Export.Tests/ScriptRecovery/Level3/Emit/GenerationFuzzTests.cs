using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Generates bodies for made-up methods and checks that each one gets a body that does the same.
/// </summary>
/// <remarks>
/// The environment variable <c>ASSETRIPPER_EMIT_ROUNDS</c> sets the number of methods per seed for a longer run.
/// </remarks>
internal class GenerationFuzzTests
{
	private const int DefaultRounds = 400;
	private const int RoundsPerGame = 200;

	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	[Arguments(4)]
	public async Task EveryMethodGetsABodyThatDoesTheSame(int seed)
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_EMIT_ROUNDS"), out int value) ? value : DefaultRounds;
		Random random = new(seed);
		string? problem = null;
		for (int first = 0; first < rounds && problem is null; first += RoundsPerGame)
		{
			SampleGame game = new();
			AccessRules access = new(game.Model);
			BodyGenerator generator = new(new BodyPlanner(game.Model, access, new FixedSummaries()), new IlWriter(game.Model, access));
			for (int round = first; round < first + RoundsPerGame && problem is null; round++)
			{
				LiftedMethod method = RandomMethod.Create(game, random, $"Random{round}");
				problem = FindProblem(game, generator, method) is { } found ? $"seed {seed}, round {round}: {found}\n{Describe(method)}" : null;
			}
		}

		await Assert.That(problem).IsNull();
	}

	/// <remarks>
	/// Some of these methods have no source: a value can be read, with a check for null, for a way that is not taken. All others get a
	/// body, and no body fails the proof.
	/// </remarks>
	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	[Arguments(4)]
	public async Task EveryMethodWithBranchesGetsABodyThatDoesTheSame(int seed)
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_EMIT_ROUNDS"), out int value) ? value : DefaultRounds;
		Random random = new(seed);
		string? problem = null;
		int accepted = 0;
		int total = 0;
		for (int first = 0; first < rounds && problem is null; first += RoundsPerGame)
		{
			SampleGame game = new();
			AccessRules access = new(game.Model);
			FixedSummaries summaries = new();
			BodyGenerator generator = new(new BodyPlanner(game.Model, access, summaries), new IlWriter(game.Model, access));
			BodyChecker checker = new(game.Model, new MetadataLayout(game.Model), access, summaries);
			for (int round = first; round < first + RoundsPerGame && problem is null; round++)
			{
				if (RandomMethod.CreateWithBranches(game, random, $"Random{round}") is not { } method)
				{
					continue;
				}
				total++;
				try
				{
					GeneratedBody body = generator.Generate(method);
					CheckResult result = checker.Check(method, body);
					accepted += result.IsAccepted ? 1 : 0;
					problem = result.IsAccepted ? null : $"seed {seed}, round {round}: {result.Obligation} {result.Detail}\n{method.Method}\n{string.Join('\n', body.Body.Instructions)}";
				}
				catch (StubException exception) when (exception.Reason is StubReason.NullCheckWithoutSource or StubReason.ClassInitializationWithoutSource)
				{
				}
				catch (StubException exception)
				{
					problem = $"seed {seed}, round {round}: {exception.Message}";
				}
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsNull();
			await Assert.That(accepted).IsGreaterThan(total * 8 / 10);
		}
	}

	private static string? FindProblem(SampleGame game, BodyGenerator generator, LiftedMethod method)
	{
		if (LiftedMethodValidator.FindProblem(method) is { } problem)
		{
			return problem;
		}
		GeneratedBody body;
		try
		{
			body = generator.Generate(method);
		}
		catch (StubException exception)
		{
			return exception.Message;
		}
		LiftedMethod actual = StraightLineEvaluator.Read(game.Model, method.Method, body.Body, method.Terms, body.Witness.EmptyCalls);
		return StraightLineEvaluator.FindDifference(method, actual) is { } difference
			? $"{difference}\n{string.Join('\n', body.Body.Instructions)}"
			: null;
	}

	private static string Describe(LiftedMethod method)
	{
		return $"{method.Method}\n{string.Join('\n', method.Blocks[0].Effects)}\n=> {method.Blocks[0].Exit.Value}";
	}
}
