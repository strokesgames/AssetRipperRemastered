using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The handler that a C# compiler puts around the whole <c>MoveNext</c> of an iterator with <c>finally</c> blocks: if anything goes wrong,
/// the iterator disposes itself.
/// </summary>
/// <remarks>
/// <para>
/// The source has no such handler, and the decompiler only takes it away if it is around everything. In the machine code, it is only
/// around what can throw. So the method is planned without it, like any other iterator, and the finished body is put into it as a whole.
/// Whatever comes in addition cannot throw.
/// </para>
/// <para>
/// Nothing here has to be trusted: the body is compared with the original blocks and their handlers.
/// </para>
/// </remarks>
internal sealed class IteratorFrame
{
	private readonly LiftedMethod original;
	private readonly ImmutableArray<int> handlers;
	private readonly Effect dispose;

	/// <summary>
	/// The method without the handler.
	/// </summary>
	public LiftedMethod Method { get; }

	private IteratorFrame(LiftedMethod original, ImmutableArray<int> handlers, Effect dispose)
	{
		this.original = original;
		this.handlers = handlers;
		this.dispose = dispose;
		Method = Remove();
	}

	/// <summary>
	/// Takes the handler away.
	/// </summary>
	/// <returns>Null if the method has none.</returns>
	public static IteratorFrame? TryOpen(LiftedMethod method)
	{
		if (method.Method.Definition is not { Name.Value: "MoveNext", DeclaringType: { } type } || !SourceNames.IsStateMachine(type))
		{
			return null;
		}
		ImmutableArray<int> handlers = [.. method.Blocks.Where(b => FindDispose(method, b) is not null).Select(b => b.Index)];
		return handlers.IsEmpty ? null : new IteratorFrame(method, handlers, FindDispose(method, method.Blocks[handlers[0]])!);
	}

	/// <summary>
	/// The method that a handler calls for the iterator before the exception goes on, if it does nothing else.
	/// </summary>
	private static Effect? FindDispose(LiftedMethod method, LiftedBlock block)
	{
		return block is { Exception: { } exception, Handler: null, Exit: { Kind: BlockExitKind.Rethrow } exit, Effects: [{ Kind: EffectKind.Call, Method: { } callee, Arguments: [Term self] } call] }
			&& exit.Value == exception
			&& callee.Owner == method.Method.Owner
			&& callee.Definition.Name == "System.IDisposable.Dispose"
			&& VirtualMethods.IsThis(method.Method, self)
				? call
				: null;
	}

