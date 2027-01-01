using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Does what one or more blocks do one after the other, as if they were a single block.
/// </summary>
/// <remarks>
/// The numbers of results and memories depend on what came before, so every value is translated into the new block.
/// </remarks>
internal sealed class BlockReplay
{
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;
	private TermSubstitution values;

	/// <summary>
	/// The effects so far.
	/// </summary>
	public ImmutableArray<Effect> Effects => [.. recorder.Effects];

	/// <summary>
	/// The memory at this point.
	/// </summary>
	public Term Memory => recorder.Memory;

	/// <summary>
	/// Starts a block.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="index">The number of the new block.</param>
	/// <param name="start">What is known at its start, in terms of the new block.</param>
	/// <param name="hasHandler">Whether its exceptions go to a handler.</param>
	public BlockReplay(TermFactory terms, int index, (ImmutableArray<Term> NonNull, ImmutableArray<ManagedType> Classes, ImmutableArray<Term> Conditions) start, bool hasHandler)
	{
		this.terms = terms;
		values = new TermSubstitution(terms);
		recorder = new EffectRecorder(terms, index, start.NonNull, start.Classes, start.Conditions);
		recorder.HasHandler = hasHandler;
	}

	/// <summary>
	/// A value of the last block, in terms of the new one.
	/// </summary>
	public Term Resolve(Term term)
	{
		return values.Apply(term);
	}

	/// <summary>
	/// Does the effects of a block.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="arguments">The values of its parameters in terms of the new block.</param>
	/// <param name="tested">
	/// An object that is not null in the block but can be here, or null. A check of its type passes for null, as every cast in the source
	/// does.
	/// </param>
	/// <param name="exception">The exception if a handler starts with the block, otherwise null.</param>
	/// <returns>Whether that is possible.</returns>
	public bool TryAppend(LiftedBlock block, ImmutableArray<Term> arguments, Term? tested, Term? exception = null)
	{
		values = new TermSubstitution(terms);
		if (block.Exception is not null && exception is not null)
		{
			values.Set(block.Exception, exception);
		}
		for (int i = 0; i < arguments.Length; i++)
		{
			values.Set(block.Parameters[i], arguments[i]);
		}
		EffectRecorder original = EffectRecorder.Start(terms, block);
		values.Set(original.Memory, recorder.Memory);
		foreach (Effect effect in block.Effects)
		{
			ImmutableArray<Term> resolved = [.. effect.Arguments.Select(Resolve)];
			if (tested is not null && effect.Kind is EffectKind.ThrowIf && TermSearch.Mentions(resolved[0], tested))
			{
				if (resolved[0] is not { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance or TermKind.FitsArray } isRight] } || isRight.Arguments[0] != tested)
				{
					return false;
				}
				resolved = [ConditionFacts.GetMismatch(terms, tested, isRight, false)];
			}
			Term? result = EffectRepetition.Repeat(original, effect, effect.Arguments);
			Term? here = EffectRepetition.Repeat(recorder, effect, resolved);
			if (result is not null && here is not null)
			{
				SetValue(result, here);
			}
			if (original.Memory.Kind is TermKind.Memory)
			{
				values.Set(original.Memory, recorder.Memory);
			}
		}
		return true;
	}

	/// <summary>
	/// The end of the last block, in terms of the new one.
	/// </summary>
	public BlockExit Resolve(BlockExit exit)
	{
		ImmutableArray<BlockEdge> edges = [.. exit.Edges.Select(e => e with { Arguments = [.. e.Arguments.Select(Resolve)] })];
		return exit.HasNoSource ? BlockExit.Throw(Resolve(exit.Value!), true) : Create(exit.Kind, exit.Value is null ? null : Resolve(exit.Value), edges);
	}

	/// <summary>
	/// Creates the end of a block from its parts.
	/// </summary>
	public static BlockExit Create(BlockExitKind kind, Term? value, ImmutableArray<BlockEdge> edges)
	{
		return kind switch
		{
			BlockExitKind.Return => BlockExit.Return(value),
			BlockExitKind.Throw => BlockExit.Throw(value!),
			BlockExitKind.Rethrow => BlockExit.Rethrow(value),
			BlockExitKind.Jump => BlockExit.Jump(edges[0]),
			BlockExitKind.Branch => BlockExit.Branch(value!, edges[0], edges[1]),
			_ => BlockExit.Switch(value!, edges[..^1], edges[^1]),
		};
	}

	private void SetValue(Term original, Term value)
	{
		if (original.Kind is TermKind.ZeroExtend)
		{
			// The result of type bool is a single bit inside an extension, and conditions use the bit.
			original = original.Arguments[0];
			value = terms.Truncate(value, original.Width);
		}
		values.Set(original, value);
	}

}
