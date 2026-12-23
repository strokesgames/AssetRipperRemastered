using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Decides whether <c>MoveNext</c> does the same as an iterator that has the code between its states as its source.
/// </summary>
/// <remarks>
/// <para>
/// The decompiler puts <c>yield return</c> back by the look of the code. It takes a store to <c>&lt;&gt;2__current</c> as the value, goes on
/// at the case of the next state, and drops everything that has to do with the state. It does not see whether that changes something: a
/// local that keeps the state would have no value, and an iterator that ends without saying so in its state would run on. So this follows
/// all ways through the method and allows only what is right after that step.
/// </para>
/// <para>
/// The method starts by going to the case of its state. There, nothing that can throw or that others can see comes before the state is
/// set to -1. A value is directly followed by the number of its state and <c>return true</c>, and <c>return false</c> only comes while the
/// state is -1. In a <c>try</c> block with a <c>finally</c> block, the state has the number of that block instead, see
/// <see cref="IteratorBlocks"/>. No local has a value from before, because the locals of an iterator live on where those of <c>MoveNext</c> start again.
/// </para>
/// </remarks>
internal sealed class IteratorFlow
{
	/// <summary>
	/// The first instruction of the method of a <c>finally</c> block behind the store of the state.
	/// </summary>
	private const int FinallyStart = 3;

	private readonly IteratorClass iterator;
	private readonly CilMethodBody body;
	private readonly IlCode code;
	private readonly Dictionary<(int Instruction, IteratorMode Mode, int State), IteratorFacts> known = [];
	private readonly Queue<(int Instruction, IteratorMode Mode, int State)> open = [];
	private readonly HashSet<string> fields;
	private readonly IteratorBlocks blocks = new();

	/// <summary>
	/// Whether the code is a <c>finally</c> block and not <c>MoveNext</c>.
	/// </summary>
	private readonly bool isFinally;

	/// <summary>
	/// The number of <c>try</c> blocks that are around the whole iterator.
	/// </summary>
	private readonly int outerRegions;

	/// <summary>
	/// The state that the iterator has at the current instruction: the number of its block while it runs or has a value, or the one that
	/// it was called in.
	/// </summary>
	private int current;
	private readonly Dictionary<int, int> resumed = [];
	private readonly HashSet<int> states = [];
	private readonly HashSet<int> nextStates = [];
	private readonly HashSet<int> stateLocals = [];
	private readonly HashSet<int> objectLocals = [];
	private string? problem;

	private IteratorFlow(IteratorClass iterator, IlCode code, HashSet<string> fields, bool isFinally, int outerRegions)
	{
		this.outerRegions = outerRegions;
		this.fields = fields;
		this.isFinally = isFinally;
		this.iterator = iterator;
		this.code = code;
		body = code.Body;
	}

	/// <summary>
	/// Describes the first thing that would be different in an iterator, or returns null.
	/// </summary>
	/// <param name="iterator">The class of the iterator.</param>
	/// <param name="tryBlocks">The <c>try</c> blocks with a <c>finally</c> block, or null if they are not known because of another problem.</param>
	public static string? FindProblem(IteratorClass iterator, out IteratorBlocks? tryBlocks)
	{
		tryBlocks = null;
		if (iterator.Dispose?.CilMethodBody is not { } disposeBody)
		{
			return "it cannot be disposed";
		}
		CilMethodBody body = iterator.MoveNext.CilMethodBody!;
		IlCode code = new(body, true);
		bool isFramed = IteratorFrameRules.IsFramed(iterator, code);
		if (body.ExceptionHandlers.Any(h => h.HandlerType is CilExceptionHandlerType.Fault or CilExceptionHandlerType.Filter) && !isFramed)
		{
			return "it has a handler that C# does not have";
		}
		if (body.ExceptionHandlers.Count > 0 && !IteratorFrameRules.HasPlainReturns(code))
		{
			return "it returns out of a try block in another way";
		}
		if (FindReference(body) is { } reference)
		{
			return reference;
		}
		HashSet<string> fields = [];
		IteratorFlow flow = new(iterator, code, fields, false, isFramed ? 1 : 0);
		foreach (int block in iterator.InnerStates)
		{
			if (GetOuter(iterator, block) is { } outer)
			{
				flow.blocks.SetOuter(block, outer);
			}
		}
		if ((flow.Run(0, IteratorMode.Entry, 0) ?? flow.FindUnknown() ?? flow.blocks.FindProblem() ?? HoistedObjects.FindProblem(iterator, code, flow.resumed)) is { } problem)
		{
			return problem;
		}
		foreach (int block in flow.blocks.Used)
		{
			if (!isFramed)
			{
				return "nothing disposes it after an exception";
			}
			CilMethodBody last = iterator.FindFinally(block)!.CilMethodBody!;
			if ((FindReference(last) ?? (last.ExceptionHandlers.Count > 0 ? "a finally block has exception handlers" : null) ?? new IteratorFlow(iterator, new IlCode(last), fields, true, 0).Run(FinallyStart, IteratorMode.Running, IteratorBlocks.Outside)) is { } inner)
			{
				return inner;
			}
		}
		if (FindWrongDisposal(iterator, new IlCode(disposeBody, true), flow.blocks) is { } wrong)
		{
			return wrong;
		}
		if (iterator.FindUnknownField(fields) is { } field)
		{
			return $"nobody knows where {field} gets its value";
		}
		tryBlocks = flow.blocks;
		return VariableRules.FindProblem(iterator, code, flow.resumed, flow.blocks, fields);
	}

