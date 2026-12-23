using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that finds out whether an object is an instance of a type.
/// </summary>
/// <remarks>
/// <para>
/// The source has a single cast or type test. The machine code has up to three branches for it: is the object null, is its class deep
/// enough, and is the class at that depth the right one. They do nothing but compare, so all ways through them can be followed at once
/// with the assumption that the object is null, is an instance, or is none.
/// </para>
/// <para>
/// If an object of another type throws, it is a cast, and the other two ways usually meet again. If it does not, it is a test, and the
/// values that differ where the ways meet depend on it. If they do not meet, it is a branch of the method.
/// </para>
/// </remarks>
internal sealed class TypeTestRegion : INativeMemory
{
	/// <summary>
	/// The number of blocks that one way may have. A type test has fewer.
	/// </summary>
	private const int MaximumBlocks = 12;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly EffectRecorder recorder;
	private readonly ThrowBlocks throwBlocks;
	private readonly Term reference;
	private Term? test;
	private bool isRefused;

	private TypeTestRegion(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, ThrowBlocks throwBlocks, Term reference)
	{
		this.services = services;
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
		this.recorder = recorder;
		this.throwBlocks = throwBlocks;
		this.reference = reference;
	}

	/// <summary>
	/// Goes past a type test.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="recorder">The effects of the method, to which a cast is added.</param>
	/// <param name="throwBlocks">Finds the code that throws.</param>
	/// <param name="state">The state at the first branch. It is not changed.</param>
	/// <param name="condition">The condition of the first branch.</param>
	/// <param name="whenTrue">Where the method goes on if it holds.</param>
	/// <param name="whenFalse">Where the method goes on if it does not.</param>
	/// <param name="origin">The address of the first branch.</param>
	/// <returns>Where the method goes on, or null if this is something else.</returns>
	public static BranchResolution? TryRun(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, ThrowBlocks throwBlocks,
		NativeState state, Term condition, ulong whenTrue, ulong whenFalse, long origin)
	{
		if (FindReference(condition, out bool isNullTest) is not { } reference)
		{
			return null;
		}
		TypeTestRegion region = new(services, terms, graph, memory, recorder, throwBlocks, reference);
		if (!isNullTest)
		{
			return region.Split(state, condition, whenTrue, whenFalse, null, origin);
		}
		bool isNullWhenTrue = condition.Kind is not TermKind.Not;
		Way whenNull = region.Follow(state.Clone(), isNullWhenTrue ? whenTrue : whenFalse, true, false);
		return whenNull.Thrown is null ? region.FollowObject(state.Clone(), isNullWhenTrue ? whenFalse : whenTrue, whenNull, origin) : null;
	}

