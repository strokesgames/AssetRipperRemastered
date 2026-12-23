using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

internal class ControlFlowGraphTests
{
	private const ulong CodeAddress = 0x180001000;
	private const ulong ThrowHelper = 0x180009000;
	private const ulong OtherFunction = CodeAddress + 0x40;

	[Test]
	public async Task BlocksEndAtJumpsAndStartAtTheirTargets()
	{
		ControlFlowGraph graph = Create(c =>
		{
			Label other = c.CreateLabel();
			Label end = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(other);
			c.mov(eax, 1);
			c.Label(ref end);
			c.nop();
			c.ret();
			c.Label(ref other);
			c.mov(eax, 2);
			c.jmp(end);
		});
		NativeBlock[] blocks = [.. graph.Blocks];

		using (Assert.Multiple())
		{
			await Assert.That(blocks.Select(b => b.Instructions.Length).SequenceEqual([2, 1, 2, 2])).IsTrue();
			await Assert.That(blocks.Select(b => b.Last.FlowControl).SequenceEqual([FlowControl.ConditionalBranch, FlowControl.Next, FlowControl.Return, FlowControl.UnconditionalBranch])).IsTrue();
			await Assert.That(blocks[1].End).IsEqualTo(blocks[2].Address);
			await Assert.That(graph.FindBlock(blocks[2].Address)).IsSameReferenceAs(blocks[2]);
			await Assert.That(graph.FindBlock(blocks[2].Address + 1)).IsNull();
		}
	}

	[Test]
	public async Task NothingIsReachedBehindACallThatNeverReturns()
	{
		// What follows does not even decode.
		ControlFlowGraph graph = Create(c =>
		{
			c.call(ThrowHelper);
			c.db((byte)0x06);
		});

		await Assert.That(graph.Blocks.Single().Instructions.Length).IsEqualTo(1);
	}

	[Test]
	public async Task ProblemsMatterOnlyWhereTheyAreReached()
	{
		Label broken = default;
		ControlFlowGraph graph = Create(c =>
		{
			broken = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(broken);
			c.ret();
			c.Label(ref broken);
			c.db((byte)0x06);
		});
		NativeBlock first = graph.GetBlock(CodeAddress);

		using (Assert.Multiple())
		{
			await Assert.That(graph.GetBlock(first.End).Last.FlowControl).IsEqualTo(FlowControl.Return);
			await Assert.That(FindReason(() => graph.GetBlock(first.Last.NearBranchTarget))).IsEqualTo(StubReason.UndecodableCode);
			await Assert.That(FindReason(() => graph.GetBlock(CodeAddress + 0x1000))).IsEqualTo(StubReason.JumpOutOfMethod);
		}
	}

	[Test]
	public async Task OverlappingInstructionsAreRefused()
	{
		await Assert.That(FindReason(() => Create(c =>
		{
			// The second jump leads into the middle of the first instruction.
			c.db((byte)0xB8, (byte)0xC3, (byte)0xC3, (byte)0xC3, (byte)0xC3);
			c.db((byte)0xEB, (byte)0xFA);
		}))).IsEqualTo(StubReason.UndecodableCode);
	}

	[Test]
	public async Task AJumpToAnotherFunctionLeavesACodeOfUnknownLength()
	{
		static void Assemble(Assembler c)
		{
			c.jmp(OtherFunction);
			while (c.Instructions.Count < 0x50)
			{
				c.nop();
			}
			c.ret();
		}

		ControlFlowGraph exact = Create(Assemble, true);
		ControlFlowGraph open = Create(Assemble, false);
		NativeInstruction jump = exact.GetBlock(CodeAddress).Last;

		using (Assert.Multiple())
		{
			await Assert.That(exact.TryGetInnerTarget(jump, out ulong target)).IsTrue();
			await Assert.That(target).IsEqualTo(OtherFunction);
			await Assert.That(exact.Blocks.Count).IsEqualTo(2);
			await Assert.That(open.TryGetInnerTarget(jump, out _)).IsFalse();
			await Assert.That(open.Blocks.Count).IsEqualTo(1);
		}
	}

	[Test]
	public async Task AMethodCanHaveSeveralParts()
	{
		byte[] first = Assemble(c => c.jmp(CodeAddress + 0x1000), CodeAddress);
		byte[] second = Assemble(c => c.ret(), CodeAddress + 0x1000);
		MethodCode code = new(CodeAddress, [new CodeRange(CodeAddress, (uint)first.Length), new CodeRange(CodeAddress + 0x1000, (uint)second.Length)], [[.. first], [.. second]], true);
		ControlFlowGraph graph = new(code, EngineLimits.Default, a => false, a => false);

		await Assert.That(graph.GetBlock(CodeAddress + 0x1000).Last.FlowControl).IsEqualTo(FlowControl.Return);
	}

	private static ControlFlowGraph Create(Action<Assembler> assemble, bool isExact = true)
	{
		byte[] bytes = Assemble(assemble, CodeAddress);
		MethodCode code = new(CodeAddress, [new CodeRange(CodeAddress, (uint)bytes.Length)], [[.. bytes]], isExact);
		return new ControlFlowGraph(code, EngineLimits.Default, a => a is ThrowHelper or OtherFunction, a => a == ThrowHelper);
	}

	private static byte[] Assemble(Action<Assembler> assemble, ulong address)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		return stream.ToArray();
	}

	private static StubReason? FindReason(Func<object> action)
	{
		try
		{
			action();
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}
}