	/// <summary>
	/// Describes a local that an iterator cannot have, or returns null.
	/// </summary>
	private static string? FindReference(CilMethodBody body)
	{
		return body.LocalVariables.FirstOrDefault(l => l.VariableType is ByReferenceTypeSignature or PointerTypeSignature) is { } reference ? $"local {reference.Index} is a reference to a place" : null;
	}

	/// <summary>
	/// The state that the method of a <c>finally</c> block stores before it does anything else, or null.
	/// </summary>
	private static int? GetOuter(IteratorClass iterator, int block)
	{
		return iterator.FindFinally(block)?.CilMethodBody?.Instructions is [CilInstruction self, CilInstruction number, CilInstruction store, ..]
			&& self.IsLdarg() && number.IsLdcI4() && store.OpCode.Code is CilCode.Stfld && IteratorClass.IsState(iterator.GetField(store))
				? number.GetLdcI4Constant()
				: null;
	}

	/// <summary>
	/// Describes a state in which <c>Dispose</c> does not run the block that the iterator is in, or returns null.
	/// </summary>
	private static string? FindWrongDisposal(IteratorClass iterator, IlCode code, IteratorBlocks blocks)
	{
		if (!blocks.Used.Any())
		{
			return null;
		}
		int last = blocks.Places.Keys.Max() + 1;
		IEnumerable<(int State, int Block)> states = blocks.Places.Select(p => (p.Key, p.Value)).Concat(blocks.Used.Select(b => (b, b))).Concat([(IteratorBlocks.Outside, IteratorBlocks.Outside), (-2, IteratorBlocks.Outside), (last, IteratorBlocks.Outside)]);
		foreach ((int state, int block) in states)
		{
			if (IteratorDisposal.Run(iterator, code, state) is not { } called || !called.SequenceEqual(blocks.GetAround(block)))
			{
				return $"Dispose does something else in state {state}";
			}
		}
		return null;
	}

	private string? Run(int start, IteratorMode mode, int state)
	{
		current = state;
		Reach(start, mode, IteratorFacts.Empty);
		while (problem is null && open.TryDequeue(out (int Instruction, IteratorMode Mode, int State) next))
		{
			current = next.State;
			Follow(next.Instruction, next.Mode, known[next]);
		}
		return problem;
	}

	/// <summary>
	/// Describes something that only the whole method shows, or returns null.
	/// </summary>
	private string? FindUnknown()
	{
		foreach (int state in nextStates.Except(states))
		{
			return $"there is no case for state {state}";
		}
		foreach (int local in objectLocals.Concat(stateLocals))
		{
			if (body.Instructions.Count(i => i.IsStloc() && i.GetLocalVariable(body.LocalVariables).Index == local) != 1)
			{
				return $"local {local} gets another value";
			}
		}
		return null;
	}

