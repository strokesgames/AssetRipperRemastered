using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Evaluates the methods that the witness names in place of their calls.
/// </summary>
/// <remarks>
/// The witness only says where to do that. What the method does comes from the exported body for the accessor of an auto-property, and
/// from the machine code of the method for everything else. A claim about a method of which that is not known changes nothing: the call
/// stays a call, and the machine code of the caller does not have it.
/// </remarks>
internal sealed class WitnessedExpansion : IIlExpansion
{
	private readonly IlContext context;
	private readonly IlPaths paths;
	private readonly ICalleeSummaries summaries;
	private readonly IReadOnlySet<int> calls;
	private readonly IReadOnlySet<ManagedMethod> machineCalls;
	private readonly AccessorExpansion accessors;

	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="paths">The path.</param>
	/// <param name="summaries">What methods do.</param>
	/// <param name="calls">The indices of the calls to replace.</param>
	/// <param name="machineCalls">The methods that the machine code calls.</param>
	public WitnessedExpansion(IlContext context, IlPaths paths, ICalleeSummaries summaries, IReadOnlySet<int> calls, IReadOnlySet<ManagedMethod> machineCalls)
	{
		this.machineCalls = machineCalls;
		this.context = context;
		this.paths = paths;
		this.summaries = summaries;
		this.calls = calls;
		accessors = new AccessorExpansion(context);
	}

	/// <inheritdoc/>
	public IlExit? Evaluate(IlState caller, int index, ManagedMethod method, ImmutableArray<Term> arguments, Func<IlState, IlExit> evaluate)
	{
		if (!calls.Contains(index))
		{
			return null;
		}
		if (accessors.Evaluate(caller, index, method, arguments, evaluate) is { } exit)
		{
			return exit;
		}
		if (summaries.FindMeaning(method) is not { } meaning)
		{
			return null;
		}
		CalleeReplay replay = new(summaries, machineCalls, context.Terms, context.Recorder, paths.Conditions, paths.Decide);
		// The instruction has initialized the class of the method, unless Unity does that before all other code.
		BlockExitKind ending = replay.Run(meaning, arguments, t => t == method.Owner && EmissionRules.GetInitializedClass(caller.Method, method) is null, out Term? value)
			?? throw IlEvaluationException.Unknown($"the code of {method} at this place");
		return new IlExit(ending is BlockExitKind.Throw ? IlExitKind.Throw : IlExitKind.Return, value, index);
	}

	/// <inheritdoc/>
	public Term CreateVariable(ManagedType type)
	{
		return accessors.CreateVariable(type);
	}
}
