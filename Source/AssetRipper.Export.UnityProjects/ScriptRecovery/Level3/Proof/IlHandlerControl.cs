using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using AsmResolver.PE.DotNet.Cil;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Moves control into and out of <c>try</c> blocks and handlers.
/// </summary>
/// <remarks>
/// The order is that of IL2CPP, where an exception goes from the inside to the outside and runs each <c>finally</c> block when it gets there.
/// The original runtime first looks for a <c>catch</c>, which only makes a difference to filters.
/// </remarks>
internal sealed class IlHandlerControl
{
	private readonly IlContext context;
	private readonly IIlDecisions decisions;
	private IlExceptionWay? last;

	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="decisions">Decides whether an exception has a type.</param>
	public IlHandlerControl(IlContext context, IIlDecisions decisions)
	{
		this.context = context;
		this.decisions = decisions;
	}

	/// <summary>
	/// What happens if the next instruction throws, or null if the exception leaves the method.
	/// </summary>
	public ExceptionWay? GetWay(IlState state)
	{
		return CreateWay(state, state.Code.Regions.GetPlace(state.Next));
	}

	/// <summary>
	/// Lets an exception arrive at a block. The first handler that wants it runs, and if there is none, it goes on.
	/// </summary>
	/// <param name="state">The state, whose handlers are those around the block.</param>
	/// <param name="region">The number of the block.</param>
	/// <param name="exception">The exception.</param>
	/// <returns>The end of the way if the exception goes on, or null if control is in a handler now.</returns>
	public IlExit? Dispatch(IlState state, int region, Term exception)
	{
		state.ClearStack();
		ImmutableArray<IlClause> clauses = state.Code.Regions.All[region].Clauses;
		for (int i = 0; i < clauses.Length; i++)
		{
			IlClause clause = clauses[i];
			if (clause.Kind is IlClauseKind.Catch)
			{
				ManagedType type = context.Members.GetType(clause.Type!, state.Method);
				context.Trace.Members.Add(new IlMemberUse(state.Method, clause.Start, CilCode.Isinst, type, null));
				if (!context.Model.IsAssignable(type, context.Model.ExceptionType) && type != context.Model.ObjectType)
				{
					throw IlEvaluationException.Invalid($"a handler for {type}");
				}
				if (!decisions.Decide(CaughtException.IsInstance(context.Terms, context.Model, exception, type)))
				{
					continue;
				}
				state.Push(new IlValue(exception, IlStackKind.Reference, type));
			}
			state.Handlers.Add(new OpenHandler(region, i, exception));
			state.Next = clause.Start;
			return null;
		}
		return PassOn(state, state.Code.Regions.GetOuterPlace(region), exception, state.Code.Regions.GetDispatch(region));
	}

	/// <summary>
	/// <c>leave</c>: runs the <c>finally</c> blocks on the way, and then goes on at the target.
	/// </summary>
	public void Leave(IlState state, int index)
	{
		state.ClearStack();
		Leave(state, state.Code.Regions.GetPlace(index), state.Code.GetTargets(index)[0]);
	}

	/// <summary>
	/// <c>endfinally</c>: goes on with what the block has interrupted.
	/// </summary>
	public IlExit? EndFinally(IlState state, int index)
	{
		IlRegions regions = state.Code.Regions;
		if (state.StackDepth > 0 || regions.GetPlace(index) is not [.., { IsBlock: false } part] || regions.GetClause(part).Kind is IlClauseKind.Catch)
		{
			throw IlEvaluationException.Invalid("endfinally at the wrong place");
		}
		OpenHandler handler = Close(state, part);
		if (handler.Exception is { } exception)
		{
			return PassOn(state, regions.GetOuterPlace(part.Region), exception, index);
		}
		Leave(state, regions.GetOuterPlace(part.Region), handler.Target);
		return null;
	}

	/// <summary>
	/// <c>rethrow</c>: passes on the exception of the innermost <c>catch</c>.
	/// </summary>
	public IlExit Rethrow(IlState state, int index)
	{
		ImmutableArray<IlPart> place = state.Code.Regions.GetPlace(index);
		int handler = place.Length - 1;
		while (handler >= 0 && place[handler].IsBlock)
		{
			handler--;
		}
		if (handler < 0 || state.Code.Regions.GetClause(place[handler]).Kind is not IlClauseKind.Catch)
		{
			throw IlEvaluationException.Invalid("rethrow outside of a catch block");
		}
		return PassOn(state, place, state.Handlers[^1].Exception ?? throw IlEvaluationException.Undefined("the exception that goes on is not known"), index);
	}

	private IlExit PassOn(IlState state, ImmutableArray<IlPart> place, Term exception, int index)
	{
		return new IlExit(IlExitKind.Rethrow, exception, index) { Way = CreateWay(state, place) };
	}

	private static void Leave(IlState state, ImmutableArray<IlPart> place, int target)
	{
		IlRegions regions = state.Code.Regions;
		int common = IlRegions.GetCommonLength(place, regions.GetPlace(target));
		for (int i = place.Length - 1; i >= common; i--)
		{
			IlPart part = place[i];
			if (!part.IsBlock)
			{
				Close(state, part);
			}
			else if (regions.All[part.Region].Clauses is [{ Kind: IlClauseKind.Finally } clause])
			{
				state.Handlers.Add(new OpenHandler(part.Region, 0, null, target));
				state.Next = clause.Start;
				return;
			}
		}
		state.Next = target;
	}

	/// <summary>
	/// Ends a handler, which must be the last one that has started.
	/// </summary>
	private static OpenHandler Close(IlState state, IlPart part)
	{
		OpenHandler? handler = state.Handlers.LastOrDefault();
		if (handler is null || handler.Region != part.Region || handler.Clause != part.Clause)
		{
			throw IlEvaluationException.Invalid("the end of a handler that does not run");
		}
		state.Handlers.RemoveAt(state.Handlers.Count - 1);
		return handler;
	}

	/// <summary>
	/// What an exception finds if it is thrown at a place.
	/// </summary>
	private IlExceptionWay? CreateWay(IlState state, ImmutableArray<IlPart> place)
	{
		int block = place.Length - 1;
		while (block >= 0 && !place[block].IsBlock)
		{
			block--;
		}
		if (block < 0)
		{
			return null;
		}
		IlExceptionWay way = new(state.Code.Regions.GetDispatch(place[block].Region),
			[.. state.Locals.Select(l => l.Value)],
			[.. state.Arguments.Select(a => a.Value)],
			[.. state.Handlers.Take(place.Take(block).Count(p => !p.IsBlock))]);
		// Most instructions change nothing, and then many effects have the same way.
		return last = ExceptionWay.AreSame(last, way) ? last! : way;
	}
}