	/// <summary>
	/// Notes that a way leads to an instruction.
	/// </summary>
	private void Reach(int instruction, IteratorMode mode, IteratorFacts facts)
	{
		(int, IteratorMode, int) place = (instruction, mode, current);
		if (!known.TryGetValue(place, out IteratorFacts? before))
		{
			known.Add(place, facts);
			open.Enqueue(place);
		}
		else if (before.Join(facts) is not { } joined)
		{
			Fail(instruction, "is reached with different values on the stack");
		}
		else if (!joined.IsSameAs(before))
		{
			known[place] = joined;
			open.Enqueue(place);
		}
	}

	private void Fail(int instruction, string text)
	{
		problem ??= $"instruction {instruction} {text}";
	}

	/// <summary>
	/// Follows the code from an instruction to the next branch.
	/// </summary>
	private void Follow(int start, IteratorMode mode, IteratorFacts facts)
	{
		Stack<IteratorValue> stack = new(facts.Stack);
		for (int i = start; problem is null; i++)
		{
			if (i == code.Instructions.Length)
			{
				Fail(i - 1, "is the last one and goes on");
				return;
			}
			if (mode is IteratorMode.Running or IteratorMode.Yielding && current < 0)
			{
				blocks.Visit(i, current);
			}
			CilInstruction instruction = code.Instructions[i];
			ImmutableArray<int> targets = code.GetTargets(i);
			if (code.Regions.GetPlace(i).Length > outerRegions)
			{
				if (mode is not IteratorMode.Running)
				{
					// C# allows no yield return there, and the decompiler looks for the states outside.
					Fail(i, $"is in a try block while the iterator is {mode}");
					return;
				}
				ReachHandlers(i, facts);
			}
			switch (instruction.OpCode.FlowControl)
			{
				case CilFlowControl.Return when instruction.OpCode.Code is CilCode.Endfinally:
					foreach (int next in code.GetSuccessors(i))
					{
						Reach(next, mode, facts with { Stack = [] });
					}
					return;
				case CilFlowControl.Return:
					Return(i, mode, stack);
					return;
				case CilFlowControl.Throw:
					CheckEffect(i, mode, stack.TryPop(out IteratorValue exception) ? [exception] : []);
					return;
				case CilFlowControl.Branch when instruction.IsBranch() && mode is not IteratorMode.Yielding:
					bool isLeave = instruction.OpCode.Code is CilCode.Leave or CilCode.Leave_S;
					// A finally block of the source can come first.
					Reach(isLeave ? code.GetSuccessors(i)[0] : targets[0], mode, facts with { Stack = isLeave ? [] : [.. stack.Reverse()] });
					return;
				case CilFlowControl.ConditionalBranch when mode is IteratorMode.Entry:
					Choose(i, targets, facts, stack);
					return;
				case CilFlowControl.ConditionalBranch when mode is IteratorMode.Resumed or IteratorMode.Running:
					if (Pop(instruction, stack).Any(IsHidden))
					{
						break;
					}
					foreach (int target in targets.Append(i + 1))
					{
						Reach(target, mode, facts with { Stack = [.. stack.Reverse()] });
					}
					return;
				case CilFlowControl.Next or CilFlowControl.Call or CilFlowControl.Meta:
					(mode, facts) = Step(i, mode, facts, stack);
					continue;
			}
			Fail(i, $"branches while the iterator is {mode}");
		}
	}

	/// <summary>
	/// Notes that an exception can lead from an instruction to the handlers of the blocks that it is in.
	/// </summary>
	private void ReachHandlers(int instruction, IteratorFacts facts)
	{
		foreach (IlPart part in code.Regions.GetPlace(instruction).Where(p => p.IsBlock).Skip(outerRegions))
		{
			foreach (IlClause clause in code.Regions.All[part.Region].Clauses)
			{
				Reach(clause.Start, IteratorMode.Running, facts with { Stack = clause.Kind is IlClauseKind.Catch ? [default] : [] });
			}
		}
	}

