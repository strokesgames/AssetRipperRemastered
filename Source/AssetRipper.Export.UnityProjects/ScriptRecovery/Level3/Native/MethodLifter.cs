using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Lifts x86-64 methods. It keeps nothing between two methods, so any number of threads can use it.
/// </summary>
internal sealed class MethodLifter : IMethodLifter
{
	private readonly LifterServices services;
	private readonly ImmutableArray<WriteBarrierCode> writeBarriers;

	public MethodLifter(LifterServices services)
	{
		this.services = services;
		writeBarriers = WriteBarrierCode.FindAll(services);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// After some guards the compiler makes two copies of the rest of a method, one for each way. Then every combination of ways is
	/// lifted on its own, and all of them must mean the same.
	/// </remarks>
	public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
	{
		ValueRules.CheckSupported(method.ReturnType);
		ControlFlowGraph graph = new(code, terms.Limits, services.IsFunction, services.NeverReturns);
		LiftedBlock? result = null;
		int passes = 0;
		Stack<ImmutableArray<bool>> pending = new([[]]);
		while (pending.TryPop(out ImmutableArray<bool> decisions))
		{
			if (++passes > terms.Limits.Passes)
			{
				throw new StubException(StubReason.PassLimit);
			}
			NativeEvaluator evaluator = new(services, writeBarriers, terms, method, graph, decisions);
			LiftedBlock block = evaluator.Run();
			result ??= block;
			if (!AreSame(result, block))
			{
				throw new StubException(StubReason.ControlFlow, "the ways after a guard differ");
			}
			// The guards after the given ones were skipped, so each of them is still to be entered.
			for (int i = decisions.Length; i < evaluator.SplitCount; i++)
			{
				pending.Push([.. decisions, .. Enumerable.Repeat(false, i - decisions.Length), true]);
			}
		}
		return new LiftedMethod(method, terms, [], [result!]);
	}

	private static bool AreSame(LiftedBlock a, LiftedBlock b)
	{
		return a.Exit.Kind == b.Exit.Kind && a.Exit.Value == b.Exit.Value
			&& a.Effects.Length == b.Effects.Length && a.Effects.Zip(b.Effects, (x, y) => x.IsSameAs(y)).All(s => s);
	}
}
