using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// A body that runs along one path and can stop after some rounds of its loops.
/// </summary>
internal sealed class BodyRun
{
	private readonly IlEvaluator evaluator;
	private readonly IlState state;
	private readonly HashSet<int> loopStarts = [];
	private int rounds;

	/// <summary>
	/// What the body has done so far.
	/// </summary>
	public EffectRecorder Recorder { get; }

	/// <summary>
	/// The calls that were replaced by code.
	/// </summary>
	public CallExpansion Expansion { get; }

	/// <summary>
	/// How the body has ended, or null if it still runs.
	/// </summary>
	public IlExit? Exit { get; private set; }

	/// <param name="recorder">Where the effects go.</param>
	/// <param name="expansion">Replaces calls by code.</param>
	/// <param name="evaluator">The evaluator for the path.</param>
	/// <param name="state">The start of the body.</param>
	public BodyRun(EffectRecorder recorder, CallExpansion expansion, IlEvaluator evaluator, IlState state)
	{
		Recorder = recorder;
		Expansion = expansion;
		this.evaluator = evaluator;
		this.state = state;
		for (int i = 0; i < state.Code.Instructions.Length; i++)
		{
			// Every loop has at least one jump backwards.
			loopStarts.UnionWith(state.Code.GetTargets(i).Where(t => t <= i));
		}
	}

	/// <summary>
	/// Runs until the body ends or has come to the start of a loop a number of times, counted from the start of the body.
	/// </summary>
	public void Continue(int maximumRounds)
	{
		while (Exit is null && rounds < maximumRounds)
		{
			IlExit exit = evaluator.Run(state, loopStarts);
			if (exit.Kind is IlExitKind.CutPoint)
			{
				if (state.StackDepth > 0)
				{
					// Compilers never do that, and the stack would grow in every round.
					throw IlEvaluationException.Unknown("a loop that starts with values on the stack");
				}
				rounds++;
			}
			else
			{
				Exit = exit;
			}
		}
	}
}
