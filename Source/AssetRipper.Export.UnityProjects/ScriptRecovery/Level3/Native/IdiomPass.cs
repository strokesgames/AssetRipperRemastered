using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Recognizes the branches that are not in the source: guards around the work of the runtime, and checks that throw.
/// </summary>
/// <remarks>
/// Such a branch has only one way on which the method goes on. Everything else is a branch of the method itself.
/// </remarks>
internal sealed class IdiomPass
{
	/// <summary>
	/// The number of bits of the variable that says whether a method has loaded its metadata, which is a <c>bool</c>.
	/// </summary>
	private const int MetadataFlagWidth = 8;
	private const int PointerWidth = 64;

	private readonly LiftingContext context;
	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly EffectRecorder recorder;
	private readonly ThrowBlocks throwBlocks;
	private readonly IReadOnlySet<Term> zeros;
	private readonly List<Term> decided = [];
	private int count;

	/// <summary>
	/// The conditions and references about which something was known that decided how the block goes on. Nothing else in the block shows
	/// that it needs them.
	/// </summary>
	public IReadOnlyList<Term> Decided => decided;

	/// <summary>
	/// Whether other blocks lead to the block, which can have done something that it does not know.
	/// </summary>
	public bool IsBehindOthers { get; init; }

	/// <summary>
	/// Prepares a block.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="memory">The memory of the block.</param>
	/// <param name="recorder">The effects of the block.</param>
	/// <param name="zeros">The values that are zero when the block starts.</param>
	public IdiomPass(LiftingContext context, ManagedMemory memory, EffectRecorder recorder, IReadOnlySet<Term> zeros)
		: this(context, context.Graph, memory, recorder, zeros)
	{
	}

	/// <summary>
	/// Prepares code of the method that is somewhere else.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="graph">The code.</param>
	/// <param name="memory">The memory of the block that runs it.</param>
	/// <param name="recorder">The effects of that block.</param>
	/// <param name="zeros">The values that are zero when the code starts.</param>
	public IdiomPass(LiftingContext context, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, IReadOnlySet<Term> zeros)
	{
		this.zeros = zeros;
		this.context = context;
		services = context.Services;
		terms = context.Terms;
		this.graph = graph;
		this.memory = memory;
		this.recorder = recorder;
		throwBlocks = graph == context.Graph ? context.ThrowBlocks : new ThrowBlocks(services, graph);
	}

