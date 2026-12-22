using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Recognizes the branches that are not in the source: guards around the work of the runtime, and checks that throw.
/// </summary>
/// <remarks>
/// Such a branch has only one way on which the method goes on. Everything else is a branch of the method itself, for which there is
/// no support yet.
/// </remarks>
internal sealed class IdiomPass
{
	/// <summary>
	/// The number of bits of the variable that says whether a method has loaded its metadata, which is a <c>bool</c>.
	/// </summary>
	private const int MetadataFlagWidth = 8;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly EffectRecorder recorder;
	private readonly ThrowBlocks throwBlocks;
	private int count;

	public IdiomPass(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder)
	{
		this.services = services;
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
		this.recorder = recorder;
		throwBlocks = new ThrowBlocks(services, graph);
	}

	/// <summary>
	/// Finds out where the method goes on after a branch.
	/// </summary>
	/// <param name="state">The state at the branch.</param>
	/// <param name="branch">The branch.</param>
	/// <returns>The address of the next block, and the state there.</returns>
	/// <exception cref="StubException">It is a branch of the method itself, or a guard that does something unexpected.</exception>
	public (ulong Address, NativeState State) Resolve(NativeState state, in Instruction branch)
	{
		if (++count > terms.Limits.Guards)
		{
			throw new StubException(StubReason.PassLimit);
		}
		if (branch.ConditionCode is ConditionCode.None || branch.Op0Kind is not OpKind.NearBranch64)
		{
			throw new StubException(StubReason.UnsupportedInstruction, branch.Mnemonic.ToString());
		}
		Term condition = X86Conditions.Get(terms, state.Flags, branch.ConditionCode);
		ulong whenTrue = branch.NearBranchTarget;
		ulong whenFalse = branch.NextIP;
		if (TryDecide(condition, out bool isTrue))
		{
			return (isTrue ? whenTrue : whenFalse, state);
		}
		if (throwBlocks.Find(whenTrue) is { } helper)
		{
			AddCheck((long)branch.IP, helper.Role, condition);
			return (whenFalse, state);
		}
		if (throwBlocks.Find(whenFalse) is { } otherHelper)
		{
			AddCheck((long)branch.IP, otherHelper.Role, terms.Not(condition));
			return (whenTrue, state);
		}
		if (ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && tested is { Kind: TermKind.Runtime, Tag: RuntimeValue value })
		{
			(ulong whenZero, ulong whenSet) = isZeroIfTrue ? (whenTrue, whenFalse) : (whenFalse, whenTrue);
			switch (value)
			{
				case { Kind: RuntimeValueKind.GlobalVariable, Subject: ulong flag } when tested.Width == MetadataFlagWidth:
					return (whenSet, RuntimeRegion.LoadMetadata(services, terms, graph, memory, recorder, flag).Run(state, whenZero, whenSet));
				case { Kind: RuntimeValueKind.ConstructorFinished, Subject: ManagedType type }:
					return (whenSet, RuntimeRegion.InitializeClass(services, terms, graph, memory, recorder, type).Run(state, whenZero, whenSet));
			}
		}
		throw Refuse(branch, condition);
	}

	/// <summary>
	/// Decides a condition from what the method has already checked.
	/// </summary>
	private bool TryDecide(Term condition, out bool isTrue)
	{
		if (condition.IsConstant)
		{
			isTrue = !condition.IsZero;
			return true;
		}
		if (recorder.RefutedConditions.Contains(condition))
		{
			isTrue = false;
			return true;
		}
		if (ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && recorder.KnownNonNull.Contains(tested))
		{
			isTrue = !isZeroIfTrue;
			return true;
		}
		isTrue = true;
		return recorder.RefutedConditions.Contains(terms.Not(condition));
	}

	/// <summary>
	/// Records a check that throws if a condition holds.
	/// </summary>
	private void AddCheck(long origin, HelperRole role, Term condition)
	{
		ValueRules.CheckExpressible(condition);
		switch (role)
		{
			case HelperRole.ThrowNullReference when ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && isZeroIfTrue && tested.IsReference:
				recorder.CheckNotNull(origin, tested);
				break;
			case HelperRole.ThrowDivideByZero:
				recorder.ThrowIf(origin, condition, RuntimeException.DivideByZero);
				break;
			case HelperRole.ThrowOverflow:
				recorder.ThrowIf(origin, condition, RuntimeException.Overflow);
				break;
			case HelperRole.ThrowIndexOutOfRange or HelperRole.ThrowArrayTypeMismatch:
				throw new StubException(StubReason.ArrayAccess);
			case HelperRole.ThrowInvalidCast:
				throw new StubException(StubReason.TypeTest);
			default:
				throw new StubException(StubReason.Throw, "conditional throw");
		}
	}

	private StubException Refuse(in Instruction branch, Term condition)
	{
		string? detail = null;
		if (condition.Contains(TermContents.RuntimeValue))
		{
			StubException exception = ValueRules.FindRuntimeValue(condition).ToException();
			if (exception.Reason is not StubReason.NotExpressible)
			{
				return exception;
			}
			detail = exception.Detail;
		}
		bool isBackward = graph.TryGetInnerTarget(branch, out ulong target) && target <= branch.IP;
		return new StubException(isBackward ? StubReason.Loop : StubReason.ControlFlow, detail);
	}
}
