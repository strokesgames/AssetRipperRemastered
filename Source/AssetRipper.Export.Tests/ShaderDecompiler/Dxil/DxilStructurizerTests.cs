using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Dxil.ControlFlow;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Tests for structuring control flow graphs, written as compact text: <c>bN</c> is block N, <c>eA&gt;B</c> the phi copies
/// of edge A -&gt; B.
/// </summary>
internal class DxilStructurizerTests
{
	[Test]
	public async Task ADiamondBecomesIfElseFollowedByTheMerge()
	{
		ControlFlow cfg = new(4);
		cfg.Branch(0, 1, 2);
		cfg.Jump(1, 3);
		cfg.Jump(2, 3);
		cfg.Return(3);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 if{b1} else{b2} b3 return");
	}

	[Test]
	public async Task ATriangleBecomesIfWithoutElse()
	{
		ControlFlow cfg = new(3);
		cfg.Branch(0, 1, 2);
		cfg.Jump(1, 2);
		cfg.Return(2);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 if{b1} b2 return");
	}

	[Test]
	public async Task PhiCopiesSitOnTheEdgeTheyBelongTo()
	{
		// The edge 0 -> 2 is critical: its copies must only run when the branch goes straight to block 2.
		ControlFlow cfg = new(3);
		cfg.Branch(0, 1, 2);
		cfg.Jump(1, 2);
		cfg.Return(2);
		cfg.AddPhi(2);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 if{b1 e1>2} else{e0>2} b2 return");
	}