	/// <summary>
	/// Follows a comparison of the state or a switch over it. Everything that is not a case of its own does nothing.
	/// </summary>
	private void Choose(int index, ImmutableArray<int> targets, IteratorFacts facts, Stack<IteratorValue> stack)
	{
		ImmutableArray<IteratorValue> operands = Pop(code.Instructions[index], stack);
		IteratorValue value = operands[^1];
		CilCode opCode = code.Instructions[index].OpCode.Code;
		// A comparison of the state with a number is a value of its own.
		value = (opCode, value.Kind, operands) switch
		{
			(CilCode.Beq or CilCode.Beq_S or CilCode.Bne_Un or CilCode.Bne_Un_S, IteratorValueKind.State, [{ Kind: IteratorValueKind.Number, Number: int number }, _]) => new IteratorValue(IteratorValueKind.IsState, unchecked(number + value.Number)),
			(CilCode.Brtrue or CilCode.Brtrue_S or CilCode.Brfalse or CilCode.Brfalse_S, IteratorValueKind.State, _) => new IteratorValue(IteratorValueKind.IsNotState, value.Number),
			_ => value,
		};
		bool jumpsIfTrue = opCode is CilCode.Beq or CilCode.Beq_S or CilCode.Brtrue or CilCode.Brtrue_S;
		if (stack.Count > 0 || (value.Kind is not (IteratorValueKind.IsState or IteratorValueKind.IsNotState) && !(opCode is CilCode.Switch && value.Kind is IteratorValueKind.State)))
		{
			Fail(index, "decides something else than the state");
			return;
		}
		if (opCode is CilCode.Switch)
		{
			for (int i = 0; i < targets.Length; i++)
			{
				Resume(targets[i], unchecked(i + value.Number), facts);
			}
			Reach(index + 1, IteratorMode.Entry, facts);
			return;
		}
		bool isCaseBehindJump = jumpsIfTrue == value.Kind is IteratorValueKind.IsState;
		Resume(isCaseBehindJump ? targets[0] : index + 1, value.Number, facts);
		Reach(isCaseBehindJump ? index + 1 : targets[0], IteratorMode.Entry, facts);
	}

	/// <summary>
	/// Notes where the iterator goes on in a state.
	/// </summary>
	private void Resume(int instruction, int state, IteratorFacts facts)
	{
		states.Add(state);
		resumed.TryAdd(state, instruction);
		int before = current;
		if (ReturnsFalse(instruction))
		{
			// If there is nothing left to do, it does not matter that the state stays as it is.
			blocks.Resume(instruction, state, IteratorBlocks.Outside, false);
			Reach(instruction, IteratorMode.Entry, facts);
		}
		else
		{
			current = state;
			Reach(instruction, IteratorMode.Resumed, facts);
		}
		current = before;
	}

	/// <summary>
	/// Whether the method returns false from an instruction on without doing anything else.
	/// </summary>
	private bool ReturnsFalse(int instruction)
	{
		int? value = null;
		Dictionary<int, int?> numbers = [];
		for (int i = 0; i < code.Instructions.Length && instruction < code.Instructions.Length; i++)
		{
			CilInstruction next = code.Instructions[instruction++];
			if (next.IsLdcI4())
			{
				value = next.GetLdcI4Constant();
			}
			else if (next.IsStloc())
			{
				numbers[next.GetLocalVariable(body.LocalVariables).Index] = value;
			}
			else if (next.IsLdloc())
			{
				value = numbers.GetValueOrDefault(next.GetLocalVariable(body.LocalVariables).Index);
			}
			else if (next.OpCode.Code is CilCode.Br or CilCode.Br_S or CilCode.Leave or CilCode.Leave_S)
			{
				instruction = code.GetTargets(instruction - 1)[0];
			}
			else if (next.OpCode.Code is not CilCode.Nop)
			{
				return next.OpCode.Code is CilCode.Ret && value == 0;
			}
		}
		return false;
	}

	private void Return(int index, IteratorMode mode, Stack<IteratorValue> stack)
	{
		if (isFinally)
		{
			if (mode is not IteratorMode.Running || stack.Count > 0)
			{
				Fail(index, $"ends a finally block while the iterator is {mode}");
			}
			return;
		}
		bool isRight = stack.TryPop(out IteratorValue value) && stack.Count == 0 && mode switch
		{
			IteratorMode.Yielded => value.KnownNumber == 1,
			IteratorMode.Running => value.KnownNumber == 0 && current == IteratorBlocks.Outside,
			IteratorMode.Entry => value.KnownNumber == 0 && states.Count > 0,
			_ => false,
		};
		if (!isRight)
		{
			Fail(index, $"returns {value.KnownNumber?.ToString() ?? "a value"} while the iterator is {mode}");
		}
	}

