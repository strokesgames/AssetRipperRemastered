using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.ShaderDecompiler.Dxil.ControlFlow;

/// <summary>
/// Turns the reducible control flow graph of a function into structured statements: if/else, switch, endless loops with
/// break and continue, and return.
/// </summary>
/// <remarks>
/// <para>
/// A conditional branch becomes an if/else whose branches run until the branch's merge point (see
/// <see cref="DxilControlFlowGraph.GetMerge"/>), after which the sequence continues. Inside a loop, an edge to the header
/// is a continue and an edge to the loop's follow block is a break. When one side of a branch only leaves or repeats the
/// loop it becomes <c>if (...) break;</c> and the other side continues in sequence, the shape FXC itself emits.
/// </para>
/// <para>
/// An edge out of a loop to a block other than its follow, such as a return from inside the loop, is written by
/// inlining the path from that block until it reaches the follow (then a break) or returns. A block reached on several
/// paths that do not meet at a merge point is inlined on each; both keep the program's behavior, and a budget on the
/// number of emitted blocks stops pathological growth.
/// </para>
/// <para>
/// Phi nodes are not written as statements. Each edge into a block with phi nodes gets a <see cref="DxilEdgeNode"/>
/// exactly where control passes along that edge, which avoids the lost-copy problem of critical edges.
/// </para>
/// Shapes that need a multi-level break or continue, or a loop break from inside a switch, are rejected with a
/// <see cref="DxilException"/>.
/// </remarks>
internal sealed class DxilStructurizer
{
	private const int MaxDepth = 256;

	private readonly DxilControlFlowGraph graph;
	private readonly int budget;
	private int emittedBlocks;
	private int depth;

	private DxilStructurizer(DxilControlFlowGraph graph)
	{
		this.graph = graph;
		budget = graph.Blocks.Count * 8 + 64;
	}

	/// <summary>
	/// Where emission happens: the loop whose header and follow are continue and break targets, the loop that encloses
	/// the statements in the output, the block that ends the current sequence and whether a break would end a switch.
	/// </summary>
	private sealed record class Context(DxilLoop? Loop, DxilLoop? Lexical, LlvmBasicBlock? Stop, bool InSwitch);

	/// <summary>
	/// Structures the function analyzed by <paramref name="graph"/>.
	/// </summary>
	/// <exception cref="DxilException">The control flow has a shape that cannot be written with structured statements.</exception>
	public static List<DxilStructuredNode> Structurize(DxilControlFlowGraph graph)
	{
		DxilStructurizer structurizer = new(graph);
		return structurizer.EmitSequence(graph.Blocks[0], new Context(null, null, null, false));
	}

	/// <summary>
	/// Whether control can reach the end of <paramref name="nodes"/>.
	/// </summary>
	public static bool FallsThrough(List<DxilStructuredNode> nodes)
	{
		if (nodes.Count == 0)
		{
			return true;
		}
		return nodes[^1] switch
		{
			DxilJumpNode => false,
			DxilIfNode node => FallsThrough(node.Then) || FallsThrough(node.Else),
			DxilSwitchNode node => !node.Cases.Any(c => c.IsDefault) || node.Cases.Any(c => FallsThrough(c.Body) || EndsWithBreak(c.Body)),
			DxilLoopNode node => ContainsLoopBreak(node.Body),
			_ => true,
		};
	}

	private static bool EndsWithBreak(List<DxilStructuredNode> nodes)
	{
		return nodes.Count > 0 && nodes[^1] is DxilJumpNode { Kind: DxilJumpKind.Break };
	}

	private static bool ContainsLoopBreak(List<DxilStructuredNode> nodes)
	{
		foreach (DxilStructuredNode node in nodes)
		{
			switch (node)
			{
				case DxilJumpNode { Kind: DxilJumpKind.Break }:
					return true;
				case DxilIfNode ifNode when ContainsLoopBreak(ifNode.Then) || ContainsLoopBreak(ifNode.Else):
					return true;
			}
		}
		return false;
	}

