using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the lambda expressions that need no variables of their method.
/// </summary>
/// <remarks>
/// A C# compiler creates only one delegate for such an expression and keeps it in a static field. So the code has a branch: if the field is
/// empty, it creates the delegate and stores it, and then both ways meet with the delegate in their hands. Here the two ways become one
/// step again, because IL has the branch inside of an expression.
/// </remarks>
internal static class CachedLambdas
{
	/// <summary>
	/// Replaces the branches.
	/// </summary>
	/// <param name="access">Which fields belong to lambda expressions of the method.</param>
	/// <param name="method">The method.</param>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod Apply(IAccessRules access, LiftedMethod method)
	{
		for (int i = 0; i < method.Blocks.Length; i++)
		{
			if (Replace(access, method, method.Blocks[i]) is { } block)
			{
				method = new LiftedMethod(method.Method, method.Terms, method.Variables, UnusedBlocks.Clear(method.Blocks.SetItem(i, block)), method.Types);
			}
		}
		return method;
	}

	private static LiftedBlock? Replace(IAccessRules access, LiftedMethod method, LiftedBlock block)
	{
		if (block.Exit is not { Kind: BlockExitKind.Branch, Value: { } condition, Edges: [BlockEdge first, BlockEdge second] })
		{
			return null;
		}
		bool isInverted = condition.Kind is TermKind.Not;
		if ((isInverted ? condition.Arguments[0] : condition) is not { Kind: TermKind.Equal, Arguments: [Term a, Term b] } || (a.IsZero ? b : b.IsZero ? a : null) is not { Kind: TermKind.Load } cached)
		{
			return null;
		}
		if (cached.Arguments[1] is not { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: true } field } cache || !access.IsLambdaCache(method.Method, field))
		{
			return null;
		}
		(BlockEdge create, BlockEdge skip) = isInverted ? (second, first) : (first, second);
		LiftedBlock creation = method.Blocks[create.Target];
		if (method.Blocks.Sum(p => p.Exit.Edges.Count(e => e.Target == creation.Index)) != 1
			|| creation.Exit is not { Kind: BlockExitKind.Jump, Edges: [BlockEdge next] }
			|| next.Target != skip.Target
			|| creation.Effects is not [{ Kind: EffectKind.Allocate, Type: { } type, Result: { } created }, Effect construct, Effect store]
			|| construct is not { Kind: EffectKind.Call, Method.IsInstanceConstructor: true, Arguments: [Term constructed, { Kind: TermKind.Load } target, { Kind: TermKind.MethodHandle, Tag: ManagedMethod lambda } handle] }
			|| constructed != created
			|| store is not { Kind: EffectKind.Store, Arguments: [Term stored, Term value] } || stored != cache || value != created
			|| target.Arguments[1] is not { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: true } holder } instance
			|| holder.Owner != field.Owner || lambda.Owner != field.Owner || !access.IsLambdaCache(method.Method, holder))
		{
			return null;
		}
		EffectRecorder recorder = new(method.Terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		foreach (Effect effect in block.Effects)
		{
			EffectRepetition.Repeat(recorder, effect, effect.Arguments);
		}
		Term result = recorder.CacheLambda(construct.Origin, type, cache, instance, handle);
		Dictionary<Term, Term> parameters = creation.Parameters.Zip(create.Arguments).ToDictionary(p => p.First, p => p.Second);
		ImmutableArray<Term>.Builder arguments = ImmutableArray.CreateBuilder<Term>(next.Arguments.Length);
		for (int i = 0; i < next.Arguments.Length; i++)
		{
			if (next.Arguments[i] == created && skip.Arguments[i] == cached)
			{
				arguments.Add(result);
			}
			else if (method.Terms.Substitute(next.Arguments[i], parameters) == skip.Arguments[i])
			{
				arguments.Add(skip.Arguments[i]);
			}
			else
			{
				return null;
			}
		}
		BlockEdge? handler = creation.Handler is { } edge ? edge with { Arguments = [.. edge.Arguments.Select(a => method.Terms.Substitute(a, parameters))] } : null;
		if (block.CanThrow && !AreSame(handler, block.Handler))
		{
			// Only one of the two is in a try block.
			return null;
		}
		BlockExit exit = BlockExit.Jump(new BlockEdge(next.Target, arguments.MoveToImmutable()));
		return new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, [.. recorder.Effects], exit, block.KnownConditions)
		{
			Exception = block.Exception,
			Handler = handler,
		};
	}

	private static bool AreSame(BlockEdge? a, BlockEdge? b)
	{
		return ReferenceEquals(a, b) || (a is not null && b is not null && a.Target == b.Target && a.Arguments.SequenceEqual(b.Arguments));
	}
}