	/// <summary>
	/// Follows an instruction that does not branch.
	/// </summary>
	private (IteratorMode Mode, IteratorFacts Facts) Step(int index, IteratorMode mode, IteratorFacts facts, Stack<IteratorValue> stack)
	{
		CilInstruction instruction = code.Instructions[index];
		if (instruction.IsLdcI4())
		{
			stack.Push(new IteratorValue(IteratorValueKind.Number, instruction.GetLdcI4Constant()));
			return (mode, facts);
		}
		if (instruction.IsStloc())
		{
			IteratorValue value = Pop(instruction, stack)[0];
			int target = instruction.GetLocalVariable(body.LocalVariables).Index;
			if (value is { Kind: IteratorValueKind.State, Number: 0 } or { Kind: IteratorValueKind.Object })
			{
				(value.Kind is IteratorValueKind.State ? stateLocals : objectLocals).Add(target);
				return (mode, facts.Assign(target, null));
			}
			if (value.Kind is not (IteratorValueKind.Other or IteratorValueKind.Number) || (mode is not (IteratorMode.Resumed or IteratorMode.Running) && value.KnownNumber is null) || mode is IteratorMode.Yielding)
			{
				Fail(index, $"keeps something in a local while the iterator is {mode}");
			}
			return (mode, facts.Assign(target, value.KnownNumber));
		}
		if (instruction.IsLdloc())
		{
			int local = instruction.GetLocalVariable(body.LocalVariables).Index;
			if (!facts.Assigned.Contains(local))
			{
				Fail(index, $"reads local {local} before it has a value");
			}
			if (stateLocals.Contains(local))
			{
				if (mode is not IteratorMode.Entry)
				{
					Fail(index, $"reads the state while the iterator is {mode}");
				}
				stack.Push(new IteratorValue(IteratorValueKind.State));
				return (mode, facts);
			}
			stack.Push(facts.Numbers.TryGetValue(local, out int number) ? new IteratorValue(IteratorValueKind.Number, number) : default);
			return (mode, facts);
		}
		switch (instruction.OpCode.Code)
		{
			case CilCode.Nop:
				return (mode, facts);
			// The method has no other argument than its object.
			case CilCode.Ldarg_0 or CilCode.Ldarg or CilCode.Ldarg_S:
				stack.Push(new IteratorValue(IteratorValueKind.States));
				return (mode, facts);
			case CilCode.Ldloca or CilCode.Ldloca_S:
				stack.Push(new IteratorValue(IteratorValueKind.Local, instruction.GetLocalVariable(body.LocalVariables).Index));
				return (mode, facts);
			case CilCode.Dup:
				stack.Push(stack.TryPeek(out IteratorValue top) ? top : default);
				return (mode, facts);
			case CilCode.Ldfld or CilCode.Ldflda when stack.TryPeek(out IteratorValue container) && container.Kind is IteratorValueKind.States:
				stack.Pop();
				stack.Push(Load(index, mode, instruction));
				return (mode, facts);
			case CilCode.Stfld when stack.Count >= 2 && stack.ElementAt(1).Kind is IteratorValueKind.States:
				return (Store(index, mode, instruction, Pop(instruction, stack)[0], stack), facts);
			// The decompiler does not know the other instruction for a call here, and no compiler uses it for a private method.
			case CilCode.Call when !isFinally && stack.Count == 1 && stack.Peek().Kind is IteratorValueKind.States && instruction.Operand is IMethodDescriptor callee && iterator.GetFinallyState(callee) is { } block:
				stack.Pop();
				return (Leave(index, mode, block), facts);
			case CilCode.Initobj when stack.TryPeek(out IteratorValue variable) && variable.Kind is IteratorValueKind.Local:
				stack.Pop();
				return (mode, facts.Assign(variable.Number, null));
		}
		ImmutableArray<IteratorValue> operands = Pop(instruction, stack);
		if (mode is IteratorMode.Entry && FindStateValue(instruction.OpCode.Code, operands) is { } result)
		{
			stack.Push(result);
			return (mode, facts);
		}
		if (!IsHarmless(instruction, operands))
		{
			CheckEffect(index, mode, operands);
		}
		else if (mode is not (IteratorMode.Resumed or IteratorMode.Running) || operands.Any(IsHidden))
		{
			Fail(index, $"computes something while the iterator is {mode}");
		}
		facts = UseLocals(index, facts, instruction, operands);
		for (int i = 0; i < instruction.GetStackPushCount(); i++)
		{
			// The address of a part of a variable of the object is still a place in it.
			stack.Push(instruction.OpCode.Code is CilCode.Ldflda ? operands[0] : default);
		}
		return (mode, facts);
	}

