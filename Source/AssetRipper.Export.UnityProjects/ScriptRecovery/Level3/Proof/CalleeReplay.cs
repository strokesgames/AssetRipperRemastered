using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Does what the machine code of a called method does, in place of its call.
/// </summary>
/// <remarks>
/// <para>
/// A call means the code of the callee with the arguments in place of its parameters, whoever makes the call. So it is always right to
/// replace the one by the other. If the native compiler has done the same in the caller, both sides have the same effects then.
/// </para>
/// <para>
/// The lifter may have left out effects of the callee because of facts on entry to its blocks. They are shown here for each block, as
/// for the blocks of the caller.
/// </para>
/// </remarks>
internal sealed class CalleeReplay
{
	private const int MaximumBlocks = 200;
	private readonly EffectRecorder recorder;
	private readonly TermFactory terms;
	private readonly PathConditions conditions;
	private readonly Func<Term, bool> decide;

	/// <summary>
	/// Prepares a replay at the place where a recorder is.
	/// </summary>
	/// <param name="terms">The factory of the caller.</param>
	/// <param name="recorder">What the caller has done so far.</param>
	/// <param name="conditions">What is known on the path of the caller.</param>
	/// <param name="decide">Chooses the way at a branch of the callee.</param>
	public CalleeReplay(TermFactory terms, EffectRecorder recorder, PathConditions conditions, Func<Term, bool> decide)
	{
		this.terms = terms;
		this.recorder = recorder;
		this.conditions = conditions;
		this.decide = decide;
	}

	/// <summary>
	/// Records everything that a method does.
	/// </summary>
	/// <param name="callee">The method.</param>
	/// <param name="arguments">The IL arguments.</param>
	/// <param name="isInitialized">Whether the static constructor of a class has run, although the recorder does not know it.</param>
	/// <param name="value">The return value or the exception, or null for a method that returns nothing.</param>
	/// <returns>How the method ends, or null if its code cannot be used here. Some of its effects may have been recorded then.</returns>
	/// <exception cref="StubException">A limit is exceeded.</exception>
	public BlockExitKind? Run(CalleeMeaning callee, ImmutableArray<Term> arguments, Predicate<ManagedType> isInitialized, out Term? value)
	{
		value = null;
		LiftedMethod method = callee.Method;
		if (!method.Variables.IsEmpty)
		{
			return null;
		}
		LiftedBlock block = method.Blocks[0];
		ImmutableArray<Term> parameters = [];
		for (int count = 0; count < MaximumBlocks; count++)
		{
			TermTransfer transfer = new(terms);
			for (int i = 0; i < arguments.Length; i++)
			{
				transfer.Set(callee.Arguments[i], arguments[i]);
			}
			for (int i = 0; i < parameters.Length; i++)
			{
				transfer.Set(block.Parameters[i], parameters[i]);
			}
			SetMemory(transfer, callee, block, 0);
			if (!FactsHold(block, transfer, isInitialized))
			{
				return null;
			}
			RepeatEffects(callee, block, transfer);
			BlockExit exit = block.Exit;
			if (ChooseEdge(exit, transfer) is not { } edge)
			{
				value = exit.Value is null ? null : transfer.Get(exit.Value);
				return exit.Kind;
			}
			parameters = [.. edge.Arguments.Select(transfer.Get)];
			block = method.Blocks[edge.Target];
		}
		throw new StubException(StubReason.WorkLimit);
	}

	private void RepeatEffects(CalleeMeaning callee, LiftedBlock block, TermTransfer transfer)
	{
		for (int i = 0; i < block.Effects.Length; i++)
		{
			Effect effect = block.Effects[i];
			Term? result = EffectRepetition.Repeat(recorder, effect, [.. effect.Arguments.Select(transfer.Get)]);
			if (effect.Result is not null)
			{
				transfer.Set(effect.Result, result!);
			}
			SetMemory(transfer, callee, block, i + 1);
		}
	}

	private void SetMemory(TermTransfer transfer, CalleeMeaning callee, LiftedBlock block, int position)
	{
		if (callee.Memories[block.Index][position] is { } memory)
		{
			transfer.Set(memory, recorder.Memory);
		}
	}

	private bool FactsHold(LiftedBlock block, TermTransfer transfer, Predicate<ManagedType> isInitialized)
	{
		return block.KnownNonNull.Select(transfer.Get).All(r => recorder.KnownNonNull.Contains(r) || conditions.IsNotNull(r))
			&& block.KnownConditions.Select(transfer.Get).All(c => recorder.RefutedConditions.Contains(terms.Not(c)) || conditions.Apply(c) == terms.True)
			&& block.InitializedClasses.All(t => recorder.InitializedClasses.Contains(t) || isInitialized(t));
	}

	private BlockEdge? ChooseEdge(BlockExit exit, TermTransfer transfer)
	{
		switch (exit.Kind)
		{
			case BlockExitKind.Jump:
				return exit.Edges[0];
			case BlockExitKind.Branch:
				return exit.Edges[decide(transfer.Get(exit.Value!)) ? 0 : 1];
			case BlockExitKind.Switch:
				Term index = transfer.Get(exit.Value!);
				for (int i = 0; i < exit.Edges.Length - 1; i++)
				{
					if (decide(terms.Equal(index, terms.Constant((UInt128)i, index.Width))))
					{
						return exit.Edges[i];
					}
				}
				return exit.Edges[^1];
			default:
				return null;
		}
	}
}
