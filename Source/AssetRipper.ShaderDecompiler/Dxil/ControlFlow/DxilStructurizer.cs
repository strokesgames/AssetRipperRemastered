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
/// <para>
/// A break or continue of a loop that is not the innermost construct a <c>break</c> leaves, such as a jump out of two
/// loops at once or a loop break from inside a switch, sets a jump flag to the id of the pending jump and breaks out of
/// the innermost switch or loop. A <see cref="DxilFlagCheckNode"/> right after that construct either takes the jump, when
/// its loop is now the innermost one, or breaks out of the next construct, until the jump reaches its loop. This is the
/// shape a programmer writes with a boolean, and the shape DXC's structurizer removed.
/// </para>
/// </remarks>
internal sealed class DxilStructurizer
{
	private const int MaxDepth = 256;

	private readonly DxilControlFlowGraph graph;
	private readonly int budget;
	private readonly List<PendingJump> pending = [];
	private int jumpIds;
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
	/// A break or continue that travels through the jump flag until it reaches its loop.
	/// </summary>
	/// <param name="Id">The flag value of the jump.</param>
	/// <param name="Kind">Break or continue.</param>
	/// <param name="Target">The loop the jump breaks or continues.</param>
	private sealed record class PendingJump(int Id, DxilJumpKind Kind, DxilLoop Target)
	{
		/// <summary>
		/// Whether a flag check already takes the jump.
		/// </summary>
		public bool Taken { get; set; }
	}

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
			DxilFlagCheckNode => true,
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
				case DxilFlagCheckNode check when ContainsLoopBreak(check.Body):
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
				int firstPending = pending.Count;
				nodes.Add(EmitLoop(loop, context));
				AddFlagChecks(firstPending, context, nodes, false);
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
		int firstPending = pending.Count;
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
		// Without a merge point or an enclosing stop, every case ends in a jump, so only pending jumps get past the switch.
		AddFlagChecks(firstPending, context, nodes, merge is null && context.Stop is null);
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

		// A jump out of several loops at once travels through the jump flag.
		for (DxilLoop? outer = loop.Parent; outer is not null; outer = outer.Parent)
		{
			if (to == outer.Header || to == outer.Follow)
			{
				AddJump(outer, to == outer.Header ? DxilJumpKind.Continue : DxilJumpKind.Break, context, nodes);
				return null;
			}
		}

		// An exit to another block: write the path from it until it reaches the follow, then break.
		List<DxilStructuredNode> path = EmitSequence(to, new Context(loop.Parent, context.Lexical, loop.Follow, context.InSwitch));
		nodes.AddRange(path);
		if (FallsThrough(path))
		{
			AddLoopJump(DxilJumpKind.Break, context, nodes);
		}
		return null;
	}

	private void AddLoopJump(DxilJumpKind kind, Context context, List<DxilStructuredNode> nodes)
	{
		AddJump(context.Loop!, kind, context, nodes);
	}

	/// <summary>
	/// Emits a break or continue of <paramref name="target"/>: directly when it is the innermost construct the statement
	/// applies to, otherwise through the jump flag.
	/// </summary>
	private void AddJump(DxilLoop target, DxilJumpKind kind, Context context, List<DxilStructuredNode> nodes)
	{
		if (IsDirectJump(target, kind, context))
		{
			nodes.Add(new DxilJumpNode(kind));
			return;
		}
		if (context.Lexical is null && !context.InSwitch)
		{
			throw new DxilException($"A jump to the loop at {target.Header} is not inside that loop.");
		}
		// Jumps to the same place share a flag value, so that one check after a construct covers all of them.
		int id = pending.FirstOrDefault(p => !p.Taken && p.Kind == kind && p.Target == target)?.Id ?? ++jumpIds;
		PendingJump jump = new(id, kind, target);
		pending.Add(jump);
		nodes.Add(new DxilFlagNode(jump.Id));
		nodes.Add(new DxilJumpNode(DxilJumpKind.Break));
	}

	/// <summary>
	/// Whether a break or continue statement written in <paramref name="context"/> applies to <paramref name="target"/>:
	/// both apply to the innermost loop, and neither may be used for a loop inside a switch (FXC rejects continue there,
	/// and break leaves the switch).
	/// </summary>
	private static bool IsDirectJump(DxilLoop target, DxilJumpKind kind, Context context)
	{
		return target == context.Lexical && !context.InSwitch;
	}

	/// <summary>
	/// After a switch or loop, adds a check for every jump that left it through the jump flag and has not reached its
	/// loop: the check takes the jump when it can, or breaks out of the next construct.
	/// </summary>
	/// <param name="firstPending">The number of pending jumps before the construct was emitted.</param>
	/// <param name="context">The context after the construct.</param>
	/// <param name="nodes">The sequence the construct is in.</param>
	/// <param name="onlyThroughFlags">Whether control only gets past the construct through a pending jump, so that the
	/// last one needs no check.</param>
	private void AddFlagChecks(int firstPending, Context context, List<DxilStructuredNode> nodes, bool onlyThroughFlags)
	{
		List<PendingJump> open = [];
		for (int i = firstPending; i < pending.Count; i++)
		{
			if (!pending[i].Taken && !open.Any(p => p.Id == pending[i].Id))
			{
				open.Add(pending[i]);
			}
		}
		for (int i = 0; i < open.Count; i++)
		{
			PendingJump jump = open[i];
			DxilFlagCheckNode check = new(jump.Id);
			if (IsDirectJump(jump.Target, jump.Kind, context))
			{
				foreach (PendingJump same in pending)
				{
					if (same.Id == jump.Id)
					{
						same.Taken = true;
					}
				}
				check.Body.Add(new DxilFlagNode(0));
				check.Body.Add(new DxilJumpNode(jump.Kind));
			}
			else if (context.Lexical is null && !context.InSwitch)
			{
				throw new DxilException($"A jump to the loop at {jump.Target.Header} leaves the function's loops.");
			}
			else
			{
				check.Body.Add(new DxilJumpNode(DxilJumpKind.Break));
			}
			if (onlyThroughFlags && i == open.Count - 1)
			{
				nodes.AddRange(check.Body);
			}
			else
			{
				nodes.Add(check);
			}
		}
	}
}