	private List<DxilStructuredNode> EmitSequence(LlvmBasicBlock start, Context context)
	{
		if (++depth > MaxDepth)
		{
			throw new DxilException("The control flow is nested too deeply.");
		}
		List<DxilStructuredNode> nodes = [];
		LlvmBasicBlock? block = start;
		while (block is not null && block != context.Stop)
		{
			if (++emittedBlocks > budget)
			{
				throw new DxilException("Structuring the control flow would duplicate too much code.");
			}
			if (graph.GetLoopWithHeader(block) is { } loop)
			{
				nodes.Add(EmitLoop(loop, context));
				block = loop.Follow is null ? null : Goto(null, loop.Follow, context, nodes);
				continue;
			}
			nodes.Add(new DxilBlockNode(block));
			block = EmitTerminator(block, context, nodes);
		}
		depth--;
		return nodes;
	}

	private DxilLoopNode EmitLoop(DxilLoop loop, Context context)
	{
		Context inner = new(loop, loop, null, false);
		DxilLoopNode node = new(loop.Header);
		node.Body.Add(new DxilBlockNode(loop.Header));
		LlvmBasicBlock? next = EmitTerminator(loop.Header, inner, node.Body);
		if (next is not null)
		{
			node.Body.AddRange(EmitSequence(next, inner));
		}
		if (FallsThrough(node.Body))
		{
			throw new DxilException($"The body of the loop at {loop.Header} does not end in a jump.");
		}
		return node;
	}

	/// <summary>
	/// Emits the terminator of <paramref name="block"/> and returns the block the sequence continues with, or null.
	/// </summary>
	private LlvmBasicBlock? EmitTerminator(LlvmBasicBlock block, Context context, List<DxilStructuredNode> nodes)
	{
		LlvmInstruction terminator = block.Terminator ?? throw new DxilException($"Block {block} has no terminator.");
		switch (terminator.Opcode)
		{
			case LlvmOpcode.Return:
			case LlvmOpcode.Unreachable:
				nodes.Add(new DxilJumpNode(DxilJumpKind.Return));
				return null;
			case LlvmOpcode.Branch when terminator.Targets.Length == 1 || terminator.Targets[0] == terminator.Targets[1]:
				return Goto(block, terminator.Targets[0], context, nodes);
			case LlvmOpcode.Branch:
				return EmitConditional(block, terminator.Targets[0], terminator.Targets[1], context, nodes);
			case LlvmOpcode.Switch:
				return EmitSwitch(block, terminator, context, nodes);
			default:
				throw new DxilException($"Block {block} ends with {terminator.Opcode}.");
		}
	}

	private LlvmBasicBlock? EmitConditional(LlvmBasicBlock block, LlvmBasicBlock whenTrue, LlvmBasicBlock whenFalse, Context context, List<DxilStructuredNode> nodes)
	{
		bool trueJumps = IsLoopJump(whenTrue, context);
		bool falseJumps = IsLoopJump(whenFalse, context);
		if (trueJumps || falseJumps)
		{
			// A side that only breaks or continues becomes if (c) break; and the other side follows in sequence.
			// When both sides jump, the break is tested and the continue follows.
			bool exitOnFalse = falseJumps && !(trueJumps && whenFalse == context.Loop!.Header);
			DxilIfNode exit = new(block, exitOnFalse);
			Goto(block, exitOnFalse ? whenFalse : whenTrue, context, exit.Then);
			nodes.Add(exit);
			return Goto(block, exitOnFalse ? whenTrue : whenFalse, context, nodes);
		}

		LlvmBasicBlock? merge = graph.GetMerge(block);
		Context branchContext = context with { Stop = merge ?? context.Stop };
		DxilIfNode node = new(block, false);
		EmitBranch(block, whenTrue, branchContext, node.Then);
		EmitBranch(block, whenFalse, branchContext, node.Else);
		if (node.Then.Count == 0 && node.Else.Count > 0)
		{
			DxilIfNode negated = new(block, true);
			negated.Then.AddRange(node.Else);
			node = negated;
		}
		if (node.Then.Count > 0 || node.Else.Count > 0)
		{
			nodes.Add(node);
		}
		return merge ?? context.Stop;
	}

