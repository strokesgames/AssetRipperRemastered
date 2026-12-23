using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Follows the machine code of one block of a method and records what it does.
/// </summary>
/// <remarks>
/// A block goes on as long as there is one way through the code, once <see cref="IdiomPass"/> has resolved the branches that the
/// runtime needs. Every instruction on the way is executed. One that is not understood ends the attempt for the whole method.
/// </remarks>
internal sealed class NativeEvaluator
{
	/// <summary>
	/// The largest number of bytes that are copied one by one. Structures in games are smaller.
	/// </summary>
	private const int MaximumCopySize = 0x1000;

	private readonly LiftingContext context;
	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ManagedMethod method;
	private readonly ControlFlowGraph graph;
	private readonly MethodEntry entry;
	private readonly StructureValues structures;
	private readonly EffectRecorder recorder;
	private readonly ManagedMemory memory;
	private readonly IdiomPass idioms;
	private readonly IndirectCalls indirectCalls;
	private readonly bool isStart;
	private readonly IReadOnlySet<Term> zeros;
	private readonly HashSet<ulong> visited = [];
	private readonly BlockExceptions? exceptions;
	private readonly BlockEntry? start;
	private ulong? last;
	private NativeState state;
	private int silentCallCount;

	/// <summary>
	/// The effects of the block so far.
	/// </summary>
	public IReadOnlyList<Effect> Effects => recorder.Effects;

	/// <inheritdoc cref="IdiomPass.Decided"/>
	public IReadOnlyList<Term> Decided => idioms.Decided;

	/// <summary>
	/// The exception object if a handler starts with the block, otherwise null.
	/// </summary>
	public Term? Exception { get; }

	/// <summary>
	/// Whether the block can fail at a place where the compiler did not expect it.
	/// </summary>
	public bool HasUnprovenDivision { get; private set; }

	/// <summary>
	/// Whether the block does anything across which the compiler could have moved such a failure.
	/// </summary>
	public bool HasOtherEffects => recorder.Effects.Count(e => e.Kind is not EffectKind.ThrowIf) > silentCallCount;