	/// <summary>
	/// The blocks without their ways to the handler. A block that is only behind another one because it has the handler and that one has
	/// not becomes a part of it.
	/// </summary>
	private LiftedMethod Remove()
	{
		LiftedBlock[] blocks = [.. original.Blocks.Select(b => b.Handler is { } way && handlers.Contains(way.Target) ? Copy(b, b.Effects, b.Exit) : b)];
		foreach (int handler in handlers)
		{
			blocks[handler] = CreateUnused(blocks[handler]);
		}
		int[] arrivals = new int[blocks.Length];
		foreach (BlockEdge edge in blocks.SelectMany(b => b.Handler is null ? b.Exit.Edges : b.Exit.Edges.Add(b.Handler)))
		{
			arrivals[edge.Target]++;
		}
		for (int i = 0; i < blocks.Length; i++)
		{
			while (blocks[i] is { Handler: null, Exit: { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] } } block
				&& edge.Target != i && edge.Target != 0 && arrivals[edge.Target] == 1 && !(arrivals[i] > 1 && IteratorDispatch.IsBlockState(block))
				&& blocks[edge.Target] is { Handler: null, Exception: null } next)
			{
				BlockReplay replay = new(original.Terms, i, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), false);
				if (!replay.TryAppend(block, block.Parameters, null, block.Exception) || !replay.TryAppend(next, edge.Arguments, null))
				{
					break;
				}
				blocks[i] = Copy(block, replay.Effects, replay.Resolve(next.Exit));
				arrivals[next.Index] = 0;
				blocks[next.Index] = CreateUnused(next);
			}
		}
		return new LiftedMethod(original.Method, original.Terms, original.Variables, [.. blocks], original.Types);
	}

	/// <summary>
	/// A block that nothing leads to anymore. It keeps its number.
	/// </summary>
	private LiftedBlock CreateUnused(LiftedBlock block)
	{
		return new LiftedBlock(block.Index, block.Address, [], [], [], [], BlockExit.Return(original.Terms.Constant(0, 8)));
	}

	private static LiftedBlock Copy(LiftedBlock block, ImmutableArray<Effect> effects, BlockExit exit)
	{
		return new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, effects, exit, block.KnownConditions) { Exception = block.Exception };
	}

	/// <summary>
	/// Leaves the block right where the result is known. The decompiler does not look behind a jump to a return that several ways share.
	/// </summary>
	/// <param name="body">The body.</param>
	/// <param name="code">Its instructions, some of which are changed.</param>
	/// <param name="result">The local for the result.</param>
	/// <param name="end">The instruction that loads it behind the block.</param>
	/// <param name="changed">The indices of the shared returns, where the result is not in its old local anymore.</param>
	/// <returns>The indices of the instructions that nothing reaches anymore.</returns>
	private static HashSet<int> LeaveDirectly(CilMethodBody body, CilInstruction[] code, CilLocalVariable result, CilInstruction end, out HashSet<int> changed)
	{
		HashSet<int> removed = [];
		changed = [];
		for (int i = 1; i < code.Length; i++)
		{
			if (code[i].OpCode.Code is not CilCode.Ret || !code[i - 1].IsLdloc())
			{
				continue;
			}
			CilInstruction load = code[i - 1];
			CilLocalVariable local = load.GetLocalVariable(body.LocalVariables);
			int[] jumps = [.. Enumerable.Range(0, code.Length).Where(j => LeadsTo(code[j], load))];
			bool isReached = i > 1 && code[i - 2].OpCode.FlowControl is not (CilFlowControl.Branch or CilFlowControl.Return or CilFlowControl.Throw);
			if (jumps.Any(j => !code[j].IsUnconditionalBranch() || !IsStoreBefore(j)) || (isReached && !IsStoreBefore(i - 1)))
			{
				continue;
			}
			foreach (int jump in jumps)
			{
				code[jump - 1].ReplaceWith(CilOpCodes.Stloc, result);
				code[jump].ReplaceWith(CilOpCodes.Leave, new CilInstructionLabel(end));
			}
			removed.Add(i);
			changed.Add(i - 1);
			if (isReached)
			{
				code[i - 2].ReplaceWith(CilOpCodes.Stloc, result);
				load.ReplaceWith(CilOpCodes.Leave, new CilInstructionLabel(end));
			}
			else
			{
				removed.Add(i - 1);
			}

			bool IsStoreBefore(int index)
			{
				return index > 0 && code[index - 1].IsStloc() && code[index - 1].GetLocalVariable(body.LocalVariables) == local;
			}
		}
		return removed;
	}

	private static bool LeadsTo(CilInstruction instruction, CilInstruction target)
	{
		return instruction.Operand switch
		{
			CilInstructionLabel label => label.Instruction == target,
			IEnumerable<ICilLabel> labels => labels.Any(l => l is CilInstructionLabel label && label.Instruction == target),
			_ => false,
		};
	}

	/// <summary>
	/// Puts a body for <see cref="Method"/> into the handler.
	/// </summary>
	public GeneratedBody Close(GeneratedBody body)
	{
		CilMethodBody il = body.Body;
		CilInstruction[] old = [.. il.Instructions];
		CilLocalVariable result = new(original.Method.ReturnType.Signature);
		il.LocalVariables.Add(result);
		il.InitializeLocals = true;
		CilInstruction end = new(CilOpCodes.Ldloc, result);
		CilInstruction handler = new(CilOpCodes.Pop);
		List<CilInstruction> code = [];
		HashSet<int> removed = LeaveDirectly(il, old, result, end, out HashSet<int> changed);
		int[] positions = new int[old.Length + 1];
		for (int i = 0; i < old.Length; i++)
		{
			positions[i] = code.Count;
			if (removed.Contains(i))
			{
				continue;
			}
			code.Add(old[i]);
			if (old[i].OpCode.Code is CilCode.Ret)
			{
				// Control cannot return out of the middle of a try block.
				old[i].ReplaceWith(CilOpCodes.Stloc, result);
				code.Add(new CilInstruction(CilOpCodes.Leave, new CilInstructionLabel(end)));
			}
		}
		positions[old.Length] = code.Count;
		IMethodDescriptor callee = MemberReferences.GetOperand(dispose.Method!);
		// Its code can be in the handler instead of a call.
		InlinedCall? inlined = dispose.Evidence is CalleeEvidence.InlinedCode ? new InlinedCall(CilOpCodes.Call, callee, dispose.Frames) : null;
		code.AddRange([handler, new CilInstruction(CilOpCodes.Ldarg_0), inlined ?? new CilInstruction(CilOpCodes.Call, callee), new CilInstruction(CilOpCodes.Rethrow), end, new CilInstruction(CilOpCodes.Ret)]);
		foreach (CilExceptionHandler inner in il.ExceptionHandlers)
		{
			// The label behind the last instruction is behind the new ones now.
			inner.TryEnd = MoveLabel(inner.TryEnd);
			inner.HandlerEnd = MoveLabel(inner.HandlerEnd);
		}
		il.Instructions.Clear();
		il.Instructions.AddRange(code);
		CilExceptionHandler frame = new();
		frame.HandlerType = CilExceptionHandlerType.Exception;
		frame.ExceptionType = MemberReferences.GetOperand(original.Blocks[handlers[0]].Exception!.Type!);
		frame.TryStart = new CilInstructionLabel(code[0]);
		frame.TryEnd = new CilInstructionLabel(handler);
		frame.HandlerStart = new CilInstructionLabel(handler);
		frame.HandlerEnd = new CilInstructionLabel(end);
		il.ExceptionHandlers.Add(frame);

		Witness witness = body.Witness;
		return body with
		{
			Witness = new Witness(
				[.. witness.CutPoints.Where(c => !changed.Contains(c.Instruction)).Select(Move), .. handlers.Select(h => new CutPoint(h, code.Count, []))],
				witness.Variables,
				[.. witness.EmptyCalls.Select(i => positions[i])],
				[.. witness.InlinedCalls.Select(i => positions[i]), .. inlined is null ? Array.Empty<int>() : [code.IndexOf(inlined)]],
				[.. witness.Frames.Select(f => f with { Instruction = positions[f.Instruction] }), .. inlined is null or { Frames.IsEmpty: true } ? Array.Empty<InlinedFrames>() : [new InlinedFrames(code.IndexOf(inlined), inlined.Frames)]])
		};

		ICilLabel? MoveLabel(ICilLabel? label)
		{
			return label is CilInstructionLabel ? label : new CilInstructionLabel(handler);
		}

		CutPoint Move(CutPoint point)
		{
			// The try blocks are numbered from the outside, and there is one more now.
			int instruction = point.Instruction < old.Length ? positions[point.Instruction] : point.Instruction - old.Length + code.Count + 1;
			return point with
			{
				Instruction = instruction,
				Handlers = [.. point.Handlers.Select(h => h with { Region = h.Region + 1, Target = h.Target < 0 ? h.Target : positions[h.Target] })]
			};
		}
	}
}