	/// <summary>
	/// What a computation says about the state, or null if it is about something else.
	/// </summary>
	private static IteratorValue? FindStateValue(CilCode opCode, ImmutableArray<IteratorValue> operands)
	{
		return (opCode, operands) switch
		{
			(CilCode.Sub, [{ Kind: IteratorValueKind.Number, Number: int number }, { Kind: IteratorValueKind.State } state]) => state with { Number = unchecked(state.Number + number) },
			(CilCode.Ceq, [{ Kind: IteratorValueKind.Number, Number: int number }, { Kind: IteratorValueKind.State } state]) => new IteratorValue(IteratorValueKind.IsState, unchecked(state.Number + number)),
			(CilCode.Ceq, [{ Kind: IteratorValueKind.Number, Number: 0 }, { Kind: IteratorValueKind.IsState } comparison]) => comparison with { Kind = IteratorValueKind.IsNotState },
			_ => null,
		};
	}

	private ImmutableArray<IteratorValue> Pop(CilInstruction instruction, Stack<IteratorValue> stack)
	{
		int count = instruction.GetStackPopCount(body);
		return [.. Enumerable.Range(0, count).Select(_ => stack.TryPop(out IteratorValue value) ? value : default)];
	}

	private IteratorValue Load(int index, IteratorMode mode, CilInstruction instruction)
	{
		string? field = iterator.GetField(instruction);
		bool isAddress = instruction.OpCode.Code is CilCode.Ldflda;
		if (mode is IteratorMode.Entry && !isAddress && IteratorClass.IsState(field))
		{
			return new IteratorValue(IteratorValueKind.State);
		}
		if (mode is IteratorMode.Entry && !isAddress && IteratorClass.IsThis(field))
		{
			fields.Add(field!);
			return new IteratorValue(IteratorValueKind.Object);
		}
		if (field is null || mode is not (IteratorMode.Resumed or IteratorMode.Running) || IteratorClass.IsState(field) || IteratorClass.IsCurrent(field))
		{
			Fail(index, $"reads {field ?? "another field"} while the iterator is {mode}");
			return default;
		}
		fields.Add(field);
		return new IteratorValue(isAddress ? IteratorValueKind.Place : IteratorValueKind.Other);
	}

	private IteratorMode Store(int index, IteratorMode mode, CilInstruction instruction, IteratorValue value, Stack<IteratorValue> stack)
	{
		string? field = iterator.GetField(instruction);
		bool isAlone = stack.Count == 0 && field is not null && value.Kind is IteratorValueKind.Other or IteratorValueKind.Number;
		if (isAlone && !isFinally && IteratorClass.IsState(field) && value.KnownNumber is { } number)
		{
			bool isInner = number <= IteratorClass.FirstInnerState;
			if (mode is IteratorMode.Resumed && (number == IteratorBlocks.Outside || isInner))
			{
				blocks.Resume(index, current, number, isInner);
				current = number;
				return IteratorMode.Running;
			}
			if (mode is IteratorMode.Running && (number == current || isInner))
			{
				blocks.Enter(index, current, number);
				current = number;
				return mode;
			}
			if (mode is IteratorMode.Yielding && number > 0)
			{
				if (current < 0)
				{
					blocks.Yield(index, number, current);
				}
				else
				{
					blocks.YieldAgain(index, number, current);
				}
				nextStates.Add(number);
				current = 0;
				return IteratorMode.Yielded;
			}
		}
		else if (isAlone && mode is IteratorMode.Resumed or IteratorMode.Running && !IteratorClass.IsState(field) && !IteratorClass.IsThis(field))
		{
			if (IteratorClass.IsCurrent(field))
			{
				return IteratorMode.Yielding;
			}
			fields.Add(field!);
			return mode;
		}
		Fail(index, $"stores to {field ?? "another field"} while the iterator is {mode}");
		return mode;
	}