	/// <summary>
	/// Prepares a block.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="block">The number of the block.</param>
	/// <param name="start">What is known when it starts, or null for the start of the method.</param>
	public NativeEvaluator(LiftingContext context, int block, BlockEntry? start)
	{
		this.context = context;
		services = context.Services;
		terms = context.Terms;
		method = context.Method;
		graph = context.Graph;
		entry = context.Entry;
		this.start = start;
		Exception = start?.Handler is null ? null : CaughtException.Create(terms, context.Services.Model, block);
		recorder = start is null
			? new EffectRecorder(terms, block, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method))
			: new EffectRecorder(terms, block, Exception is null ? start.NonNull : start.NonNull.Append(Exception), start.InitializedClasses, start.Conditions);
		memory = new ManagedMemory(services, terms, recorder, context.Variables, context.WriteBarriers);
		structures = memory.Structures;
		zeros = start is null ? new HashSet<Term>() : start.Zeros.ToHashSet();
		idioms = new IdiomPass(context, memory, recorder, zeros) { IsBehindOthers = start is not null };
		indirectCalls = new IndirectCalls(services, terms, recorder);
		isStart = start is null;
		state = start is null ? entry.CreateState() : start.CreateState(context);
		if (graph.Handlers is { } handlers)
		{
			exceptions = new BlockExceptions(context, handlers, recorder, block, CreateHandlerEdge);
		}
		if (Exception is not null)
		{
			context.HandlerFrames.SetException(state, Exception);
		}
		if (start is not null)
		{
			memory.RestoreLoaded(start.LoadedSlots);
			memory.RestoreStored(start.StoredFields);
			if (!start.Conditions.IsEmpty)
			{
				// An earlier block has computed a value for both answers to a question that is answered now.
				state.Simplify(idioms.Simplify);
			}
		}
	}

	/// <summary>
	/// Follows the block until it ends. If it ends with a jump to a boundary, it can be continued there.
	/// </summary>
	/// <param name="address">Where to start or to continue.</param>
	/// <param name="isBoundary">Whether another block may start at an address.</param>
	/// <exception cref="StubException">Something is not understood or not enabled.</exception>
	public BlockFlow Run(ulong address, Func<ulong, bool> isBoundary)
	{
		BlockFlow flow = Follow(address, isBoundary);
		return exceptions is null ? flow : flow with { Throws = [.. exceptions.Ways] };
	}

	private BlockFlow Follow(ulong address, Func<ulong, bool> isBoundary)
	{
		if (!graph.Contains(address))
		{
			// A conditional jump to another method is a call, after which this method returns.
			return ReturnFrom(address, (long)address);
		}
		while (true)
		{
			if (!visited.Add(address))
			{
				throw new StubException(StubReason.Loop);
			}
			NativeBlock block = graph.GetBlock(address);
			ulong? constructed = null;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				if (instruction.IP != address && context.Separations.Contains(instruction.IP))
				{
					return Jump(instruction.IP);
				}
				exceptions?.Begin(instruction, state);
				CheckCut(instruction.IP);
				constructed = instruction.MayStore ? ConstructDelegate(instruction) : null;
				if (constructed is not null)
				{
					last = instruction.IP;
					exceptions?.End(instruction, state);
					break;
				}
				Execute(instruction);
				last = instruction.IP;
				exceptions?.End(instruction, state);
			}
			BlockFlow? flow = null;
			if (constructed is null)
			{
				exceptions?.Begin(block.Last, state);
				address = Leave(block, out flow);
				exceptions?.End(block.Last, state, flow?.Kind is BlockExitKind.Throw or BlockExitKind.Rethrow);
			}
			else
			{
				address = constructed.Value;
			}
			if (flow is not null)
			{
				exceptions?.Finish();
				return flow;
			}
			CheckCut(address);
			if (isBoundary(address))
			{
				return Jump(address);
			}
		}
	}

	/// <summary>
	/// Goes past the code of a delegate's constructor if an instruction is the start of it.
	/// </summary>
	/// <returns>The address behind the code, or null if the instruction is something else.</returns>
	private ulong? ConstructDelegate(NativeInstruction instruction)
	{
		if (DelegateConstruction.FindInstance(recorder.Effects) is not { } instance)
		{
			return null;
		}
		DelegateConstruction construction = new(services, terms, graph, memory, instance);
		if (!construction.IsStart(state, instruction))
		{
			return null;
		}
		(ulong address, state) = construction.Run(state, instruction.IP);
		ManagedMethod constructor = construction.Constructor;
		ImmutableArray<Term> arguments = construction.Arguments;
		for (int i = 0; i < arguments.Length; i++)
		{
			CheckValue(arguments[i], constructor.ArgumentTypes[i]);
		}
		recorder.Call((long)instruction.IP, constructor, arguments, CalleeEvidence.DelegateFields);
		return address;
	}

	/// <summary>
	/// Turns places on the stack into the variables that the next block wants, as far as something is there.
	/// </summary>
	private void CreateWantedVariables(ulong target)
	{
		foreach (WantedVariable wanted in context.WantedVariables.Where(w => w.Address == target).OrderBy(w => w.Variable.Offset))
		{
			StackVariable variable = wanted.Variable;
			if (state.Frame.FindVariable(variable.Offset, variable.Size) is null
				&& !memory.ReadLeaves(state, variable.Offset, structures.GetLeaves(variable.Type)).Any(v => v.Contains(TermContents.Inexpressible)))
			{
				memory.GetVariableAddress(state, last ?? target, variable.Offset, variable.Type, false);
			}
		}
	}

	/// <summary>
	/// Makes sure that a block starts at an address if the instruction before it is a border.
	/// </summary>
	private void CheckCut(ulong address)
	{
		if (last is { } previous && context.Cuts.Contains(previous) && !context.Separations.Contains(address))
		{
			throw new SeparationException(address);
		}
	}

	/// <summary>
	/// Ends the block with a jump.
	/// </summary>
	public BlockFlow Jump(ulong target)
	{
		exceptions?.Finish();
		CreateWantedVariables(target);
		return new BlockFlow(BlockExitKind.Jump, null, [CreateEdge(target, state, [.. recorder.KnownNonNull], [], zeros)]);
	}

	/// <summary>
	/// Executes an instruction, unless it is a jump or a return.
	/// </summary>
	private void Execute(NativeInstruction instruction)
	{
		switch (instruction.FlowControl)
		{
			case FlowControl.Next when instruction.IsMemoryBarrier(state):
				recorder.MemoryBarrier((long)instruction.IP);
				state.Flags = NativeFlags.CreateUndefined(terms);
				break;
			case FlowControl.Next when instruction.IsDivision:
				Divide(instruction);
				break;
			case FlowControl.Next:
				instruction.Execute(terms, state, memory);
				if (instruction.ChosenRegister is { } chosen)
				{
					// What the method has checked can decide it.
					state.Write(chosen, idioms.Simplify(state.Read(chosen)));
				}
				break;
			case FlowControl.Call when instruction.HasTarget && IsThrow(instruction.NearBranchTarget):
				// This ends the block.
				break;
			case FlowControl.Call when instruction.HasTarget:
				Call(instruction.NearBranchTarget, (long)instruction.IP, false);
				break;
			case FlowControl.IndirectCall when TryCallIndirectly(instruction, false):
				break;
			case FlowControl.Call or FlowControl.IndirectCall:
				throw RefuseIndirect(instruction, StubReason.VirtualCall);
			case FlowControl.Interrupt or FlowControl.Exception when instruction.IsTrap:
				// This ends the block.
				break;
			case FlowControl.Interrupt or FlowControl.Exception or FlowControl.XbeginXabortXend:
				throw new StubException(StubReason.ControlFlow, instruction.Name);
		}
	}

	/// <summary>
	/// Follows the end of a block.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="flow">How the block ends, or null if there is one way on.</param>
	/// <returns>The address where the block goes on.</returns>
	private ulong Leave(NativeBlock block, out BlockFlow? flow)
	{
		flow = null;
		NativeInstruction last = block.Last;
		switch (last.FlowControl)
		{
			case FlowControl.ConditionalBranch:
				Term? compared = state.Flags.Comparison is ({ } left, { IsZero: true }) ? left : null;
				BranchResolution resolution = idioms.Resolve(state, last);
				state = resolution.First.State;
				flow = resolution.Condition is { } condition ? Branch(condition, resolution, compared) : null;
				return resolution.First.Address;
			case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(last, out ulong target):
				return target;
			case FlowControl.UnconditionalBranch when last.HasTarget:
				flow = ReturnFrom(last.NearBranchTarget, (long)last.IP);
				return 0;
			case FlowControl.Return when last.IsPlainReturn && graph.Handlers?.FindSeparate(last.IP) is { } handler:
				return context.HandlerFrames.Leave(state, handler);
			case FlowControl.Return when last.IsPlainReturn:
				entry.CheckReturnAddress(state);
				entry.CheckRestored(state);
				flow = Return();
				return 0;
			case FlowControl.IndirectBranch when TryCallIndirectly(last, true):
				entry.CheckRestored(state);
				flow = Return();
				return 0;
			case FlowControl.IndirectBranch:
				flow = JumpThroughTable(last) ?? throw RefuseIndirect(last, StubReason.JumpTable);
				return 0;
			case FlowControl.Call when last.HasTarget && IsThrow(last.NearBranchTarget):
				flow = Throw(last.NearBranchTarget, (long)last.IP);
				return 0;
			case FlowControl.Interrupt or FlowControl.Exception when last.IsTrap:
				// Only a call directly in front of the trap explains why control never comes here.
				flow = block.Instructions is [.., { FlowControl: FlowControl.Call } call, _] && call.NextIP == last.IP
					&& recorder.Effects is [.., { Kind: EffectKind.Call, Method: { } callee } effect] && effect.Origin == (long)call.IP
						? new BlockFlow(BlockExitKind.Throw, terms.NeverReturned(callee), [])
						: throw new StubException(StubReason.ControlFlow, last.Name);
				return 0;
			case FlowControl.Next or FlowControl.Call or FlowControl.IndirectCall:
				return block.End;
			default:
				throw new StubException(StubReason.UnsupportedInstruction, last.Name);
		}
	}

	private BlockFlow Branch(Term condition, BranchResolution resolution, Term? compared)
	{
		if ((FindSwitch(condition, resolution.First, resolution.Second) ?? FindSwitch(terms.Not(condition), resolution.Second, resolution.First)) is { } flow)
		{
			return flow;
		}
		HashSet<Term> whenTrue = [.. recorder.KnownNonNull];
		HashSet<Term> whenFalse = [.. recorder.KnownNonNull];
		ImpliedFacts.AddNonNull(terms, whenTrue, condition, true);
		ImpliedFacts.AddNonNull(terms, whenFalse, condition, false);
		HashSet<Term> conditionsWhenTrue = [];
		HashSet<Term> conditionsWhenFalse = [];
		ImpliedFacts.AddConditions(terms, conditionsWhenTrue, condition, true);
		ImpliedFacts.AddConditions(terms, conditionsWhenFalse, condition, false);
		HashSet<Term> zerosWhenTrue = [.. zeros];
		HashSet<Term> zerosWhenFalse = [.. zeros];
		KnownZeros.Add(zerosWhenTrue, condition, true);
		KnownZeros.Add(zerosWhenFalse, condition, false);
		if (compared is not null)
		{
			KnownZeros.Add(terms, zerosWhenTrue, zerosWhenFalse, condition, compared);
		}
		AddRange(conditionsWhenTrue, condition, resolution.First.Address);
		AddRange(conditionsWhenFalse, terms.Not(condition), resolution.Second.Address);
		return new BlockFlow(BlockExitKind.Branch, condition,
		[
			CreateEdge(resolution.First.Address, Settle(resolution.First.State, condition, zerosWhenTrue), whenTrue, conditionsWhenTrue, zerosWhenTrue),
			CreateEdge(resolution.Second.Address, Settle(resolution.Second.State, terms.Not(condition), zerosWhenFalse), whenFalse, conditionsWhenFalse, zerosWhenFalse),
		]);
	}

	/// <summary>
	/// Uses what a branch has decided for the values in registers and on the stack.
	/// </summary>
	/// <remarks>
	/// Compilers choose values before a branch with the same condition. And for <c>if (list is null) return false;</c>, the compiler for
	/// ARM64 tests the register with the list, which is also the one for the result, and returns. The reference that is null is then the
	/// number zero. The object of <c>x as T</c> stays a choice, because nothing else says that it is a <c>T</c>.
	/// </remarks>
	/// <param name="after">The state after the branch, which is not changed.</param>
	/// <param name="condition">What certainly holds there.</param>
	/// <param name="known">The values that are zero there.</param>
	private NativeState Settle(NativeState after, Term condition, HashSet<Term> known)
	{
		NativeState changed = after.Clone();
		Term inverse = terms.Not(condition);
		bool isTypeTest = condition.Kind is TermKind.IsInstance || inverse.Kind is TermKind.IsInstance;
		changed.Simplify(v =>
		{
			if (v.Kind is not TermKind.IfThenElse || (v.Arguments[0] != condition && v.Arguments[0] != inverse))
			{
				return v;
			}
			Term chosen = v.Arguments[v.Arguments[0] == condition ? 1 : 2];
			return isTypeTest && !chosen.IsZero ? v : chosen;
		});
		if (changed.Registers.IsResultAnArgument)
		{
			Term value = changed.Read(changed.Registers.Result);
			if (!value.IsConstant && KnownZeros.Contains(terms, known, value))
			{
				changed.Write(changed.Registers.Result, terms.Constant(UInt128.Zero, value.Width));
			}
		}
		return changed;
	}

	/// <summary>
	/// Finds out whether a branch is the first half of a <c>switch</c>, which leaves out the numbers that are not in the table.
	/// </summary>
	/// <param name="condition">Holds for the numbers in the table.</param>
	/// <param name="inside">Where the jump through the table is.</param>
	/// <param name="outside">Where the method goes on for all other numbers.</param>
	private BlockFlow? FindSwitch(Term condition, (ulong Address, NativeState State) inside, (ulong Address, NativeState State) outside)
	{
		if (graph.FindBlock(inside.Address) is not { } block || graph.GetTableTargets(block.Last).IsEmpty)
		{
			return null;
		}
		(ulong end, NativeState inner) = new JumpTableCode(context, memory).Run(inside.State, inside.Address, 0);
		if (end != block.Last.IP)
		{
			return null;
		}
		HashSet<Term> conditions = GetConditions();
		conditions.Add(condition);
		Term target = block.Last.ReadTarget(terms, inner, memory);
		return JumpTable.Find(context, target, conditions) is { } table && terms.Less(false, table.Index, terms.Constant((UInt128)table.Targets.Length, table.Index.Width)) == condition
			? Switch(table.Index, [.. table.Targets.Select(t => (t, inner)), outside])
			: null;
	}

	/// <summary>
	/// Keeps the size of a table for the block that jumps through it.
	/// </summary>
	private void AddRange(HashSet<Term> conditions, Term condition, ulong target)
	{
		if (condition is { Kind: TermKind.LessUnsigned, Arguments: [{ IsConstant: false }, { IsConstant: true }] } && !condition.Contains(TermContents.Inexpressible)
			&& graph.FindBlock(target) is { Last.FlowControl: FlowControl.IndirectBranch })
		{
			conditions.Add(condition);
		}
	}

	/// <summary>
	/// Jumps through a table that has an entry for every number that can arrive, or returns null if it is no such jump.
	/// </summary>
	private BlockFlow? JumpThroughTable(NativeInstruction jump)
	{
		HashSet<Term> conditions = GetConditions();
		if (JumpTable.Find(context, jump.ReadTarget(terms, state, memory), conditions) is not { } table)
		{
			return null;
		}
		ImmutableArray<ulong> known = graph.GetTableTargets(jump);
		if (known.IsEmpty)
		{
			// The blocks of the method are others now.
			context.NewJumpTables.TryAdd(jump.IP, table.Targets);
			return null;
		}
		return known.SequenceEqual(table.Targets) ? Switch(table.Index, [.. table.Targets.Select(t => (t, state))]) : null;
	}

	/// <summary>
	/// Goes to the way with the position that a number says, or to the last one.
	/// </summary>
	private BlockFlow Switch(Term index, ImmutableArray<(ulong Address, NativeState State)> ways)
	{
		ValueRules.CheckExpressible(index);
		return new BlockFlow(BlockExitKind.Switch, index, [.. ways.Select(w => CreateEdge(w.Address, w.State, [.. recorder.KnownNonNull], [], zeros))]);
	}

	/// <summary>
	/// Everything that holds at the end of the block.
	/// </summary>
	private HashSet<Term> GetConditions()
	{
		return [.. recorder.RefutedConditions.Select(terms.Not)];
	}

	private FlowEdge CreateEdge(ulong target, NativeState end, HashSet<Term> nonNull, HashSet<Term> conditions, IReadOnlySet<Term> zeros)
	{
		foreach (Term condition in recorder.RefutedConditions)
		{
			ImpliedFacts.AddConditions(terms, conditions, condition, false);
		}
		ImmutableArray<StackVariable> variables = end.Frame.Variables;
		if (!variables.IsEmpty && !end.Frame.AreVariablesExposed)
		{
			end = end.Clone();
			foreach (StackVariable variable in variables)
			{
				memory.Release(end, variable);
			}
		}
		return new FlowEdge(target, end, recorder.Memory, nonNull, conditions, zeros, recorder.InitializedClasses, memory.LoadedSlots, variables)
		{
			StoredFields = graph.Handlers is null ? [] : memory.StoredFields,
		};
	}

	/// <summary>
	/// Creates a way to a handler, on which nothing holds that is not known since the start of the block.
	/// </summary>
	private FlowEdge CreateHandlerEdge(ulong target, NativeState end, Term lastMemory)
	{
		ImmutableArray<StackVariable> variables = end.Frame.Variables;
		if (!variables.IsEmpty && !end.Frame.AreVariablesExposed)
		{
			foreach (StackVariable variable in variables)
			{
				memory.Release(end, variable);
			}
		}
		return new FlowEdge(target, end, lastMemory,
			(start?.NonNull ?? EntryFacts.GetNonNull(method, terms)).ToHashSet(),
			(start?.Conditions ?? []).ToHashSet(),
			zeros,
			(start?.InitializedClasses ?? EntryFacts.GetInitializedClasses(method)).ToHashSet(),
			memory.LoadedSlots.ToHashSet(),
			variables);
	}

	/// <summary>
	/// Jumps to another method. It returns to the caller of this one, which is a call and a return.
	/// </summary>
	private BlockFlow ReturnFrom(ulong target, long origin)
	{
		if (IsThrow(target))
		{
			return Throw(target, origin);
		}
		entry.CheckReturnAddress(state);
		entry.CheckRestored(state);
		Call(target, origin, true);
		// The code of another function can have run as a part of this one, and it must not change more than a call may.
		entry.CheckRestored(state);
		return Return();
	}

	/// <summary>
	/// Whether a function throws the exception object it gets.
	/// </summary>
	private bool IsThrow(ulong target)
	{
		return services.Helpers.Find(target) is { Role: HelperRole.Throw or HelperRole.Rethrow or HelperRole.ThrowWrapper, NeverReturns: true };
	}

	/// <summary>
	/// Passes on an exception object that was caught before.
	/// </summary>
	private BlockFlow Rethrow(Term exception)
	{
		ValueRules.CheckExpressible(exception);
		return exception.IsReference && recorder.KnownNonNull.Contains(exception)
			? new BlockFlow(BlockExitKind.Rethrow, exception, [])
			: throw new StubException(StubReason.ExceptionHandler, "unknown exception that goes on");
	}

	/// <summary>
	/// Throws an exception object.
	/// </summary>
	/// <remarks>
	/// The function of the runtime expects an object. IL throws a <see cref="NullReferenceException"/> for null, so that is recorded
	/// too.
	/// </remarks>
	private BlockFlow Throw(ulong target, long origin)
	{
		Term exception = services.GetHelperArgument(state, 0);
		switch (services.Helpers.Find(target)!.Role)
		{
			case HelperRole.Rethrow:
				return Rethrow(exception);
			case HelperRole.ThrowWrapper:
				return Rethrow(context.HandlerFrames.GetThrown(state, exception, services.GetHelperArgument(state, 1)));
		}
		ValueRules.CheckExpressible(exception);
		if (!exception.IsReference)
		{
			throw new StubException(StubReason.Throw, "not an object");
		}
		recorder.CheckNotNull(origin, exception);
		return new BlockFlow(BlockExitKind.Throw, exception, []);
	}

	/// <summary>
	/// Divides two integers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The compilers assume that a division never fails, whatever the processor does. They move it across other effects, and they
	/// remove code that would only run if it failed: Clang removes every handler around it, and MSVC keeps a <c>catch</c> but removes
	/// a <c>finally</c>. The unwind information then knows nothing of it.
	/// </para>
	/// <para>
	/// So a division that can fail is only trusted if there is nothing it could have been moved across, and with Clang not at all.
	/// </para>
	/// </remarks>
	private void Divide(NativeInstruction instruction)
	{
		NativeDivision division = instruction.Divide(terms, state, memory);
		Term isByZero = division.IsByZero(terms);
		Term isOverflow = division.IsOverflow(terms);
		ValueRules.CheckExpressible(isByZero);
		ValueRules.CheckExpressible(isOverflow);
		if (!IsImpossible(isByZero) || !IsImpossible(isOverflow))
		{
			AddUnprovenDivision(null);
		}
		recorder.ThrowIf((long)instruction.IP, isByZero, RuntimeException.DivideByZero);
		recorder.ThrowIf((long)instruction.IP, isOverflow, RuntimeException.Overflow);
	}

	/// <summary>
	/// Notes that the method can fail at a place where its compiler did not expect it.
	/// </summary>
	private void AddUnprovenDivision(string? detail)
	{
		if (services.Image.Platform is not NativePlatform.Windows)
		{
			throw new StubException(StubReason.UnprovenDivision, detail);
		}
		HasUnprovenDivision = true;
	}

	private bool IsImpossible(Term condition)
	{
		return condition.IsZero || recorder.RefutedConditions.Contains(condition);
	}

	/// <summary>
	/// Refuses a jump or call whose target is computed, after finding out as much as possible about the target.
	/// </summary>
	private StubException RefuseIndirect(NativeInstruction instruction, StubReason reason)
	{
		Term target = instruction.ReadTarget(terms, state, memory);
		if (target.Contains(TermContents.RuntimeValue) && ValueRules.FindRuntimeValue(target) is { Kind: RuntimeValueKind.GlobalVariable })
		{
			return new StubException(StubReason.UnknownNativeFunction, "function pointer in a global variable");
		}
		// A delegate keeps the address of its method in a field.
		return new StubException(target.Kind is TermKind.Load ? StubReason.VirtualCall : reason);
	}

	private void Call(ulong target, long origin, bool isTailCall)
	{
		if (services.Helpers.Find(target) is { } helper)
		{
			if (helper.Function is { } function)
			{
				Compute(function);
				return;
			}
			CallHelper(origin, helper);
			return;
		}
		if (GenericVirtualMethod.TryFind(services, terms, target, state) is { } instance)
		{
			services.Clobber(terms, state, 0);
			state.Write(state.Registers.Result, instance);
			return;
		}
		ImmutableArray<ulong> originals = [];
		if (!services.Methods.HasOwner(target))
		{
			if (context.WriteBarriers.Any(b => b.IsSameFunction(services, target)))
			{
				CallHelper(origin, new RuntimeHelper(target, HelperRole.WriteBarrier, false));
				return;
			}
			if (TryCallInvoker(origin, target, isTailCall) || (!isTailCall && TryCallStackFunction(origin, target)))
			{
				return;
			}
			// The name can only come from one of the methods with this code.
			originals = context.Copies.Find(target);
			if (originals.IsEmpty)
			{
				RunOutline(target, isTailCall);
				return;
			}
			if (originals is [ulong original])
			{
				(target, originals) = (original, []);
			}
		}
		bool isSilent = context.SilentDivisions.Contains(target);
		if (isSilent)
		{
			// The same holds for a call that can only fail with a division.
			AddUnprovenDivision("in a called method");
		}
		FindBoxOnStack(origin);
		CalleeResolution callee = Resolve(new CallSite(method, origin, target, GetArguments(isTailCall))
		{
			Boxed = recorder.FindBoxed(services.GetHelperArgument(state, 0)),
			Originals = originals,
			FitPlace = memory.CreateFit(state),
			Unconstructed = GetUnconstructed(),
			Initialized = recorder.InitializedClasses,
			LastInitialized = recorder.Effects is [.., { Kind: EffectKind.ClassInitialization } last] ? last.Type : null,
			Use = ResultUses.Find(method, graph, (ulong)origin, isTailCall),
		});
		Call(origin, callee.Method, callee.Arguments, callee.Evidence, false, isTailCall);
		silentCallCount += isSilent && NumberMethods.Find(callee.Method) is null ? 1 : 0;
	}

	/// <summary>
	/// Executes a function without a name at its call.
	/// </summary>
	/// <exception cref="UnknownFunctionException">It is not that simple, so its code has to get into the method.</exception>
	private void RunOutline(ulong target, bool isTailCall)
	{
		if (context.Outlines.Find(target) is not { } outlined)
		{
			throw new UnknownFunctionException(target);
		}
		try
		{
			state = new OutlinedCode(context, outlined, memory, recorder, zeros).Run(state, target, isTailCall);
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			// The method is lifted again from the start, so it does not matter how far this has come.
			throw new UnknownFunctionException(target);
		}
	}

	/// <summary>
	/// Finds the method that a call means. If a function repeats the code of several methods and none of them fits, its own code says what
	/// it does.
	/// </summary>
	private CalleeResolution Resolve(CallSite site)
	{
		try
		{
			return services.Resolver.Resolve(site);
		}
		catch (StubException exception) when (!site.Originals.IsEmpty && exception.Reason is StubReason.AmbiguousCallee or StubReason.NoMatchingCallee or StubReason.GenericCode)
		{
			throw new UnknownFunctionException(site.Target);
		}
	}

	/// <summary>
	/// Calls a method through a pointer, or returns false if nothing is known about the pointer.
	/// </summary>
	private bool TryCallIndirectly(NativeInstruction instruction, bool isTailCall)
	{
		Term target = instruction.ReadTarget(terms, state, memory);
		if (indirectCalls.Find(target, GetArguments(isTailCall)) is not { } callee)
		{
			return false;
		}
		if (isTailCall)
		{
			entry.CheckReturnAddress(state);
		}
		Call((long)instruction.IP, callee.Method, callee.Arguments, callee.Evidence, callee.IsVirtual, isTailCall);
		return true;
	}

	/// <summary>
	/// Calls the method that a function looks for in the virtual table of an object, or returns false if it does anything else.
	/// </summary>
	private bool TryCallInvoker(long origin, ulong target, bool isTailCall)
	{
		// No compiler for ARM64 is known to make such functions.
		if (state.Registers.ReturnAddress is not null || context.Invokers.Find(target) is not { } graph)
		{
			return false;
		}
		NativeState inner = state.Clone();
		int stackPointer = inner.GetStackPointer();
		if (!isTailCall)
		{
			stackPointer -= inner.Registers.ReturnAddressSize;
			inner.Write(inner.Registers.StackPointer, terms.Subtract(inner.Read(inner.Registers.StackPointer), terms.Constant((UInt128)inner.Registers.ReturnAddressSize, 64)));
			inner.Frame.Store(stackPointer, terms.Runtime(new RuntimeValue(RuntimeValueKind.ReturnAddress, null, (ulong)origin), 64));
		}
		InvokerRun run = new(services, terms, graph, memory, indirectCalls);
		if (!run.TryRun(inner))
		{
			return false;
		}
		IndirectCallee callee = run.Callee;
		state = run.State;
		bool isJump = run.Call.FlowControl is FlowControl.IndirectBranch;
		if (isJump)
		{
			// The method returns to the caller of the function.
			Return(isTailCall);
			Call(origin, callee.Method, callee.Arguments, callee.Evidence, callee.IsVirtual, isTailCall);
			return true;
		}
		Call(origin, callee.Method, callee.Arguments, callee.Evidence, callee.IsVirtual, false);
		run.Finish(state);
		if (state.GetStackPointer() != stackPointer)
		{
			throw new StubException(StubReason.VirtualCall, "function that does not restore the stack");
		}
		Return(isTailCall);
		return true;

		void Return(bool isInCaller)
		{
			// After a jump to the function, its return is the one of the method, which comes later.
			if (!isInCaller)
			{
				state.Write(state.Registers.StackPointer, terms.Add(state.Read(state.Registers.StackPointer), terms.Constant((UInt128)state.Registers.ReturnAddressSize, 64)));
			}
		}
	}

	/// <summary>
	/// Replaces an object on the stack by one that was created from the same value.
	/// </summary>
	/// <remarks>
	/// For a call like <c>state.ToString()</c> on an enum, IL creates an object. IL2CPP writes its class, a lock that is no address and the
	/// value to the stack instead and passes that, because the method only reads the object while it runs.
	/// </remarks>
	private void FindBoxOnStack(long origin)
	{
		NativeRegister register = services.GetHelperRegister(0);
		if (NativeState.GetStackOffset(state.Read(register)) is not { } offset || state.Frame.FindVariable(offset, 1) is not null)
		{
			return;
		}
		if (state.Frame.Load(terms, offset, 8) is not { Kind: TermKind.TypeHandle, Tag: ManagedType { IsValueType: true, IsNullable: false } type }
			|| state.Frame.Load(terms, offset + 8, 8) is not { IsConstant: true } monitor || monitor.Value != ulong.MaxValue
			|| services.Types.GetLeaves(type) is not { } leaves)
		{
			return;
		}
		ImmutableArray<Term> values = memory.ReadLeaves(state, offset + ManagedMemory.BoxHeaderSize, leaves);
		foreach ((Term value, LayoutLeaf leaf) in values.Zip(leaves))
		{
			ValueRules.Check(value, leaf.Type);
		}
		state.Write(register, recorder.Box(origin, type, type.Kind is ManagedTypeKind.Struct ? terms.Aggregate(type, values) : values[0], services.Model.ObjectType));
	}

	/// <summary>
	/// Executes a function that only works on the stack of the method, or returns false if it does anything else. Only code for
	/// exceptions uses such functions.
	/// </summary>
	private bool TryCallStackFunction(long origin, ulong target)
	{
		if (graph.Handlers is null || context.StackFunctions is not { } functions)
		{
			return false;
		}
		NativeState inner = state.Clone();
		Term size = terms.Constant((UInt128)inner.Registers.ReturnAddressSize, 64);
		inner.Write(inner.Registers.StackPointer, terms.Subtract(inner.Read(inner.Registers.StackPointer), size));
		if (!size.IsZero)
		{
			inner.Frame.Store(inner.GetStackPointer(), terms.Runtime(new RuntimeValue(RuntimeValueKind.ReturnAddress, null, (ulong)origin), 64));
		}
		if (!functions.TryRun(target, terms, inner, memory))
		{
			return false;
		}
		inner.Write(inner.Registers.StackPointer, terms.Add(inner.Read(inner.Registers.StackPointer), size));
		state = inner;
		return true;
	}

	/// <summary>
	/// The objects on which the method has certainly called no constructor so far, in the order in which it got them.
	/// </summary>
	/// <remarks>
	/// A later block does not know what the ways to it have done with the objects of earlier blocks and with <c>this</c>.
	/// </remarks>
	private ImmutableArray<Term> GetUnconstructed()
	{
		List<Term> result = isStart && method.IsInstanceConstructor ? [terms.Argument(0, method.ArgumentTypes[0])] : [];
		foreach (Effect effect in recorder.Effects)
		{
			if (effect.Kind is EffectKind.Allocate)
			{
				result.Add(effect.Result!);
			}
			else if (effect.Kind is EffectKind.Call && effect.Method!.IsInstanceConstructor)
			{
				result.Remove(effect.Arguments[0]);
			}
		}
		return [.. result];
	}

	/// <summary>
	/// What the method passes to a callee at this point.
	/// </summary>
	private CallArguments GetArguments(bool isTailCall)
	{
		return new CallArguments(terms, state, memory, state.GetStackPointer() - (isTailCall ? 0 : state.Registers.ReturnAddressSize));
	}

	/// <summary>
	/// Calls a method that is known.
	/// </summary>
	private void Call(long origin, ManagedMethod callee, ImmutableArray<Term> values, CalleeEvidence evidence, bool isVirtual, bool isTailCall)
	{
		if (isVirtual && recorder.FindBoxed(values[0]) is { } boxed && VirtualMethods.FindImplementation(services.Model, callee, boxed) is { Owner.Kind: ManagedTypeKind.Reference } inherited)
		{
			(callee, isVirtual) = (inherited, false);
		}
		values = FindVariables(origin, callee, values);
		for (int i = 0; i < values.Length; i++)
		{
			CheckValue(values[i], callee.ArgumentTypes[i]);
		}
		ManagedType returnType = callee.ReturnType;
		ValueRules.CheckSupported(returnType);
		CallArguments arguments = GetArguments(isTailCall);
		MethodPlacement placement = services.Convention.GetPlacement(callee);
		int? returnBuffer = arguments.ReadReturnBuffer(placement);
		CheckReturnBuffer(returnBuffer, callee, values);
		ImmutableArray<(int Offset, int Size)> copies = arguments.FindCopies(placement);
		Term? result;
		if (NumberMethods.Find(callee) is { } number)
		{
			result = terms.FloatFunction(number, values);
		}
		else
		{
			result = isVirtual ? recorder.VirtualCall(origin, callee, values, evidence) : recorder.Call(origin, callee, values, evidence, neverThrows: exceptions is not null && exceptions.IsUnprotected() && context.NeverThrows(callee));
		}
		services.Clobber(terms, state, isTailCall ? 0 : MethodEntry.GetArgumentSize(services.Convention, placement));
		foreach ((int offset, int size) in copies)
		{
			memory.Forget(state, offset, size);
		}
		if (result is not null)
		{
			SetResult(origin, placement, returnBuffer, result, returnType);
		}
	}

	/// <summary>
	/// The arguments of a call, in which the addresses of places on the stack are those of variables.
	/// </summary>
	private ImmutableArray<Term> FindVariables(long origin, ManagedMethod callee, ImmutableArray<Term> arguments)
	{
		if (!arguments.Any(a => NativeState.GetStackOffset(a) is not null))
		{
			return arguments;
		}
		Term[] values = [.. arguments];
		// If one variable is passed twice, it has a value as soon as one of the parameters needs it.
		FindVariables(false);
		FindVariables(true);
		for (int i = 0; i < values.Length; i++)
		{
			if (values[i] != arguments[i])
			{
				memory.CheckVariable(state, arguments[i], values[i]);
			}
		}
		if (AddressHolders.CanKeepArguments(callee))
		{
			state.Frame.ExposeVariables();
		}
		return [.. values];

		void FindVariables(bool isAssigned)
		{
			for (int i = 0; i < values.Length; i++)
			{
				if (callee.ArgumentTypes[i] is { Kind: ManagedTypeKind.ByReference, ElementType: { } element }
					&& NativeState.GetStackOffset(values[i]) is { } offset
					&& ParameterRules.IsAssignedFirst(callee, i) == isAssigned)
				{
					values[i] = memory.GetVariableAddress(state, (ulong)origin, offset, element, isAssigned);
				}
			}
		}
	}

	/// <summary>
	/// Makes sure that a callee cannot see the place of its return value while it still runs.
	/// </summary>
	private void CheckReturnBuffer(int? returnBuffer, ManagedMethod callee, ImmutableArray<Term> values)
	{
		if (returnBuffer is { } offset
			&& state.Frame.FindVariable(offset, structures.GetSize(callee.ReturnType)) is { } variable
			&& (state.Frame.AreVariablesExposed || VariableUse.Find(callee, values).CanChange((int)context.Variables.GetAddress(variable).Value)))
		{
			throw new StubException(StubReason.StackAddressEscapes, "return value in the place of an argument");
		}
	}

	/// <summary>
	/// Puts the return value of a call where the callee does.
	/// </summary>
	private void SetResult(long origin, MethodPlacement placement, int? returnBuffer, Term result, ManagedType type)
	{
		if (returnBuffer is { } offset)
		{
			memory.WriteStructure(state, (ulong)origin, offset, result, type);
			if (placement.ReturnsBufferAddress)
			{
				state.Write(state.Registers.Result, terms.Add(terms.StackPointer(), terms.SignedConstant(offset, 64)));
			}
			return;
		}
		foreach (PlacedPiece piece in placement.ReturnPieces)
		{
			state.WriteLow(piece.Location.Register, type.Kind is ManagedTypeKind.Struct ? structures.GetBytes(result, type, piece.ValueOffset, piece.Size) : result);
		}
	}

	/// <summary>
	/// Refuses a value that is not one of a type, or a structure of which a part is not one.
	/// </summary>
	private void CheckValue(Term value, ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct || ValueRules.IsMetadataHandle(value, type))
		{
			ValueRules.Check(value, type);
			return;
		}
		ImmutableArray<LayoutLeaf> leaves = structures.GetLeaves(type);
		for (int i = 0; i < leaves.Length; i++)
		{
			ValueRules.Check(terms.Member(value, i, leaves[i].Type), leaves[i].Type);
		}
	}

	/// <summary>
	/// Calls a function of the C library that computes a number and does nothing else.
	/// </summary>
	private void Compute(NativeNumberFunction function)
	{
		// Both conventions pass the first two floating-point numbers and return one in these registers.
		ImmutableArray<Term> operands = [.. Enumerable.Range(0, function.OperandCount).Select(i => terms.Truncate(state.Read(NativeRegister.Vector(i)), function.Width))];
		foreach (Term operand in operands)
		{
			ValueRules.CheckExpressible(operand);
		}
		services.Clobber(terms, state, 0);
		state.WriteLow(state.Registers.VectorResult, terms.FloatFunction(function.Function, operands));
	}

	/// <summary>
	/// Creates an array.
	/// </summary>
	private Term AllocateArray(long origin, ManagedType type)
	{
		Term length = terms.Truncate(services.GetHelperArgument(state, 1), 32);
		ValueRules.CheckExpressible(length);
		return type.IsArray ? recorder.AllocateArray(origin, type, length) : throw new StubException(StubReason.ArrayAccess, type.ToString());
	}

	/// <summary>
	/// Creates an object from a value, which the generated code always puts on its own stack first.
	/// </summary>
	private Term Box(long origin, ManagedType type)
	{
		if (type.Kind is ManagedTypeKind.Reference || services.Types.GetLeaves(type) is not { } leaves
			|| NativeState.GetStackOffset(services.GetHelperArgument(state, 1)) is not { } offset)
		{
			throw new StubException(StubReason.Boxing, type.ToString());
		}
		ImmutableArray<Term> values = memory.ReadLeaves(state, offset, leaves);
		foreach ((Term value, LayoutLeaf leaf) in values.Zip(leaves))
		{
			ValueRules.Check(value, leaf.Type);
		}
		return recorder.Box(origin, type, type.Kind is ManagedTypeKind.Struct ? terms.Aggregate(type, values) : values[0], services.Model.ObjectType);
	}

	/// <summary>
	/// Exchanges a reference in a field, which generated code does without a call of
	/// <see cref="Interlocked.CompareExchange{T}(ref T, T, T)"/>. The type of the field decides about the type argument, because C# passes
	/// the field by reference.
	/// </summary>
	private void CompareExchange(long origin, Term address)
	{
		if (memory.Addresses.FindReference(address) is not ({ } location, { } type) || services.Model.GetCompareExchange(type) is not { } exchange)
		{
			throw new StubException(StubReason.UnknownNativeFunction, "exchange of a reference in an unknown place");
		}
		if (exchange.Definition == method.Definition)
		{
			// This is the code of the method itself, and a call of it would never end.
			throw new StubException(StubReason.UnknownNativeFunction, "exchange of a reference");
		}
		Call(origin, exchange, [location, services.GetHelperArgument(state, 1), services.GetHelperArgument(state, 2)], CalleeEvidence.RuntimeFunction, false, false);
	}

	/// <summary>
	/// Calls the function of the runtime behind <c>typeof</c>, which is all that is left of <see cref="Type.GetTypeFromHandle"/> if the
	/// native compiler has put it into the method. It only does something else for a handle that is null.
	/// </summary>
	private Term GetTypeObject(long origin, Term argument)
	{
		if (FindObject(argument) is { } instance && services.Model.GetTypeOfObject is { } getType && getType != method)
		{
			return recorder.Call(origin, getType, [instance], CalleeEvidence.RuntimeFunction)!;
		}
		return FindToken(argument) is { } token && services.Model.GetTypeFromHandle is { } fromHandle
			? recorder.Call(origin, fromHandle, [terms.Aggregate(fromHandle.ArgumentTypes[0], [token])], CalleeEvidence.RuntimeFunction)!
			: throw new StubException(StubReason.UnknownNativeFunction, "object of a type that is not constant");
	}

	/// <summary>
	/// The type at an address: a type itself, or the one that a class contains.
	/// </summary>
	private Term? FindToken(Term address)
	{
		return address.Kind is TermKind.TypeToken ? address
			: FindClass(address) is { Kind: TermKind.TypeHandle, Tag: ManagedType type } ? terms.TypeToken(type)
			: null;
	}

	/// <summary>
	/// The object whose class contains the type at an address, or null if it is another address.
	/// </summary>
	private Term? FindObject(Term address)
	{
		return FindClass(address) is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectClass, Subject: Term instance } } ? instance : null;
	}

	/// <summary>
	/// The class that contains the type at an address, or null if it is another address.
	/// </summary>
	private Term? FindClass(Term address)
	{
		return address.Kind is TermKind.Linear && address.Arguments is [Term type]
			&& services.Layout.TryGet(RuntimeOffset.ClassType, out int offset) && ManagedMemory.Split(address).Offset == offset
			? type
			: null;
	}

	/// <summary>
	/// Calls a function of the runtime.
	/// </summary>
	private void CallHelper(long origin, RuntimeHelper helper)
	{
		Term argument = services.GetHelperArgument(state, 0);
		Term? result = null;
		switch (helper.Role)
		{
			case HelperRole.InitializeMetadata:
				// One of the variants returns the handle. Nobody reads the register after the other one.
				result = memory.MarkLoaded(argument);
				break;
			case HelperRole.InitializeMethodMetadata:
				memory.MarkListLoaded(argument);
				break;
			case HelperRole.InitializeClass:
				recorder.InitializeClass(origin, GetClass(argument));
				break;
			case HelperRole.PrepareClass:
				result = terms.TypeHandle(GetClass(argument));
				break;
			case HelperRole.SetUpClass:
				GetClass(argument);
				break;
			case HelperRole.PrepareMethod:
				if (argument.Kind is not TermKind.MethodHandle)
				{
					throw new StubException(StubReason.NotExpressible, "method that is not constant");
				}
				break;
			case HelperRole.AllocateObject:
				ManagedType type = GetClass(argument);
				result = type.Kind is ManagedTypeKind.Reference ? recorder.Allocate(origin, type) : throw new StubException(StubReason.Boxing);
				break;
			case HelperRole.AllocateArray:
				result = AllocateArray(origin, GetClass(argument));
				break;
			case HelperRole.Box:
				result = Box(origin, GetClass(argument));
				break;
			case HelperRole.CompareExchange:
				CompareExchange(origin, argument);
				return;
			case HelperRole.GetClass:
				result = argument is { Kind: TermKind.TypeToken, Tag: ManagedType named }
					? terms.TypeHandle(named)
					: throw new StubException(StubReason.UnknownNativeFunction, "class of a type that is not constant");
				break;
			case HelperRole.GetTypeObject:
				result = GetTypeObject(origin, argument);
				break;
			case HelperRole.IsInstance:
				result = services.TryTestInstance(terms, state) ?? throw new StubException(StubReason.TypeTest);
				break;
			case HelperRole.IsAssignableFrom:
				Term isInstance = services.TryTestClass(terms, state) ?? throw new StubException(StubReason.TypeTest, "comparison of two classes");
				services.Clobber(terms, state, 0);
				state.WriteLow(state.Registers.Result, terms.ZeroExtend(isInstance, 8));
				return;
			case HelperRole.CastClass:
				ValueRules.Check(argument, services.Model.ObjectType);
				recorder.CheckCast(origin, argument, GetClass(services.GetHelperArgument(state, 1)));
				result = argument;
				break;
			case HelperRole.Unbox:
				result = terms.Add(argument, terms.Constant(ManagedMemory.BoxHeaderSize, 64));
				break;
			case HelperRole.CheckNull:
				ValueRules.CheckExpressible(argument);
				recorder.CheckNotNull(origin, argument.IsReference ? argument : throw new StubException(StubReason.NotExpressible, "null check of a number"));
				break;
			case HelperRole.MemoryBarrier:
				recorder.MemoryBarrier(origin);
				break;
			case HelperRole.BeginCatch:
				result = context.HandlerFrames.GetValueAddress(state, argument);
				break;
			case HelperRole.EndCatch:
				context.HandlerFrames.EndHandler(state);
				break;
			case HelperRole.AllocateWrapper:
				result = context.HandlerFrames.Allocate(state, argument);
				break;
			case HelperRole.WriteBarrier:
				// Some variants take the address first, others the object that contains it.
				// A later block does not know what the ways to it have stored.
				if (isStart && !memory.CanHaveBarrier(argument) && !memory.CanHaveBarrier(services.GetHelperArgument(state, 1)))
				{
					throw new StubException(StubReason.UnknownNativeFunction, "write barrier without a store");
				}
				break;
			case HelperRole.CopyMemory:
				memory.Copy(state, (ulong)origin, argument, services.GetHelperArgument(state, 1), GetSize(services.GetHelperArgument(state, 2)));
				result = argument;
				break;
			case HelperRole.FillMemory:
				Term filling = terms.Truncate(services.GetHelperArgument(state, 1), 8);
				memory.Fill(state, (ulong)origin, argument, filling, GetSize(services.GetHelperArgument(state, 2)));
				result = argument;
				break;
			case HelperRole.ProbeStack:
				state.Flags = NativeFlags.CreateUndefined(terms);
				return;
			default:
				throw Refuse(helper.Role);
		}
		services.Clobber(terms, state, 0);
		if (result is not null)
		{
			state.Write(state.Registers.Result, result);
		}
	}

	/// <summary>
	/// The number of bytes that a function of the runtime copies or fills.
	/// </summary>
	private static int GetSize(Term argument)
	{
		return argument.IsConstant && argument.Value <= MaximumCopySize ? (int)argument.Value : throw new StubException(StubReason.StructValue, "copy of unknown size");
	}

	private static ManagedType GetClass(Term argument)
	{
		ValueRules.CheckExpressible(argument);
		return argument is { Kind: TermKind.TypeHandle, Tag: ManagedType type } ? type : throw new StubException(StubReason.NotExpressible, "class that is not constant");
	}

	private static StubException Refuse(HelperRole role)
	{
		return role switch
		{
			HelperRole.FindInterfaceMethod => new StubException(StubReason.VirtualCall),
			_ when ThrowBlocks.IsThrow(role) => new StubException(StubReason.Throw),
			_ => new StubException(StubReason.UnknownNativeFunction, role.ToString()),
		};
	}

	/// <summary>
	/// Returns the value in the return register, cut down to the return type.
	/// </summary>
	private BlockFlow Return()
	{
		if (method.ReturnType.Kind is ManagedTypeKind.Void)
		{
			return new BlockFlow(BlockExitKind.Return, null, []);
		}
		while (entry.ReturnBuffer is { } buffer && state.Frame.FindVariable(buffer, structures.GetSize(method.ReturnType)) is { } variable)
		{
			memory.Release(state, variable);
		}
		Term value = entry.ReadReturnValue(state);
		if (method.ReturnType is { Kind: ManagedTypeKind.ByReference, ElementType: { } element })
		{
			value = memory.Addresses.Find(value, element) ?? throw new StubException(StubReason.UntypedMemory, "address of another type");
		}
		CheckValue(value, method.ReturnType);
		return new BlockFlow(BlockExitKind.Return, value, []);
	}
}
