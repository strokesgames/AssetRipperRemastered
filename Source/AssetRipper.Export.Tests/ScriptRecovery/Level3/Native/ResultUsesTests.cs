using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The first instruction that reads the result of a call.
/// </summary>
internal class ResultUsesTests
{
	private const ulong Address = 0x180010000;
	private const ulong Callee = 0x180020000;

	private readonly LifterHarness harness = new(NativePlatform.Windows);

	[Test]
	public async Task TheFirstReadCounts()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(c => c.test(al, al))).IsEqualTo(new ResultUse(8, false, null));
			await Assert.That(Find(c => c.movzx(ebx, al))).IsEqualTo(new ResultUse(8, false, false));
			await Assert.That(Find(c => c.movsx(ebx, ax))).IsEqualTo(new ResultUse(16, false, true));
			await Assert.That(Find(c => c.add(ebx, eax))).IsEqualTo(new ResultUse(32, false, null));
			await Assert.That(Find(c => c.mov(rbx, rax))).IsEqualTo(new ResultUse(64, false, null));
			await Assert.That(Find(c => c.mulss(xmm6, xmm0))).IsEqualTo(new ResultUse(32, true, null));
			await Assert.That(Find(c => c.cvtsd2ss(xmm6, xmm0))).IsEqualTo(new ResultUse(64, true, null));
			await Assert.That(Find(c => c.movaps(xmm6, xmm0))).IsEqualTo(new ResultUse(0, true, null));
		}
	}

	[Test]
	public async Task NothingIsKnownWithoutARead()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(c => c.mov(ebx, eax))).IsNull().Because("a compiler can copy more than the result has");
			await Assert.That(Find(c => c.mov(eax, 5))).IsNull();
			await Assert.That(Find(c => c.xor(eax, eax))).IsNull();
			await Assert.That(Find(c => c.call(Callee))).IsNull();
		}
	}

	[Test]
	public async Task TheReturnOfTheMethodIsAUse()
	{
		ManagedMethod getHealth = harness.Game.FindMethod("Unit", "GetHealth");
		ControlFlowGraph graph = CreateGraph(c => c.nop());

		using (Assert.Multiple())
		{
			await Assert.That(ResultUses.Find(getHealth, graph, Address, false)).IsEqualTo(new ResultUse(32, false, null));
			await Assert.That(ResultUses.Find(getHealth, graph, Address, true)).IsEqualTo(new ResultUse(32, false, null));
			await Assert.That(ResultUses.Find(harness.Game.FindMethod("Unit", "Tick"), graph, Address, false)).IsNull();
		}
	}

	private ResultUse? Find(Action<Assembler> use)
	{
		return ResultUses.Find(harness.Game.FindMethod("Unit", "Tick"), CreateGraph(use), Address, false);
	}

	private static ControlFlowGraph CreateGraph(Action<Assembler> use)
	{
		Assembler assembler = new(64);
		Label next = assembler.CreateLabel();
		assembler.call(Callee);
		assembler.jmp(next);
		assembler.nop();
		assembler.Label(ref next);
		assembler.mov(rcx, rdx);
		use(assembler);
		assembler.ret();
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), Address);
		byte[] bytes = stream.ToArray();
		MethodCode code = new(Address, [new CodeRange(Address, (uint)bytes.Length)], [[.. bytes]], true);
		return new ControlFlowGraph(code, EngineLimits.Default, _ => false, _ => false);
	}
}
