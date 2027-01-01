using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// IL can only pass an exception on from inside of a handler. A plan that wants it elsewhere has to end with a reason.
/// </summary>
internal class UnplacedRethrowTests
{
	private readonly EmissionFixture fixture = new();

	/// <summary>
	/// The plan is the one for a <c>finally</c> block that an older version of IL2CPP wrote once, but the block behind which the exception
	/// goes on belongs to no handler, as it does when the way without an exception also leads through it.
	/// </summary>
	[Test]
	public async Task AnExceptionThatGoesOnOutsideOfAHandlerIsAReason()
	{
		SampleGame game = fixture.Game;
		AccessRules access = new(game.Model);
		LiftedMethod lifted = new ProofSamplesWithHandlers(game, new ProofSamples(game)).Shared().Lift(new TermFactory(EngineLimits.Default));
		BodyPlan plan = new BodyPlanner(game.Model, access, fixture.Summaries).Plan(PassedExceptions.Apply(lifted));
		HandlerPlan handlers = plan.Handlers!;
		int[] passing = [.. plan.Blocks.Where(b => b.Block.Exit.Kind is BlockExitKind.Rethrow).Select(b => b.Block.Index)];
		ImmutableArray<ImmutableArray<IlPart>> places = [.. handlers.Places.Select((p, i) => passing.Contains(i) ? [] : p)];
		BodyPlan unplaced = plan with { Handlers = handlers with { Places = places } };
		IlWriter writer = new(game.Model, access);

		GeneratedBody placed = writer.Write(plan);
		StubException? reason = null;
		try
		{
			writer.Write(unplaced);
		}
		catch (StubException exception)
		{
			reason = exception;
		}

		using (Assert.Multiple())
		{
			await Assert.That(passing.Length).IsGreaterThan(0);
			await Assert.That(placed.Body.ExceptionHandlers.Count).IsGreaterThan(0);
			await Assert.That(reason?.Reason).IsEqualTo(StubReason.ExceptionHandler);
			await Assert.That(reason?.Detail).IsEqualTo(UnplacedRethrowException.Text);
		}
	}
}