	private LlvmBasicBlock? EmitSwitch(LlvmBasicBlock block, LlvmInstruction terminator, Context context, List<DxilStructuredNode> nodes)
	{
		LlvmBasicBlock? merge = graph.GetMerge(block);
		Context caseContext = context with { Stop = merge ?? context.Stop, InSwitch = true };
		DxilSwitchNode node = new(block);
		List<LlvmBasicBlock> targets = [];
		Dictionary<LlvmBasicBlock, List<LlvmValue>> values = [];
		for (int i = 0; i < terminator.Targets.Length; i++)
		{
			LlvmBasicBlock target = terminator.Targets[i];
			if (!values.TryGetValue(target, out List<LlvmValue>? list))
			{
				list = [];
				values.Add(target, list);
				targets.Add(target);
			}
			if (i > 0)
			{
				// Operand 0 is the condition; operand i is the value of case i.
				list.Add(terminator.Operands[i]);
			}
		}
		// The default case goes last, after the cases that have values.
		LlvmBasicBlock defaultTarget = terminator.Targets[0];
		targets.Remove(defaultTarget);
		targets.Add(defaultTarget);
		foreach (LlvmBasicBlock target in targets)
		{
			List<DxilStructuredNode> body = [];
			EmitBranch(block, target, caseContext, body);
			if (FallsThrough(body))
			{
				body.Add(new DxilJumpNode(DxilJumpKind.Break));
			}
			node.Cases.Add((values[target], target == defaultTarget, body));
		}
		nodes.Add(node);
		return merge ?? context.Stop;
	}

	private void EmitBranch(LlvmBasicBlock from, LlvmBasicBlock to, Context context, List<DxilStructuredNode> nodes)
	{
		LlvmBasicBlock? next = Goto(from, to, context, nodes);
		if (next is not null && next != context.Stop)
		{
			nodes.AddRange(EmitSequence(next, context));
		}
	}

	private static bool IsLoopJump(LlvmBasicBlock target, Context context)
	{
		return context.Loop is { } loop && loop == context.Lexical && (target == loop.Header || target == loop.Follow)
			&& !(target == loop.Follow && context.InSwitch);
	}

	/// <summary>
	/// Emits the transfer along the edge <paramref name="from"/> -> <paramref name="to"/> and returns the block the
	/// sequence continues with, or null when the transfer was a jump.
	/// </summary>
	private LlvmBasicBlock? Goto(LlvmBasicBlock? from, LlvmBasicBlock to, Context context, List<DxilStructuredNode> nodes)
	{
		if (from is not null && to.Instructions.Any(i => i.Opcode == LlvmOpcode.Phi))
		{
			nodes.Add(new DxilEdgeNode(from, to));
		}
		if (to == context.Stop)
		{
			return to;
		}
		if (context.Loop is not { } loop)
		{
			return to;
		}
		if (to == loop.Header)
		{
			AddLoopJump(DxilJumpKind.Continue, context, nodes);
			return null;
		}
		if (to == loop.Follow)
		{
			AddLoopJump(DxilJumpKind.Break, context, nodes);
			return null;
		}
		if (loop.Body.Contains(to))
		{
			return to;
		}

		// An exit to another block: write the path from it until it reaches the follow, then break.
		for (DxilLoop? outer = loop.Parent; outer is not null; outer = outer.Parent)
		{
			if (to == outer.Header || to == outer.Follow)
			{
				throw new DxilException($"The edge to {to} leaves several loops at once.");
			}
		}
		List<DxilStructuredNode> path = EmitSequence(to, new Context(loop.Parent, context.Lexical, loop.Follow, context.InSwitch));
		nodes.AddRange(path);
		if (FallsThrough(path))
		{
			AddLoopJump(DxilJumpKind.Break, context, nodes);
		}
		return null;
	}

	private static void AddLoopJump(DxilJumpKind kind, Context context, List<DxilStructuredNode> nodes)
	{
		if (context.Loop != context.Lexical)
		{
			throw new DxilException("A loop exit path jumps to an enclosing loop.");
		}
		if (kind == DxilJumpKind.Break && context.InSwitch)
		{
			throw new DxilException("A loop is left from inside a switch.");
		}
		nodes.Add(new DxilJumpNode(kind));
	}
}
