using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	private const int MaxInlineDepth = 16;

	/// <summary>
	/// The deepest nesting of regions, as in the DXIL structurizer; real programs stay far below it.
	/// </summary>
	private const int MaxRegionDepth = 256;

	private readonly List<Construct> constructs = [];
	private int inlineDepth;
	private int regionDepth;

	/// <summary>
	/// The kind of an enclosing construct.
	/// </summary>
	private enum ConstructKind
	{
		Loop,
		Switch,
		Function,
	}

	/// <summary>
	/// A construct the code being emitted is inside of.
	/// </summary>
	/// <param name="Kind">The kind.</param>
	/// <param name="Header">The header block of a loop.</param>
	/// <param name="Merge">The merge block of a loop or switch.</param>
	/// <param name="Continue">The continue target of a loop.</param>
	/// <param name="Result">The register that receives the return value of an inlined function, or null.</param>
	/// <param name="Wrapped">Whether an inlined function is wrapped in a loop, so that a return is a break; for a switch, whether
	/// it is written as a one-pass loop.</param>
	private sealed record class Construct(ConstructKind Kind, uint Header, uint Merge, uint Continue, UsilOperand? Result = null, bool Wrapped = false);

	/// <summary>
	/// Gives every phi of a function its register.
	/// </summary>
	private void PreparePhis(SpirvFunction function)
	{
		foreach (SpirvBlock block in function.Blocks)
		{
			foreach (SpirvInstruction instruction in block.Instructions)
			{
				if (instruction.Op != SpirvOp.Phi)
				{
					continue;
				}
				SpirvType type = GetResultType(instruction);
				int count = GetComponentCount(type);
				if (count == 0)
				{
					throw new SpirvException($"Phi %{instruction[1]} has a {type.Kind} value, which is not supported.");
				}
				DefineRegister(instruction[1], count, GetKind(type));
				if (!phisByBlock.TryGetValue(block.Label, out List<SpirvInstruction>? list))
				{
					list = [];
					phisByBlock.Add(block.Label, list);
				}
				list.Add(instruction);
			}
		}
	}

	private void EmitFunctionBody(SpirvFunction function)
	{
		EmitRegion(function.Blocks[0].Label, 0);
		if (Program.Instructions.Count == 0 || Program.Instructions[^1].InstructionType != UsilInstructionType.Return)
		{
			Emit(UsilInstructionType.Return, null);
		}
	}

	private SpirvBlock GetBlock(uint label)
	{
		return blocks.TryGetValue(label, out SpirvBlock? block) ? block : throw new SpirvException($"Block %{label} does not exist.");
	}

	/// <summary>
	/// Emits the blocks from <paramref name="start"/> until control reaches <paramref name="stop"/>, leaves through a break,
	/// continue or return, or ends.
	/// </summary>
	/// <param name="start">The first block.</param>
	/// <param name="stop">The block that ends the region, such as the merge block of the enclosing selection, or 0.</param>
	/// <exception cref="SpirvException">The regions are nested too deeply, for example because a continue block branches to
	/// itself.</exception>
	private void EmitRegion(uint start, uint stop)
	{
		if (regionDepth >= MaxRegionDepth)
		{
			throw new SpirvException("The control flow is nested too deeply.");
		}
		regionDepth++;
		try
		{
			EmitRegionBlocks(start, stop);
		}
		finally
		{
			regionDepth--;
		}
	}

	private void EmitRegionBlocks(uint start, uint stop)
	{
		uint current = start;
		bool first = true;
		HashSet<uint> visited = [];
		while (true)
		{
			if (current == stop)
			{
				return;
			}
			if (!first && TryEmitJump(current))
			{
				return;
			}
			first = false;
			if (!visited.Add(current))
			{
				throw new SpirvException($"Block %{current} is reached twice in one region; the control flow is not structured.");
			}

			SpirvBlock block = GetBlock(current);
			SpirvInstruction? merge = block.Merge;
			if (merge?.Op == SpirvOp.LoopMerge)
			{
				EmitLoop(block, merge);
				current = merge[0];
				continue;
			}

			EmitBlockBody(block);
			SpirvInstruction terminator = block.Terminator;
			switch (terminator.Op)
			{
				case SpirvOp.Branch:
					EmitPhiCopies(current, terminator[0]);
					current = terminator[0];
					break;
				case SpirvOp.BranchConditional when merge?.Op == SpirvOp.SelectionMerge:
					EmitIf(block, terminator, merge[0]);
					current = merge[0];
					break;
				case SpirvOp.BranchConditional:
					{
						uint? next = EmitConditionalJump(block, terminator, stop);
						if (next is null)
						{
							return;
						}
						current = next.Value;
					}
					break;
				case SpirvOp.Switch when merge?.Op == SpirvOp.SelectionMerge:
					EmitSwitch(block, terminator, merge[0]);
					current = merge[0];
					break;
				case SpirvOp.Return:
					EmitReturn(null);
					return;
				case SpirvOp.ReturnValue:
					EmitReturn(terminator[0]);
					return;
				case SpirvOp.Kill:
				case SpirvOp.TerminateInvocation:
					// HLSL's discard does not end the invocation, but whatever runs after it no longer matters, as with
					// discard_nz in DXBC. Inside a loop the function returns, so that the loop cannot keep running.
					Emit(UsilInstructionType.Discard, null);
					if (constructs.Count > 0)
					{
						Emit(UsilInstructionType.Return, null);
					}
					return;
				case SpirvOp.Unreachable:
					return;
				default:
					throw new SpirvException($"Op{terminator.Op} in block %{current} is not structured control flow.");
			}
		}
	}

	private void EmitBlockBody(SpirvBlock block)
	{
		int end = block.Instructions.Count - 1;
		for (int i = 0; i < end; i++)
		{
			ConvertInstruction(block.Instructions[i], block, i);
		}
	}

	/// <summary>
	/// Emits a selection: an if, an if-else or an inverted if, with the phi copies of each edge inside its branch.
	/// </summary>
	private void EmitIf(SpirvBlock block, SpirvInstruction terminator, uint merge)
	{
		UsilOperand condition = Read(terminator[0], 1);
		uint whenTrue = terminator[1];
		uint whenFalse = terminator[2];
		if (whenTrue == whenFalse)
		{
			EmitEdgeRegion(block.Label, whenTrue, merge);
			return;
		}
		if (whenTrue == merge)
		{
			Emit(UsilInstructionType.IfFalse, null, condition);
			EmitEdgeRegion(block.Label, whenFalse, merge);
			if (HasPhiCopies(block.Label, merge))
			{
				Emit(UsilInstructionType.Else, null);
				EmitPhiCopies(block.Label, merge);
			}
		}
		else
		{
			Emit(UsilInstructionType.IfTrue, null, condition);
			EmitEdgeRegion(block.Label, whenTrue, merge);
			if (whenFalse != merge || HasPhiCopies(block.Label, merge))
			{
				Emit(UsilInstructionType.Else, null);
				EmitEdgeRegion(block.Label, whenFalse, merge);
			}
		}
		Emit(UsilInstructionType.EndIf, null);
	}

	/// <summary>
	/// Emits the edge from <paramref name="from"/> to <paramref name="target"/> and the region that follows it up to
	/// <paramref name="stop"/>.
	/// </summary>
	private void EmitEdgeRegion(uint from, uint target, uint stop)
	{
		EmitPhiCopies(from, target);
		if (target == stop || TryEmitJump(target))
		{
			return;
		}
		EmitRegion(target, stop);
	}

	/// <summary>
	/// Emits a conditional branch without a merge block, where at least one target leaves the region.
	/// </summary>
	/// <returns>The block the region continues with, or null when both targets leave it.</returns>
	private uint? EmitConditionalJump(SpirvBlock block, SpirvInstruction terminator, uint stop)
	{
		UsilOperand condition = Read(terminator[0], 1);
		uint whenTrue = terminator[1];
		uint whenFalse = terminator[2];
		bool trueLeaves = whenTrue == stop || IsJumpTarget(whenTrue);
		bool falseLeaves = whenFalse == stop || IsJumpTarget(whenFalse);
		if (trueLeaves && falseLeaves)
		{
			Emit(UsilInstructionType.IfTrue, null, condition);
			EmitEdgeRegion(block.Label, whenTrue, stop);
			Emit(UsilInstructionType.Else, null);
			EmitEdgeRegion(block.Label, whenFalse, stop);
			Emit(UsilInstructionType.EndIf, null);
			return null;
		}
		if (trueLeaves)
		{
			Emit(UsilInstructionType.IfTrue, null, condition);
			EmitEdgeRegion(block.Label, whenTrue, stop);
			Emit(UsilInstructionType.EndIf, null);
			EmitPhiCopies(block.Label, whenFalse);
			return whenFalse;
		}
		if (falseLeaves)
		{
			Emit(UsilInstructionType.IfFalse, null, condition);
			EmitEdgeRegion(block.Label, whenFalse, stop);
			Emit(UsilInstructionType.EndIf, null);
			EmitPhiCopies(block.Label, whenTrue);
			return whenTrue;
		}
		throw new SpirvException($"The conditional branch at the end of %{block.Label} has no merge block.");
	}

	/// <summary>
	/// Emits a loop: the header and body inside <c>while (true)</c>, left through breaks.
	/// </summary>
	/// <remarks>
	/// The continue construct is written at every place that continues the loop, so that <c>continue</c> runs it first, as
	/// the back edge in SPIR-V does.
	/// </remarks>
	private void EmitLoop(SpirvBlock header, SpirvInstruction loopMerge)
	{
		uint merge = loopMerge[0];
		uint continueTarget = loopMerge[1];
		Emit(UsilInstructionType.Loop, null);
		constructs.Add(new Construct(ConstructKind.Loop, header.Label, merge, continueTarget));
		EmitBlockBody(header);
		SpirvInstruction terminator = header.Terminator;
		switch (terminator.Op)
		{
			case SpirvOp.Branch:
				EmitPhiCopies(header.Label, terminator[0]);
				if (!TryEmitJump(terminator[0]))
				{
					EmitRegion(terminator[0], 0);
				}
				break;
			case SpirvOp.BranchConditional:
				{
					uint? next = EmitConditionalJump(header, terminator, 0);
					if (next is { } body && !TryEmitJump(body))
					{
						EmitRegion(body, 0);
					}
				}
				break;
			default:
				throw new SpirvException($"Loop header %{header.Label} ends with Op{terminator.Op}.");
		}
		constructs.RemoveAt(constructs.Count - 1);
		Emit(UsilInstructionType.EndLoop, null);
	}

	private void EmitSwitch(SpirvBlock block, SpirvInstruction terminator, uint merge)
	{
		if (module.TryGetConstantValue(terminator[0], out uint selector))
		{
			EmitConstantSwitch(block, terminator, merge, selector);
			return;
		}
		Emit(UsilInstructionType.Switch, null, Read(terminator[0], 1));
		constructs.Add(new Construct(ConstructKind.Switch, block.Label, merge, 0));
		uint defaultTarget = terminator[1];
		List<(int Literal, uint Target)> cases = [];
		for (int i = 2; i + 1 < terminator.OperandCount; i += 2)
		{
			cases.Add((unchecked((int)terminator[i]), terminator[i + 1]));
		}
		List<uint> targets = cases.Select(c => c.Target).Distinct().ToList();
		if (!targets.Contains(defaultTarget) && (defaultTarget != merge || HasPhiCopies(block.Label, merge)))
		{
			targets.Add(defaultTarget);
		}
		foreach (uint target in targets)
		{
			foreach ((int literal, uint caseTarget) in cases)
			{
				if (caseTarget == target)
				{
					Emit(UsilInstructionType.Case, null, new UsilOperand(literal));
				}
			}
			if (target == defaultTarget)
			{
				Emit(UsilInstructionType.Default, null);
			}
			EmitEdgeRegion(block.Label, target, merge);
			Emit(UsilInstructionType.Break, null);
		}
		constructs.RemoveAt(constructs.Count - 1);
		Emit(UsilInstructionType.EndSwitch, null);
	}

	/// <summary>
	/// Emits a switch on a constant as a loop that runs once, around the one case the constant selects.
	/// </summary>
	/// <remarks>
	/// DXC writes early returns of inlined functions as <c>switch (0) { default: ... }</c> with breaks. FXC folds a switch on a
	/// literal and loses the writes before a break inside an if (it returned zero for such a block), while a loop that breaks
	/// at its end compiles correctly.
	/// </remarks>
	private void EmitConstantSwitch(SpirvBlock block, SpirvInstruction terminator, uint merge, uint selector)
	{
		uint target = terminator[1];
		for (int i = 2; i + 1 < terminator.OperandCount; i += 2)
		{
			if (terminator[i] == selector)
			{
				target = terminator[i + 1];
				break;
			}
		}
		Emit(UsilInstructionType.Loop, null);
		constructs.Add(new Construct(ConstructKind.Switch, block.Label, merge, 0, null, true));
		EmitEdgeRegion(block.Label, target, merge);
		Emit(UsilInstructionType.Break, null);
		constructs.RemoveAt(constructs.Count - 1);
		Emit(UsilInstructionType.EndLoop, null);
	}

	/// <summary>
	/// Whether a branch to <paramref name="target"/> is a break or a continue of an enclosing construct.
	/// </summary>
	private bool IsJumpTarget(uint target)
	{
		for (int i = constructs.Count - 1; i >= 0; i--)
		{
			Construct construct = constructs[i];
			if (construct.Kind == ConstructKind.Function)
			{
				return false;
			}
			if (construct.Merge == target || (construct.Kind == ConstructKind.Loop && (construct.Continue == target || construct.Header == target)))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Emits a branch to <paramref name="target"/> when it is a break or a continue of an enclosing construct.
	/// </summary>
	/// <returns>False when the target is an ordinary block.</returns>
	/// <exception cref="SpirvException">The branch leaves more than one construct, which needs a flag HLSL does not have here.</exception>
	private bool TryEmitJump(uint target)
	{
		int innermostBreakable = -1;
		for (int i = constructs.Count - 1; i >= 0; i--)
		{
			Construct construct = constructs[i];
			if (construct.Kind == ConstructKind.Function)
			{
				return false;
			}
			if (innermostBreakable < 0)
			{
				innermostBreakable = i;
			}
			if (construct.Merge == target)
			{
				if (i != innermostBreakable)
				{
					throw new SpirvException($"A branch to %{target} leaves several loops or switches at once.");
				}
				Emit(UsilInstructionType.Break, null);
				return true;
			}
			if (construct.Kind == ConstructKind.Loop && (construct.Continue == target || construct.Header == target))
			{
				if (constructs.Skip(i + 1).Any(c => c.Wrapped))
				{
					throw new SpirvException($"A continue to %{target} crosses a block written as a one-pass loop.");
				}
				if (target != construct.Header)
				{
					EmitContinueConstruct(i);
				}
				Emit(UsilInstructionType.Continue, null);
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Emits the continue construct of the loop at <paramref name="loopIndex"/>, up to the back edge to its header.
	/// </summary>
	private void EmitContinueConstruct(int loopIndex)
	{
		Construct loop = constructs[loopIndex];
		List<Construct> inner = constructs.GetRange(loopIndex + 1, constructs.Count - loopIndex - 1);
		constructs.RemoveRange(loopIndex + 1, inner.Count);
		EmitRegion(loop.Continue, loop.Header);
		constructs.AddRange(inner);
	}

	private void EmitReturn(uint? value)
	{
		for (int i = constructs.Count - 1; i >= 0; i--)
		{
			Construct construct = constructs[i];
			if (construct.Kind != ConstructKind.Function)
			{
				continue;
			}
			if (value is { } returned && construct.Result is { } result)
			{
				EmitMove(Copy(result), Read(returned, result.Mask.Length));
			}
			if (construct.Wrapped)
			{
				if (i != constructs.Count - 1)
				{
					throw new SpirvException("An inlined function returns from inside a loop or switch.");
				}
				Emit(UsilInstructionType.Break, null);
			}
			return;
		}
		Emit(UsilInstructionType.Return, null);
	}

	/// <summary>
	/// Inlines a function call. Pointer parameters refer to the caller's variables; a function with more than one block runs
	/// inside a one-pass loop, so that a return in the middle is a break.
	/// </summary>
	private void InlineCall(SpirvInstruction instruction)
	{
		if (!module.Functions.TryGetValue(instruction[2], out SpirvFunction? callee))
		{
			throw new SpirvException($"Function %{instruction[2]} does not exist.");
		}
		if (inlineDepth >= MaxInlineDepth)
		{
			throw new SpirvException("Function calls are nested too deeply.");
		}
		for (int i = 0; i < callee.Parameters.Count; i++)
		{
			SpirvInstruction parameter = callee.Parameters[i];
			uint argument = instruction[3 + i];
			if (module.GetType(parameter[0]).Kind == SpirvTypeKind.Pointer)
			{
				paths[parameter[1]] = ResolvePointer(argument);
			}
			else
			{
				values[parameter[1]] = GetValue(argument);
			}
		}
		SpirvType resultType = GetResultType(instruction);
		UsilOperand? result = resultType.Kind == SpirvTypeKind.Void ? null : DefineResult(instruction);
		bool wrapped = callee.Blocks.Count > 1;
		inlineDepth++;
		constructs.Add(new Construct(ConstructKind.Function, 0, 0, 0, result, wrapped));
		if (wrapped)
		{
			Emit(UsilInstructionType.Loop, null);
		}
		EmitRegion(callee.Blocks[0].Label, 0);
		if (wrapped)
		{
			Emit(UsilInstructionType.Break, null);
			Emit(UsilInstructionType.EndLoop, null);
		}
		constructs.RemoveAt(constructs.Count - 1);
		inlineDepth--;
	}

	private bool HasPhiCopies(uint from, uint to)
	{
		return phisByBlock.TryGetValue(to, out List<SpirvInstruction>? phis) && phis.Any(p => FindIncoming(p, from) is not null);
	}

	private static uint? FindIncoming(SpirvInstruction phi, uint from)
	{
		for (int k = 2; k + 1 < phi.OperandCount; k += 2)
		{
			if (phi[k + 1] == from)
			{
				return phi[k];
			}
		}
		return null;
	}

	/// <summary>
	/// Writes the values the phis of <paramref name="to"/> take on the edge from <paramref name="from"/>.
	/// </summary>
	/// <remarks>
	/// All phis of a block change at once. When one phi reads another phi of the same block, the values are copied to scratch
	/// registers first, so that no phi reads a value already overwritten.
	/// </remarks>
	private void EmitPhiCopies(uint from, uint to)
	{
		if (!phisByBlock.TryGetValue(to, out List<SpirvInstruction>? phis))
		{
			return;
		}
		HashSet<int> phiRegisters = phis.Select(p => registers[p[1]]).ToHashSet();
		List<(UsilOperand Dest, UsilOperand Source)> copies = [];
		bool conflict = false;
		foreach (SpirvInstruction phi in phis)
		{
			if (FindIncoming(phi, from) is not { } incoming)
			{
				continue;
			}
			UsilOperand dest = Copy(values[phi[1]].Operand!);
			UsilOperand source = Read(incoming, dest.Mask.Length);
			conflict |= source.OperandType == UsilOperandType.TempRegister && phiRegisters.Contains(source.RegisterIndex) && source.RegisterIndex != dest.RegisterIndex;
			copies.Add((dest, source));
		}
		if (!conflict)
		{
			foreach ((UsilOperand dest, UsilOperand source) in copies)
			{
				if (!(source.OperandType == dest.OperandType && source.RegisterIndex == dest.RegisterIndex && source.Mask.AsSpan().SequenceEqual(dest.Mask)))
				{
					EmitMove(dest, source);
				}
			}
			return;
		}
		List<UsilOperand> scratch = [];
		foreach ((UsilOperand dest, UsilOperand source) in copies)
		{
			UsilOperand copy = NewTemporary(dest.Mask.Length);
			EmitMove(copy, source);
			scratch.Add(copy);
		}
		for (int i = 0; i < copies.Count; i++)
		{
			EmitMove(copies[i].Dest, Copy(scratch[i]));
		}
	}
}
