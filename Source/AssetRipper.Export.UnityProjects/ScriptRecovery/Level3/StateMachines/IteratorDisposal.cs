using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Finds out which <c>finally</c> blocks the <c>Dispose</c> method of an iterator runs in a state.
/// </summary>
/// <remarks>
/// The method only looks at the state and calls the methods of these blocks, so it can simply be run for each state that matters. If a block
/// is inside of another one, the outer one has to run even if the inner one throws something.
/// </remarks>
internal static class IteratorDisposal
{
	private const int MaximumSteps = 1000;
	private const int DisposedState = -2;

	/// <summary>
	/// Runs the method.
	/// </summary>
	/// <param name="iterator">The iterator.</param>
	/// <param name="code">The code of its <c>Dispose</c>.</param>
	/// <param name="state">The state when it is called.</param>
	/// <returns>The states of the blocks that it runs, in that order, or null if it does anything else.</returns>
	public static List<int>? Run(IteratorClass iterator, IlCode code, int state)
	{
		List<int> result = [];
		int last = -1;
		Stack<int?> stack = [];
		Dictionary<int, int?> locals = [];
		int index = 0;
		int? target = null;
		bool isCleared = false;
		for (int step = 0; step < MaximumSteps && index < code.Instructions.Length; step++)
		{
			CilInstruction instruction = code.Instructions[index];
			if (instruction.IsLdcI4())
			{
				stack.Push(instruction.GetLdcI4Constant());
			}
			else if (instruction.IsStloc())
			{
				locals[instruction.GetLocalVariable(code.Body.LocalVariables).Index] = stack.Pop();
			}
			else if (instruction.IsLdloc() && locals.TryGetValue(instruction.GetLocalVariable(code.Body.LocalVariables).Index, out int? value))
			{
				stack.Push(value);
			}
			else if (instruction.IsLdarg())
			{
				// The object itself has no number.
				stack.Push(null);
			}
			else if (instruction.OpCode.FlowControl is CilFlowControl.ConditionalBranch)
			{
				if (Choose(instruction.OpCode.Code, stack) is not { } choice)
				{
					return null;
				}
				index = choice < code.GetTargets(index).Length ? code.GetTargets(index)[choice] : index + 1;
				continue;
			}
			else
			{
				switch (instruction.OpCode.Code)
				{
					case CilCode.Nop:
						break;
					case CilCode.Ldfld when stack.Pop() is null && IteratorClass.IsState(iterator.GetField(instruction)):
						stack.Push(state);
						break;
					case CilCode.Ldnull:
						stack.Push(null);
						break;
					case CilCode.Stfld when stack.Count == 2 && iterator.GetField(instruction) is { } field:
						// Newer compilers forget everything at the end, where nothing comes after it anymore.
						if (stack.Pop() is { } stored && stored != (IteratorClass.IsState(field) ? DisposedState : 0))
						{
							return null;
						}
						stack.Pop();
						isCleared = true;
						break;
					case CilCode.Sub when stack.Pop() is { } right && stack.Pop() is { } left:
						stack.Push(unchecked(left - right));
						break;
					case CilCode.Add when stack.Pop() is { } right && stack.Pop() is { } left:
						stack.Push(unchecked(left + right));
						break;
					case CilCode.Ceq or CilCode.Clt or CilCode.Clt_Un or CilCode.Cgt or CilCode.Cgt_Un when stack.Pop() is { } right && stack.Pop() is { } left:
						stack.Push(Compare(instruction.OpCode.Code, left, right) ? 1 : 0);
						break;
					// A finally block would find nothing in the fields anymore.
					case CilCode.Call or CilCode.Callvirt when !isCleared && stack.Count == 1 && stack.Pop() is null && instruction.Operand is IMethodDescriptor callee && iterator.GetFinallyState(callee) is { } called && (last < 0 || RunsAlways(code, last, index)):
						result.Add(called);
						last = index;
						break;
					case CilCode.Br or CilCode.Br_S when stack.Count == 0:
						index = code.GetTargets(index)[0];
						continue;
					case CilCode.Leave or CilCode.Leave_S when target is null:
						target = code.GetTargets(index)[0];
						index = code.GetSuccessors(index)[0];
						target = index == target ? null : target;
						stack.Clear();
						continue;
					case CilCode.Endfinally when target is { } next && stack.Count == 0:
						// The next one is the block around it, if control leaves both.
						if (code.GetSuccessors(index) is not [int only])
						{
							return null;
						}
						index = only;
						target = only == next ? null : target;
						continue;
					case CilCode.Ret:
						return stack.Count == 0 ? result : null;
					default:
						return null;
				}
			}
			index++;
		}
		return null;
	}