	/// <summary>
	/// Follows a call of the method with the <c>finally</c> block of a <c>try</c> block.
	/// </summary>
	private IteratorMode Leave(int index, IteratorMode mode, int block)
	{
		if (mode is IteratorMode.Resumed)
		{
			blocks.Resume(index, current, block, false);
		}
		else if (mode is not IteratorMode.Running || current != block)
		{
			Fail(index, $"runs a finally block in state {current} while the iterator is {mode}");
		}
		current = blocks.GetOuter(block);
		return IteratorMode.Running;
	}

	/// <summary>
	/// Checks that something happens while the state says that the iterator runs, and that nobody else gets the object with the states.
	/// </summary>
	private void CheckEffect(int index, IteratorMode mode, ImmutableArray<IteratorValue> operands)
	{
		if (mode is not IteratorMode.Running || operands.Any(IsHidden))
		{
			Fail(index, $"({code.Instructions[index].OpCode}) does something while the iterator is {mode}");
		}
	}

	/// <summary>
	/// Whether the source has no name for a value.
	/// </summary>
	private static bool IsHidden(IteratorValue value)
	{
		return value.Kind is IteratorValueKind.States or IteratorValueKind.State or IteratorValueKind.IsState or IteratorValueKind.IsNotState;
	}

	/// <summary>
	/// Whether an instruction neither throws nor changes anything that others can see.
	/// </summary>
	private static bool IsHarmless(CilInstruction instruction, ImmutableArray<IteratorValue> operands)
	{
		bool isInPlace = !operands.IsEmpty && operands[^1].Kind is IteratorValueKind.Place or IteratorValueKind.Local;
		return instruction.OpCode.Code switch
		{
			CilCode.Ldfld or CilCode.Ldflda or CilCode.Ldobj or CilCode.Stfld or CilCode.Stobj or CilCode.Initobj => isInPlace,
			CilCode.Ldnull or CilCode.Ldstr or CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8 or CilCode.Pop or CilCode.Isinst => true,
			CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Shl or CilCode.Shr or CilCode.Shr_Un or CilCode.Neg or CilCode.Not => true,
			CilCode.Ceq or CilCode.Cgt or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un => true,
			CilCode.Conv_I1 or CilCode.Conv_I2 or CilCode.Conv_I4 or CilCode.Conv_I8 or CilCode.Conv_U1 or CilCode.Conv_U2 or CilCode.Conv_U4 or CilCode.Conv_U8 or CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Conv_R_Un => true,
			_ => false,
		};
	}

	/// <summary>
	/// Checks that every local whose address is used has a value, unless a method gives it one.
	/// </summary>
	private IteratorFacts UseLocals(int index, IteratorFacts facts, CilInstruction instruction, ImmutableArray<IteratorValue> operands)
	{
		IMethodDescriptor? callee = instruction.Operand as IMethodDescriptor;
		int count = callee?.Signature?.ParameterTypes.Count ?? 0;
		IteratorFacts result = facts;
		for (int i = 0; i < operands.Length; i++)
		{
			if (operands[i].Kind is not IteratorValueKind.Local)
			{
				continue;
			}
			// The last argument is on top.
			if (i < count && IsOut(callee!, count - i))
			{
				result = result.Assign(operands[i].Number, null);
			}
			else if (!facts.Assigned.Contains(operands[i].Number))
			{
				Fail(index, $"uses local {operands[i].Number} before it has a value");
			}
			else if (instruction.OpCode.Code is not (CilCode.Ldfld or CilCode.Ldobj))
			{
				// It can have another value from here on.
				result = result.Assign(operands[i].Number, null);
			}
		}
		return result;
	}

	private bool IsOut(IMethodDescriptor callee, int position)
	{
		return callee.TryResolve(iterator.Type.DeclaringModule?.RuntimeContext, out MethodDefinition? definition)
			&& definition.ParameterDefinitions.FirstOrDefault(p => p.Sequence == position) is { IsOut: true, IsIn: false };
	}
}