	public Term Load(NativeState state, ulong origin, Term address, int width)
	{
		return memory.Load(state, origin, address, width);
	}

	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is { } offset)
		{
			memory.Overwrite(state, offset, value);
		}
		else
		{
			isRefused = true;
		}
	}

	/// <summary>
	/// The object that a condition compares with null or whose class it compares.
	/// </summary>
	private static Term? FindReference(Term condition, out bool isNullTest)
	{
		isNullTest = false;
		if (ValueRules.TryGetZeroTest(condition, out Term? tested, out _) && tested.IsReference)
		{
			isNullTest = true;
			return tested;
		}
		Term positive = condition.Kind is TermKind.Not ? condition.Arguments[0] : condition;
		return ClassStructures.IsTooShallow(positive, out Term? reference, out _) ? reference
			: positive.Kind is TermKind.IsInstance or TermKind.FitsArray ? positive.Arguments[0]
			: null;
	}

	/// <summary>
	/// Follows the way of an object that is not null to the branch that compares its class, or to where it meets the way of null.
	/// </summary>
	private BranchResolution? FollowObject(NativeState state, ulong address, Way whenNull, long origin)
	{
		for (int i = 0; i < MaximumBlocks && graph.FindBlock(address) is { } block; i++)
		{
			if (i > 0 && whenNull.Find(address) is { } other)
			{
				if (!state.GetValues().Any(IsTestResult))
				{
					// Only null matters for whatever depends on this branch.
					return null;
				}
				// The class was compared without a branch.
				return Join(state, other, null) is { } joined ? BranchResolution.Continue(address, joined) : null;
			}
			if (!Execute(state, block, true))
			{
				return null;
			}
			NativeInstruction last = block.Last;
			if (last.FlowControl is not FlowControl.ConditionalBranch)
			{
				if (!TryGetNext(block, out address))
				{
					return null;
				}
				continue;
			}
			if (last.GetCondition(terms, state) is not { } condition)
			{
				return null;
			}
			if (Decide(condition, false, null) is { } isTrue)
			{
				address = isTrue ? last.NearBranchTarget : last.NextIP;
				continue;
			}
			return FindReference(condition, out bool isNullTest) == reference && !isNullTest
				? Split(state, condition, last.NearBranchTarget, last.NextIP, whenNull, origin)
				: null;
		}
		return null;
	}

	/// <summary>
	/// Follows the ways of an object that is an instance and of one that is not, from the first branch that compares its class.
	/// </summary>
	private BranchResolution? Split(NativeState state, Term condition, ulong whenTrue, ulong whenFalse, Way? whenNull, long origin)
	{
		test = null;
		if (FollowTest(state, condition, whenTrue, whenFalse, true) is not [Way whenRight] || test is null || whenRight.Thrown is not null)
		{
			return null;
		}
		Term isRight = test;
		if (FollowTest(state, condition, whenTrue, whenFalse, false) is not { Length: > 0 } whenWrong || test != isRight)
		{
			return null;
		}
		HelperRole expected = isRight.Kind is TermKind.FitsArray ? HelperRole.ThrowArrayTypeMismatch : HelperRole.ThrowInvalidCast;
		if (whenWrong.All(w => w.Thrown == expected))
		{
			(ulong Address, NativeState State)? next = whenNull is null ? whenRight.Entries[0] : Meet(whenRight, whenNull, null);
			if (next is not { } found)
			{
				return null;
			}
			Check(origin, isRight);
			Note(whenWrong);
			return BranchResolution.Continue(found.Address, found.State);
		}
		if (recorder.IsRefuted(terms.Not(isRight)) || CaughtException.IsCertain(services.Model, isRight, recorder.KnownNonNull.Contains))
		{
			// The method has asked the same before.
			return BranchResolution.Continue(whenRight.Entries[0].Address, whenRight.Entries[0].State);
		}
		if (whenNull is null && isRight.Kind is TermKind.IsInstance && whenWrong.All(w => w.Thrown is HelperRole.ThrowNullReference))
		{
			// Somebody uses the result of the test without asking whether it is null.
			recorder.CheckNotNull(origin, terms.IfThenElse(isRight, reference, terms.Null()));
			Note(whenWrong);
			return BranchResolution.Continue(whenRight.Entries[0].Address, whenRight.Entries[0].State);
		}
		if (whenWrong.Any(w => w.Thrown is not null))
		{
			return null;
		}
		ImmutableArray<Way> others = whenNull is null ? whenWrong : [.. whenWrong, whenNull];
		if (Meet(others, whenNull) is not { } start)
		{
			return null;
		}
		return MeetAll(whenRight, others, isRight, whenNull) is { } end
			? BranchResolution.Continue(end.Address, end.State)
			: BranchResolution.Choose(isRight, whenRight.Entries[0], start);
	}

	/// <summary>
	/// Notes where the exceptions of a failed test come from.
	/// </summary>
	private void Note(ImmutableArray<Way> ways)
	{
		foreach (Way way in ways)
		{
			throwBlocks.Note(way.End, way.EndState, this, terms);
		}
	}

	private void Check(long origin, Term isRight)
	{
		if (isRight.Kind is TermKind.FitsArray)
		{
			Term array = isRight.Arguments[1];
			recorder.CheckElement(origin, array, StaticTypes.Find(services.Model, array)?.ElementType ?? services.Model.ObjectType, reference);
		}
		else
		{
			recorder.CheckCast(origin, reference, (ManagedType)isRight.Tag!);
		}
	}

	/// <summary>
	/// Follows all ways from a branch on which the object is an instance or on which it is not.
	/// </summary>
	/// <returns>The ways from behind the branch that decides it, or null if there is anything else.</returns>
	private ImmutableArray<Way>? FollowTest(NativeState state, Term condition, ulong whenTrue, ulong whenFalse, bool isRight)
	{
		bool isNegated = condition.Kind is TermKind.Not;
		Term positive = isNegated ? condition.Arguments[0] : condition;
		if (positive.Kind is TermKind.IsInstance or TermKind.FitsArray && positive.Arguments[0] == reference && (test is null || test == positive))
		{
			test = positive;
			return [Follow(state.Clone(), isRight != isNegated ? whenTrue : whenFalse, false, isRight)];
		}
		if (!ClassStructures.IsTooShallow(positive, out Term? tested, out ManagedType? type) || tested != reference || (test is not null && test != terms.IsInstance(reference, type)))
		{
			return null;
		}
		(ulong shallow, ulong deep) = isNegated ? (whenFalse, whenTrue) : (whenTrue, whenFalse);
		if (FollowToTest(state.Clone(), deep, isRight, type) is not { } ways || test != terms.IsInstance(reference, type))
		{
			return null;
		}
		return isRight ? ways : [Follow(state.Clone(), shallow, false, false), .. ways];
	}

	/// <summary>
	/// Goes from the comparison of the depths to that of the classes.
	/// </summary>
	/// <param name="state">The state behind the comparison of the depths.</param>
	/// <param name="address">Where the method goes on.</param>
	/// <param name="isRight">Whether the object is an instance.</param>
	/// <param name="type">The type whose depth was compared.</param>
	private ImmutableArray<Way>? FollowToTest(NativeState state, ulong address, bool isRight, ManagedType type)
	{
		for (int i = 0; i < MaximumBlocks && graph.FindBlock(address) is { } block && Execute(state, block, true); i++)
		{
			NativeInstruction last = block.Last;
			if (last.FlowControl is FlowControl.ConditionalBranch)
			{
				return last.GetCondition(terms, state) is { } condition ? FollowTest(state, condition, last.NearBranchTarget, last.NextIP, isRight) : null;
			}
			if (!TryGetNext(block, out address))
			{
				return null;
			}
			Term isInstance = terms.IsInstance(reference, type);
			if (state.GetValues().Any(v => v.Kind is TermKind.IfThenElse && v.Arguments[0] == isInstance))
			{
				// The classes were compared without a branch, and a value depends on the result.
				test = isInstance;
				state.Simplify(v => v.Kind is TermKind.IfThenElse && v.Arguments[0] == isInstance ? v.Arguments[isRight ? 1 : 2] : v);
				return [Follow(state, address, false, isRight)];
			}
		}
		return null;
	}

	/// <summary>
	/// Follows a way as long as it only moves values around and every branch is decided.
	/// </summary>
	private Way Follow(NativeState state, ulong address, bool isNull, bool isRight)
	{
		List<(ulong, NativeState)> entries = [];
		HashSet<ulong> visited = [];
		while (entries.Count < MaximumBlocks && visited.Add(address))
		{
			if (throwBlocks.Find(address) is { Role: not HelperRole.Throw } helper)
			{
				return new Way([.. entries], helper.Role, address, state);
			}
			entries.Add((address, state.Clone()));
			if (graph.FindBlock(address) is not { } block || !block.Instructions.All(i => i.IsMove) || !Execute(state, block, false))
			{
				break;
			}
			NativeInstruction last = block.Last;
			if (last.FlowControl is FlowControl.ConditionalBranch)
			{
				if (last.GetCondition(terms, state) is not { } condition || Decide(condition, isNull, isRight) is not { } isTrue)
				{
					break;
				}
				address = isTrue ? last.NearBranchTarget : last.NextIP;
			}
			else if (!TryGetNext(block, out address))
			{
				break;
			}
		}
		return new Way([.. entries], null, address, state);
	}

	/// <summary>
	/// Executes the instructions of a block up to the jump at its end.
	/// </summary>
	/// <returns>Whether they do nothing that could be noticed.</returns>
	private bool Execute(NativeState state, NativeBlock block, bool canCall)
	{
		foreach (NativeInstruction instruction in block.Instructions)
		{
			switch (instruction.FlowControl)
			{
				case FlowControl.Next when !instruction.IsAtomic && !instruction.IsDivision:
					instruction.Execute(terms, state, this);
					break;
				case FlowControl.Call when canCall && instruction.HasTarget && services.Helpers.Find(instruction.NearBranchTarget) is { Role: HelperRole.IsInstance }:
					if (services.TryTestInstance(terms, state) is not { } result)
					{
						return false;
					}
					services.Clobber(terms, state, 0);
					state.Write(state.Registers.Result, result);
					break;
				case FlowControl.Call when canCall && instruction.HasTarget && services.Helpers.Find(instruction.NearBranchTarget) is { Role: HelperRole.IsAssignableFrom }:
					if (services.TryTestClass(terms, state) is not { } answer)
					{
						return false;
					}
					services.Clobber(terms, state, 0);
					state.WriteLow(state.Registers.Result, terms.ZeroExtend(answer, 8));
					break;
				case FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch when instruction.IP == block.Last.IP:
					break;
				default:
					return false;
			}
			if (isRefused)
			{
				return false;
			}
		}
		return true;
	}

	private bool TryGetNext(NativeBlock block, out ulong address)
	{
		address = block.End;
		return block.Last.FlowControl is FlowControl.Next or FlowControl.Call || graph.TryGetInnerTarget(block.Last, out address);
	}

	/// <summary>
	/// Decides a condition from what is assumed, or returns null.
	/// </summary>
	private bool? Decide(Term condition, bool isNull, bool? isRight)
	{
		if (condition.IsConstant)
		{
			return !condition.IsZero;
		}
		if (condition.Kind is TermKind.Not)
		{
			return !Decide(condition.Arguments[0], isNull, isRight);
		}
		if (condition == test)
		{
			return isNull ? false : isRight;
		}
		return condition == terms.IsZero(reference) ? isNull : null;
	}

	/// <summary>
	/// The place where the ways of an instance and of all other objects meet.
	/// </summary>
	private (ulong Address, NativeState State)? MeetAll(Way whenRight, ImmutableArray<Way> others, Term isRight, Way? whenNull)
	{
		foreach ((ulong address, NativeState state) in whenRight.Entries)
		{
			if (JoinAt(address, others, whenNull) is { } other)
			{
				return Join(state, other, isRight) is { } joined ? (address, joined) : null;
			}
		}
		return null;
	}

	/// <summary>
	/// The place where the ways of all objects that are no instances meet.
	/// </summary>
	private (ulong Address, NativeState State)? Meet(ImmutableArray<Way> others, Way? whenNull)
	{
		foreach ((ulong address, _) in others[0].Entries)
		{
			if (JoinAt(address, others, whenNull) is { } state)
			{
				return (address, state);
			}
		}
		return null;
	}

	/// <summary>
	/// The state where some ways meet, or null if one of them does not come to an address or a value there depends on the way.
	/// </summary>
	private NativeState? JoinAt(ulong address, ImmutableArray<Way> ways, Way? whenNull)
	{
		NativeState? state = null;
		foreach (Way way in ways)
		{
			if (way.Find(address) is not { } found)
			{
				return null;
			}
			state = state is null ? found : Join(state, found, way == whenNull ? null : terms.False);
			if (state is null)
			{
				return null;
			}
		}
		return state;
	}

	/// <summary>
	/// The place where the way of an object meets that of null.
	/// </summary>
	private (ulong Address, NativeState State)? Meet(Way way, Way whenNull, Term? condition)
	{
		foreach ((ulong address, NativeState state) in way.Entries)
		{
			if (whenNull.Find(address) is { } other)
			{
				return Join(state, other, condition) is { } joined ? (address, joined) : null;
			}
		}
		return null;
	}

	/// <summary>
	/// The state where two ways meet.
	/// </summary>
	/// <param name="a">The state on the first way.</param>
	/// <param name="b">The state on the second way.</param>
	/// <param name="condition">
	/// The condition of the first way, or null if the second way is that of null, for which the object is the same as zero.
	/// </param>
	/// <returns>The state, or null if a value that somebody may need depends on something else.</returns>
	private NativeState? Join(NativeState a, NativeState b, Term? condition)
	{
		return NativeState.TryJoin(a, b, (x, y) => Choose(x, y, condition));
	}

	private Term? Choose(Term a, Term b, Term? condition)
	{
		if (a == b)
		{
			return a;
		}
		if (!IsValue(a) || !IsValue(b))
		{
			// A narrow number has nothing defined above it.
			for (int width = a.Width / 2; width >= 8; width /= 2)
			{
				Term low = terms.Truncate(a, width);
				Term otherLow = terms.Truncate(b, width);
				if (IsValue(low) && IsValue(otherLow) && Choose(low, otherLow, condition) is { } value)
				{
					return terms.Concat(terms.Undefined(a.Width - width), value);
				}
			}
			// Only the comparison itself needed it.
			return terms.Undefined(a.Width);
		}
		if (condition is null)
		{
			Dictionary<Term, Term> nothing = [];
			nothing.Add(reference, terms.Null());
			return terms.Substitute(a, nothing) == terms.Substitute(b, nothing) ? a : null;
		}
		return condition.IsConstant ? null : terms.IfThenElse(condition, a, b);
	}

	/// <summary>
	/// Whether a value depends on the type of the object.
	/// </summary>
	private bool IsTestResult(Term value)
	{
		return value is { Kind: TermKind.IfThenElse, Arguments: [Term condition, _, _] } && IsAboutType(condition)
			|| (value.Kind is TermKind.ZeroExtend or TermKind.Concat && value.Arguments.Any(a => a.Width == 1 ? IsAboutType(a) : IsTestResult(a)));
	}

	private bool IsAboutType(Term condition)
	{
		return condition.Kind is TermKind.Not
			? IsAboutType(condition.Arguments[0])
			: condition.Kind is TermKind.IsInstance or TermKind.FitsArray && condition.Arguments[0] == reference;
	}

	private static bool IsValue(Term term)
	{
		return !term.Contains(TermContents.Inexpressible) && !IsHandle(term);
	}

	private static bool IsHandle(Term term)
	{
		return term.Kind is TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle;
	}

	/// <summary>
	/// A way through the code: the starts of its blocks with the states there, and the helper that throws at its end or null.
	/// </summary>
	private sealed record Way(ImmutableArray<(ulong Address, NativeState State)> Entries, HelperRole? Thrown, ulong End, NativeState EndState)
	{
		public NativeState? Find(ulong address)
		{
			foreach ((ulong start, NativeState state) in Entries)
			{
				if (start == address)
				{
					return state;
				}
			}
			return null;
		}
	}
}