	/// <summary>
	/// Finds out where the method goes on after a branch.
	/// </summary>
	/// <param name="state">The state at the branch.</param>
	/// <param name="branch">The branch.</param>
	/// <exception cref="StubException">The condition is not understood, or it is a guard that does something unexpected.</exception>
	public BranchResolution Resolve(NativeState state, NativeInstruction branch)
	{
		if (++count > terms.Limits.Guards)
		{
			throw new StubException(StubReason.PassLimit);
		}
		Term condition = branch.GetCondition(terms, state) ?? throw new StubException(StubReason.UnsupportedInstruction, branch.Name);
		Term original = condition;
		condition = KnownZeros.Simplify(terms, zeros, condition);
		if (condition != original)
		{
			decided.Add(original);
		}
		ulong whenTrue = branch.NearBranchTarget;
		ulong whenFalse = branch.NextIP;
		if (whenTrue == whenFalse)
		{
			return BranchResolution.Continue(whenTrue, state);
		}
		if (TryDecide(condition, out bool isTrue))
		{
			decided.Add(condition);
			state.Simplify(SimplifyCast);
			return BranchResolution.Continue(isTrue ? whenTrue : whenFalse, state);
		}
		if (InterfaceLookup.IsStart(condition))
		{
			return Choose(branch.IP, new InterfaceLookup(services, terms, graph, memory).Run(state, branch));
		}
		if (ClassStructures.IsTooShallow(condition.Kind is TermKind.Not ? condition.Arguments[0] : condition, out _, out _))
		{
			// This is only the first half of a type test.
			BranchResolution whole = TypeTestRegion.TryRun(services, terms, graph, memory, recorder, throwBlocks, state, condition, whenTrue, whenFalse, (long)branch.IP)
				?? throw new StubException(StubReason.TypeTest, "comparison of the depths");
			decided.Add(condition);
			whole.First.State.Simplify(SimplifyCast);
			return whole;
		}
		if (throwBlocks.Find(whenTrue) is { Role: not HelperRole.Throw } helper)
		{
			AddCheck((long)branch.IP, helper.Role, condition);
			throwBlocks.Note(whenTrue, state, memory, terms);
			state.Simplify(SimplifyCast);
			return BranchResolution.Continue(whenFalse, state);
		}
		if (throwBlocks.Find(whenFalse) is { Role: not HelperRole.Throw } otherHelper)
		{
			AddCheck((long)branch.IP, otherHelper.Role, terms.Not(condition));
			throwBlocks.Note(whenFalse, state, memory, terms);
			state.Simplify(SimplifyCast);
			return BranchResolution.Continue(whenTrue, state);
		}
		if (ValueRules.TryGetFlagTest(condition, out Term? tested, out bool isZeroIfTrue) && tested is { Kind: TermKind.Runtime, Tag: RuntimeValue value })
		{
			(ulong whenZero, ulong whenSet) = isZeroIfTrue ? (whenTrue, whenFalse) : (whenFalse, whenTrue);
			switch (value)
			{
				case { Kind: RuntimeValueKind.BarrierNeeded, Subject: ulong flag }:
					WriteBarrierCopy barrier = new(services, terms, graph, memory, context.WriteBarriers.First(b => b.Flag == flag), IsBehindOthers ? [.. state.GetValues().Where(BlockParameter.IsFieldAddress).Distinct()] : []);
					BranchResolution behind = Enter(state, branch.IP, barrier, whenSet, whenZero);
					if (barrier.Marked is { } marked)
					{
						// Nothing that stays of the block needs the address.
						decided.Add(marked);
					}
					return behind;
				case { Kind: RuntimeValueKind.GlobalVariable, Subject: ulong flag } when tested.Width == MetadataFlagWidth:
					return Enter(state, branch.IP, new MetadataGuard(services, terms, graph, memory, flag), whenZero, whenSet);
				case { Kind: RuntimeValueKind.GlobalVariable, Subject: ulong variable } when tested.Width == PointerWidth && context.LibraryCalls.IsKnown(variable):
					return Enter(state, branch.IP, new LibraryFunctionLookup(context, graph, memory, variable, tested), whenZero, whenSet);
				case { Kind: RuntimeValueKind.GlobalVariable, Subject: ulong variable } when tested.Width == PointerWidth:
					return Enter(state, branch.IP, new EngineFunctionLookup(services, terms, graph, memory, variable, tested), whenZero, whenSet);
				case { Kind: RuntimeValueKind.ConstructorFinished, Subject: ManagedType type }:
					return Enter(state, branch.IP, new ClassInitialization(services, terms, graph, memory, recorder, type, (long)branch.IP), whenZero, whenSet);
				case { Kind: RuntimeValueKind.GenericContext, Subject: ManagedMethod method }:
					return Enter(state, branch.IP, new HandlePreparation(services, terms, graph, memory, HelperRole.PrepareMethod, terms.MethodHandle(method)), whenZero, whenSet);
			}
		}
		if (TryGetClassFlag(condition, out ManagedType? flagged, out bool isFlagSetIfTrue))
		{
			(ulong whenFlagSet, ulong whenFlagClear) = isFlagSetIfTrue ? (whenTrue, whenFalse) : (whenFalse, whenTrue);
			return Enter(state, branch.IP, new HandlePreparation(services, terms, graph, memory, HelperRole.PrepareClass, terms.TypeHandle(flagged)), whenFlagClear, whenFlagSet);
		}
		if (TypeTestRegion.TryRun(services, terms, graph, memory, recorder, throwBlocks, state, condition, whenTrue, whenFalse, (long)branch.IP) is { } test)
		{
			decided.Add(condition);
			test.First.State.Simplify(SimplifyCast);
			return test;
		}
		CheckExpressible(condition);
		return ComparisonPair.TryJoin(terms, graph, condition, whenTrue, whenFalse, state) ?? BranchResolution.Choose(condition, (whenTrue, state), (whenFalse, state));
	}

	/// <summary>
	/// Goes past code of the runtime.
	/// </summary>
	private BranchResolution Enter(NativeState state, ulong guard, RuntimeRegion region, ulong start, ulong end)
	{
		(ulong address, NativeState inner) = region.Run(state, start, end);
		region.Explain(state);
		if (address == end)
		{
			return BranchResolution.Continue(end, NativeState.Merge(state, inner));
		}
		// The two ways do not meet again, so the method must be followed once on each of them.
		if (context.Order.IsRepeated(guard))
		{
			// Each repetition could go another way, and nobody compares the states of the copies in between.
			throw new StubException(StubReason.Loop, "two copies of the code after a guard");
		}
		if (context.Decisions.IsEntered(guard))
		{
			return BranchResolution.Continue(address, inner);
		}
		region.Skip();
		return BranchResolution.Continue(end, state);
	}