	/// <summary>
	/// Writes the method like a C# compiler, after it was run for every state that matters.
	/// </summary>
	/// <remarks>
	/// The decompiler reads it to find out where the <c>finally</c> blocks belong. It wants one call for each, but native compilers often make
	/// two, one for the normal way and one for an exception. The source does not have the method.
	/// </remarks>
	/// <param name="iterator">The iterator.</param>
	/// <param name="blocks">Its <c>try</c> blocks.</param>
	public static void Rebuild(IteratorClass iterator, IteratorBlocks blocks)
	{
		CilMethodBody body = iterator.Dispose!.CilMethodBody!;
		CilInstruction[] known = [.. iterator.MoveNext.CilMethodBody!.Instructions, .. body.Instructions];
		object stateField = known.First(i => IteratorClass.IsState(iterator.GetField(i))).Operand!;
		Dictionary<int, object> methods = blocks.Used.ToDictionary(b => b, b => known.First(i => i.Operand is IMethodDescriptor callee && iterator.GetFinallyState(callee) == b).Operand!);
		CilLocalVariable state = new(iterator.Type.DeclaringModule!.CorLibTypeFactory.Int32);
		List<CilInstruction> code = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, stateField), new(CilOpCodes.Stloc, state)];
		body.ExceptionHandlers.Clear();
		AddInside(IteratorBlocks.Outside);
		code.Add(new CilInstruction(CilOpCodes.Ret));
		body.LocalVariables.Clear();
		body.LocalVariables.Add(state);
		body.InitializeLocals = true;
		body.Instructions.Clear();
		body.Instructions.AddRange(code);

		void AddInside(int around)
		{
			foreach (int block in blocks.Used.Where(b => blocks.GetOuter(b) == around))
			{
				CilInstruction start = new(CilOpCodes.Nop);
				CilInstruction end = new(CilOpCodes.Nop);
				foreach (int number in blocks.Used.Where(b => blocks.GetAround(b).Contains(block)).Concat(blocks.Places.Where(p => blocks.GetAround(p.Value).Contains(block)).Select(p => p.Key)))
				{
					code.AddRange([new(CilOpCodes.Ldloc, state), new(CilOpCodes.Ldc_I4, number), new(CilOpCodes.Beq, new CilInstructionLabel(start))]);
				}
				code.AddRange([new(CilOpCodes.Br, new CilInstructionLabel(end)), start]);
				CilInstruction[] call = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, methods[block])];
				if (blocks.Used.Any(b => blocks.GetOuter(b) == block))
				{
					AddInside(block);
					code.AddRange([new(CilOpCodes.Leave, new CilInstructionLabel(end)), .. call, new(CilOpCodes.Endfinally)]);
					CilExceptionHandler handler = new();
					handler.HandlerType = CilExceptionHandlerType.Finally;
					handler.TryStart = new CilInstructionLabel(start);
					handler.TryEnd = new CilInstructionLabel(call[0]);
					handler.HandlerStart = new CilInstructionLabel(call[0]);
					handler.HandlerEnd = new CilInstructionLabel(end);
					body.ExceptionHandlers.Add(handler);
				}
				else
				{
					code.AddRange(call);
				}
				code.Add(end);
			}
		}
	}

	/// <summary>
	/// Whether an instruction is in a <c>finally</c> block that also runs if another one throws something.
	/// </summary>
	private static bool RunsAlways(IlCode code, int before, int index)
	{
		return code.Regions.GetPlace(before).Any(p => p.IsBlock && code.Regions.All[p.Region].Clauses is [{ Kind: IlClauseKind.Finally } clause] && index >= clause.Start && index < clause.End);
	}

	/// <summary>
	/// The number of the way that a branch takes, where the last one is the next instruction.
	/// </summary>
	private static int? Choose(CilCode opCode, Stack<int?> stack)
	{
		if (stack.Pop() is not { } right)
		{
			return null;
		}
		switch (opCode)
		{
			case CilCode.Switch:
				return right < 0 ? int.MaxValue : right;
			case CilCode.Brtrue or CilCode.Brtrue_S:
				return right != 0 ? 0 : 1;
			case CilCode.Brfalse or CilCode.Brfalse_S:
				return right == 0 ? 0 : 1;
		}
		if (stack.Pop() is not { } left)
		{
			return null;
		}
		bool? isTrue = opCode switch
		{
			CilCode.Beq or CilCode.Beq_S => left == right,
			CilCode.Bne_Un or CilCode.Bne_Un_S => left != right,
			CilCode.Ble or CilCode.Ble_S => left <= right,
			CilCode.Blt or CilCode.Blt_S => left < right,
			CilCode.Bge or CilCode.Bge_S => left >= right,
			CilCode.Bgt or CilCode.Bgt_S => left > right,
			CilCode.Ble_Un or CilCode.Ble_Un_S => unchecked((uint)left <= (uint)right),
			CilCode.Blt_Un or CilCode.Blt_Un_S => unchecked((uint)left < (uint)right),
			CilCode.Bge_Un or CilCode.Bge_Un_S => unchecked((uint)left >= (uint)right),
			CilCode.Bgt_Un or CilCode.Bgt_Un_S => unchecked((uint)left > (uint)right),
			_ => null,
		};
		return isTrue is { } known ? known ? 0 : 1 : null;
	}

	private static bool Compare(CilCode opCode, int left, int right)
	{
		return opCode switch
		{
			CilCode.Ceq => left == right,
			CilCode.Clt => left < right,
			CilCode.Clt_Un => unchecked((uint)left < (uint)right),
			CilCode.Cgt => left > right,
			_ => unchecked((uint)left > (uint)right),
		};
	}
}