	[Test]
	public async Task ALoopTestedAtTheTopBreaksOnItsExitEdge()
	{
		ControlFlow cfg = new(4);
		cfg.Jump(0, 1);
		cfg.Branch(1, 2, 3);
		cfg.Jump(2, 1);
		cfg.Return(3);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 if!{break} b2 continue} b3 return");
	}

	[Test]
	public async Task ARotatedLoopTestsItsBreakAndContinuesInSequence()
	{
		ControlFlow cfg = new(3);
		cfg.Jump(0, 1);
		cfg.Branch(1, 1, 2);
		cfg.Return(2);
		cfg.AddPhi(1);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 e0>1 loop{b1 if!{break} e1>1 continue} b2 return");
	}

	[Test]
	public async Task AReturnFromInsideALoopIsWrittenInPlace()
	{
		ControlFlow cfg = new(6);
		cfg.Jump(0, 1);
		cfg.Branch(1, 2, 5);
		cfg.Branch(2, 3, 4);
		cfg.Return(3);
		cfg.Jump(4, 1);
		cfg.Return(5);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 if!{break} b2 if{b3 return} else{b4 continue}} b5 return");
	}

	[Test]
	public async Task NestedLoopsBreakToTheirOwnFollow()
	{
		ControlFlow cfg = new(6);
		cfg.Jump(0, 1);
		cfg.Branch(1, 2, 5);
		cfg.Branch(2, 2, 3);
		cfg.Jump(3, 4);
		cfg.Jump(4, 1);
		cfg.Return(5);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 if!{break} loop{b2 if!{break} continue} b3 b4 continue} b5 return");
	}

	[Test]
	public async Task SwitchCasesShareBodiesByTarget()
	{
		ControlFlow cfg = new(4);
		cfg.Switch(0, 3, (0, 1), (1, 2), (2, 1));
		cfg.Jump(1, 3);
		cfg.Jump(2, 3);
		cfg.Return(3);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 switch{case 0 2:{b1 break} case 1:{b2 break} default:{break}} b3 return");
	}

	[Test]
	public async Task IrreducibleControlFlowIsRejected()
	{
		ControlFlow cfg = new(3);
		cfg.Branch(0, 1, 2);
		cfg.Jump(1, 2);
		cfg.Jump(2, 1);

		await Assert.That(() => cfg.Structure()).Throws<DxilException>().WithMessageContaining("irreducible", StringComparison.Ordinal);
	}

	[Test]
	public async Task AJumpOutOfTwoLoopsGoesThroughTheJumpFlag()
	{
		// The inner loop {2, 3} breaks to 5, which also follows the outer loop {1, 2, 3, 4}; its exit 3 -> 4 reaches the
		// outer header from inside the inner loop, which takes a flag, a break and a continue after the inner loop.
		ControlFlow cfg = new(6);
		cfg.Jump(0, 1);
		cfg.Branch(1, 2, 5);
		cfg.Branch(2, 3, 5);
		cfg.Branch(3, 2, 4);
		cfg.Jump(4, 1);
		cfg.Return(5);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 if!{break} loop{b2 if!{break} b3 if{continue} b4 flag=1 break} if(flag==1){flag=0 continue} break} b5 return");
	}

	[Test]
	public async Task ABreakOfThreeLoopsIsPassedOnByEachLoop()
	{
		// Loops {1..6}, {2..5} and {3, 4}: block 4 leaves all three at once to 7.
		ControlFlow cfg = new(8);
		cfg.Jump(0, 1);
		cfg.Branch(1, 2, 7);
		cfg.Branch(2, 3, 6);
		cfg.Branch(3, 4, 5);
		cfg.Branch(4, 3, 7);
		cfg.Jump(5, 2);
		cfg.Jump(6, 1);
		cfg.Return(7);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 if!{break} loop{b2 if!{break} loop{b3 if!{break} b4 if{continue} flag=1 break} if(flag==1){break} b5 continue} if(flag==1){flag=0 break} b6 continue} b7 return");
	}

	[Test]
	public async Task ALoopBreakFromInsideASwitchGoesThroughTheJumpFlag()
	{
		// Case 1 and the default case leave the loop {1, 2, 4}; inside the switch a break would only leave the switch, and
		// FXC rejects a continue there, so case 0 continues the loop through the flag too.
		ControlFlow cfg = new(6);
		cfg.Jump(0, 1);
		cfg.Switch(1, 4, (0, 2), (1, 5));
		cfg.Jump(2, 1);
		cfg.Branch(4, 1, 5);
		cfg.Return(5);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 switch{case 0:{b2 flag=1 break} case 1:{flag=2 break} default:{b4 if{flag=1 break} flag=2 break}} if(flag==1){flag=0 continue} flag=0 break} b5 return");
	}

	[Test]
	public async Task LoopExitsFromSeveralCasesShareOneFlagValue()
	{
		// Case 0 leaves the loop {1, 2, 3, 4} or goes on to 4, which the default case also reaches; 4 then repeats or leaves
		// the loop. The cases do not merge inside the loop, so each case gets its own copy of 4.
		ControlFlow cfg = new(6);
		cfg.Jump(0, 1);
		cfg.Switch(1, 3, (0, 2));
		cfg.Branch(2, 5, 4);
		cfg.Jump(3, 4);
		cfg.Branch(4, 1, 5);
		cfg.Return(5);

		await Assert.That(cfg.Structure()).IsEqualTo("b0 loop{b1 switch{case 0:{b2 if{flag=1 break} else{b4 if{flag=2 break} flag=1 break}} default:{b3 b4 if{flag=2 break} flag=1 break}} if(flag==1){flag=0 break} flag=0 continue} b5 return");
	}

	[Test]
	public async Task MergePointsArePostDominatorsInsideTheLoop()
	{
		ControlFlow cfg = new(6);
		cfg.Jump(0, 1);
		cfg.Branch(1, 2, 5);
		cfg.Branch(2, 3, 4);
		cfg.Jump(3, 4);
		cfg.Jump(4, 1);
		cfg.Return(5);
		DxilControlFlowGraph graph = new(cfg.Function);

		using (Assert.Multiple())
		{
			await Assert.That(graph.GetMerge(cfg.Function.Blocks[2])).IsSameReferenceAs(cfg.Function.Blocks[4]);
			await Assert.That(graph.GetMerge(cfg.Function.Blocks[1])).IsNull();
			await Assert.That(graph.GetLoopWithHeader(cfg.Function.Blocks[1])!.Follow).IsSameReferenceAs(cfg.Function.Blocks[5]);
		}
	}

	/// <summary>
	/// Builds a function made of empty blocks with the given edges.
	/// </summary>
	private sealed class ControlFlow
	{
		private readonly LlvmType voidType = CreateType(LlvmTypeKind.Void);
		private readonly LlvmType integerType = CreateType(LlvmTypeKind.Integer);
		private readonly LlvmConstant condition;

		public ControlFlow(int blockCount)
		{
			LlvmType functionType = CreateType(LlvmTypeKind.Function);
			functionType.ElementType = voidType;
			Function = new LlvmFunction(CreateType(LlvmTypeKind.Pointer), functionType);
			for (int i = 0; i < blockCount; i++)
			{
				Function.Blocks.Add(new LlvmBasicBlock(i));
			}
			integerType.Width = 1;
			condition = new LlvmConstant(integerType, LlvmConstantKind.Integer);
		}

		public LlvmFunction Function { get; }

		public void Jump(int from, int to)
		{
			Terminate(from, LlvmOpcode.Branch, [], to);
		}

		public void Branch(int from, int whenTrue, int whenFalse)
		{
			Terminate(from, LlvmOpcode.Branch, [condition], whenTrue, whenFalse);
		}

		public void Return(int block)
		{
			Terminate(block, LlvmOpcode.Return, []);
		}

		public void Switch(int from, int defaultTarget, params (int Value, int Block)[] cases)
		{
			List<LlvmValue> operands = [condition];
			foreach ((int value, int _) in cases)
			{
				LlvmConstant constant = new(integerType, LlvmConstantKind.Integer);
				constant.Bits = (ulong)value;
				operands.Add(constant);
			}
			Terminate(from, LlvmOpcode.Switch, [.. operands], [defaultTarget, .. cases.Select(c => c.Block)]);
		}

		/// <summary>
		/// Puts a phi node at the start of <paramref name="block"/>.
		/// </summary>
		public void AddPhi(int block)
		{
			LlvmBasicBlock target = Function.Blocks[block];
			target.Instructions.Insert(0, new LlvmInstruction(LlvmOpcode.Phi, integerType, target));
		}

		private void Terminate(int from, LlvmOpcode opcode, LlvmValue[] operands, params int[] targets)
		{
			LlvmBasicBlock block = Function.Blocks[from];
			LlvmInstruction terminator = new(opcode, voidType, block);
			terminator.Operands = operands;
			terminator.Targets = [.. targets.Select(t => Function.Blocks[t])];
			block.Instructions.Add(terminator);
			foreach (LlvmBasicBlock target in terminator.Targets)
			{
				if (!block.Successors.Contains(target))
				{
					block.Successors.Add(target);
					target.Predecessors.Add(block);
				}
			}
		}

		public string Structure()
		{
			DxilControlFlowGraph graph = new(Function);
			return Describe(DxilStructurizer.Structurize(graph));
		}

		private static LlvmType CreateType(LlvmTypeKind kind)
		{
			LlvmType type = new();
			type.Kind = kind;
			return type;
		}
	}

	private static string Describe(List<DxilStructuredNode> nodes)
	{
		StringBuilder builder = new();
		foreach (DxilStructuredNode node in nodes)
		{
			if (builder.Length > 0)
			{
				builder.Append(' ');
			}
			builder.Append(node switch
			{
				DxilBlockNode block => $"b{block.Block.Index}",
				DxilEdgeNode edge => $"e{edge.From.Index}>{edge.To.Index}",
				DxilIfNode ifNode => $"if{(ifNode.Negate ? "!" : string.Empty)}{{{Describe(ifNode.Then)}}}{(ifNode.Else.Count > 0 ? $" else{{{Describe(ifNode.Else)}}}" : string.Empty)}",
				DxilLoopNode loop => $"loop{{{Describe(loop.Body)}}}",
				DxilSwitchNode switchNode => $"switch{{{string.Join(" ", switchNode.Cases.Select(c => $"{(c.IsDefault && c.Values.Count == 0 ? "default" : $"case {string.Join(" ", c.Values.Select(v => ((LlvmConstant)v).IntegerValue))}")}:{{{Describe(c.Body)}}}"))}}}",
				DxilJumpNode jump => jump.Kind.ToString().ToLowerInvariant(),
				DxilFlagNode flag => $"flag={flag.Value}",
				DxilFlagCheckNode check => $"if(flag=={check.Id}){{{Describe(check.Body)}}}",
				_ => "?",
			});
		}
		return builder.ToString();
	}
}