	/// <summary>
	/// Goes on behind a search. If it ends in two places, the method must be followed once from each of them.
	/// </summary>
	private BranchResolution Choose(ulong guard, ImmutableArray<(ulong Address, NativeState State)> ways)
	{
		if (ways.Length == 1)
		{
			return BranchResolution.Continue(ways[0].Address, ways[0].State);
		}
		if (ways.Length > 2)
		{
			throw new StubException(StubReason.VirtualCall, "search for an interface with many ends");
		}
		if (context.Order.IsRepeated(guard))
		{
			throw new StubException(StubReason.Loop, "two copies of the code after a search for an interface");
		}
		(ulong address, NativeState state) = ways[context.Decisions.IsEntered(guard) ? 1 : 0];
		return BranchResolution.Continue(address, state);
	}

	/// <summary>
	/// The value that a conditional move certainly leaves, or the same value if nothing decides it.
	/// </summary>
	public Term Simplify(Term value)
	{
		return value.Kind is TermKind.IfThenElse && TryDecide(value.Arguments[0], out bool isTrue)
			? value.Arguments[isTrue ? 1 : 2]
			: SimplifyCast(value);
	}

	/// <summary>
	/// The object itself for "the object if it is an instance of the type, otherwise null", if the method has already cast it.
	/// </summary>
	private Term SimplifyCast(Term value)
	{
		return ConditionFacts.FindTested(value) is { } reference && recorder.IsRefuted(ConditionFacts.GetMismatch(terms, reference, value.Arguments[0], false)) ? reference : value;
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
		if (recorder.IsRefuted(condition))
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
		return recorder.IsRefuted(terms.Not(condition));
	}

	/// <summary>
	/// Recognizes the test of a flag in a class, which may be a bit in a byte with others.
	/// </summary>
	private bool TryGetClassFlag(Term condition, [NotNullWhen(true)] out ManagedType? type, out bool isSetIfTrue)
	{
		type = null;
		isSetIfTrue = false;
		if (!condition.Contains(TermContents.RuntimeValue) || ValueRules.FindRuntimeValue(condition) is not { Kind: RuntimeValueKind.ClassFlag, Subject: ManagedType subject } value)
		{
			return false;
		}
		Term flags = terms.Runtime(value, 8);
		Term whenClear = terms.Substitute(condition, new Dictionary<Term, Term> { [flags] = terms.Constant(UInt128.Zero, 8) });
		Term whenSet = terms.Substitute(condition, new Dictionary<Term, Term> { [flags] = terms.Constant(byte.MaxValue, 8) });
		if (!whenClear.IsConstant || !whenSet.IsConstant || whenClear.IsZero == whenSet.IsZero)
		{
			return false;
		}
		type = subject;
		isSetIfTrue = !whenSet.IsZero;
		return true;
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
			case HelperRole.ThrowNullReference when condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance } isInstance] }:
				// The result of a type test is null exactly if the object has another type.
				recorder.CheckNotNull(origin, terms.IfThenElse(isInstance, isInstance.Arguments[0], terms.Null()));
				break;
			case HelperRole.ThrowDivideByZero:
				recorder.ThrowIf(origin, condition, RuntimeException.DivideByZero);
				break;
			case HelperRole.ThrowOverflow:
				recorder.ThrowIf(origin, condition, RuntimeException.Overflow);
				break;
			case HelperRole.ThrowIndexOutOfRange:
				recorder.ThrowIf(origin, condition, RuntimeException.IndexOutOfRange);
				break;
			case HelperRole.ThrowInvalidCast when condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance, Tag: ManagedType type } isRight] }:
				recorder.CheckCast(origin, isRight.Arguments[0], type);
				break;
			case HelperRole.ThrowInvalidCast when condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsBoxed }] }:
				recorder.ThrowIf(origin, condition, RuntimeException.InvalidCast);
				break;
			case HelperRole.ThrowArrayTypeMismatch when condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.FitsArray } fits] }:
				recorder.CheckElement(origin, fits.Arguments[1], StaticTypes.Find(services.Model, fits.Arguments[1])?.ElementType ?? services.Model.ObjectType, fits.Arguments[0]);
				break;
			case HelperRole.ThrowArrayTypeMismatch:
				throw new StubException(StubReason.ArrayAccess);
			case HelperRole.ThrowInvalidCast:
				throw new StubException(StubReason.TypeTest);
			default:
				throw new StubException(StubReason.Throw, "conditional throw");
		}
	}

	/// <summary>
	/// Refuses the condition of a branch if IL cannot express it.
	/// </summary>
	private static void CheckExpressible(Term condition)
	{
		if (condition.Contains(TermContents.RuntimeValue) && ValueRules.FindRuntimeValue(condition).ToException() is { Reason: StubReason.NotExpressible } exception)
		{
			// The work of the runtime was not recognized.
			throw new StubException(StubReason.ControlFlow, exception.Detail);
		}
		ValueRules.CheckExpressible(condition);
	}
}
