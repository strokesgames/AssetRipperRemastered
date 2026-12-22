using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// What the runtime adds to a method is left out only if it does nothing else.
/// </summary>
internal class RuntimeIdiomTests
{
	private const int StaticFields = 184;
	private const int ConstructorFinished = 224;
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	[Test]
	public async Task AMetadataGuardLeavesNothingBehind()
	{
		LiftedMethod lifted = LiftWithGuard(c => { });
		LiftedMethod withBarrier = LiftWithGuard(c => c.@lock.or(__dword_ptr[rsp], 0));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects).IsEmpty();
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.StringLiteral("unit"));
			await Assert.That(withBarrier.Blocks[0].Effects).IsEmpty().Because("the barrier belongs to the flag");
		}
	}

	[Test]
	public async Task AMetadataGuardMustDoNothingElse()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReasonWithGuard(c => c.mov(__dword_ptr[rbx + 0x10], 1))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
			await Assert.That(FindReasonWithGuard(c => c.call(harness.Binary.GetAddress(Game.FindMethod("Unit", "Enlist"))!.Value))).IsEqualTo(StubReason.ControlFlow).Because("it calls a method");
			await Assert.That(FindReasonWithGuard(c =>
			{
				Label skip = c.CreateLabel();
				c.test(eax, eax);
				c.je(skip);
				c.nop();
				c.Label(ref skip);
			})).IsEqualTo(StubReason.ControlFlow).Because("it branches");
		}
	}

	[Test]
	public async Task RegistersThatOnlyTheGuardChangesAreUndefined()
	{
		StubReason? changed = harness.FindReason("Unit", "SetHealth", c =>
		{
			// The argument is in a register that the call in the guard overwrites.
			c.mov(rbx, rcx);
			harness.LoadMetadata(c, ["unit"]);
			c.mov(__dword_ptr[rbx + 0x10], edx);
			c.ret();
		});
		StubReason? saved = harness.FindReason("Unit", "SetHealth", c =>
		{
			c.mov(__qword_ptr[rsp + 8], rbx);
			c.push(rdi);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.mov(edi, edx);
			harness.LoadMetadata(c, ["unit"]);
			c.mov(__dword_ptr[rbx + 0x10], edi);
			c.mov(rbx, __qword_ptr[rsp + 0x30]);
			c.add(rsp, 0x20);
			c.pop(rdi);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(changed).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(saved).IsNull();
		}
	}

	[Test]
	public async Task ANarrowArgumentSurvivesAGuardThatSavesIt()
	{
		// One way still has the argument with an undefined rest, the other one has loaded it with zeros above.
		LiftedMethod lifted = harness.Lift("Unit", "SetHealth", c =>
		{
			c.mov(__dword_ptr[rsp + 0x10], edx);
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			harness.LoadMetadata(c, ["unit"], () => c.mov(edx, __dword_ptr[rsp + 0x38]));
			c.mov(__dword_ptr[rbx + 0x10], edx);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Effects.Single().Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Int32));
	}

	[Test]
	public async Task AGuardCanBeAtTheEndOfTheMethod()
	{
		LiftedMethod lifted = harness.Lift("Unit", "Describe", c =>
		{
			Label load = c.CreateLabel();
			Label loaded = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 0));
			c.je(load);
			c.Label(ref loaded);
			LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot("unit"));
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref load);
			c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(harness.Binary.GetSlot("unit"))));
			c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
			c.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 1));
			c.jmp(loaded);
		});

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.StringLiteral("unit"));
	}

	[Test]
	public async Task AClassInitializationIsAnEffectOnlyOnce()
	{
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c => AccessRegistryTwice(c, c2 => { }));

		await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ClassInitialization, EffectKind.Store, EffectKind.Store])).IsTrue();
	}

	[Test]
	public async Task AClassInitializationMustDoNothingElse()
	{
		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "GetHealth", c => AccessRegistryTwice(c, c2 => c2.mov(__dword_ptr[rbx + 0x10], 1)))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(harness.FindReason("Unit", "GetHealth", c => AccessRegistryTwice(c, c2 => c2.mfence()))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(harness.FindReason("Unit", "GetHealth", c => AccessRegistryTwice(c, c2 => c2.@lock.add(__dword_ptr[rbx + 0x10], 1)))).IsEqualTo(StubReason.UnsupportedInstruction);
		}
	}

	[Test]
	public async Task ANullCheckIsAnEffectOnlyOnceAndNotForThis()
	{
		LiftedMethod lifted = harness.Lift("Unit", "Attack", c =>
		{
			Label fail = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(fail);
			c.test(rdx, rdx);
			c.je(fail);
			c.mov(__dword_ptr[rdx + 0x10], 1);
			c.test(rdx, rdx);
			c.je(fail);
			c.mov(__byte_ptr[rdx + 0x14], 1);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref fail);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Store, EffectKind.Store])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments[0]).IsSameReferenceAs(Terms.Argument(1, Game.Unit));
		}
	}

	[Test]
	public async Task ACheckMustOnlyThrow()
	{
		StubReason? Check(Action<Assembler> beforeThrow)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				Label fail = c.CreateLabel();
				c.sub(rsp, 0x28);
				c.test(rdx, rdx);
				c.je(fail);
				c.add(rsp, 0x28);
				c.ret();
				c.Label(ref fail);
				beforeThrow(c);
				c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
				c.int3();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Check(c => c.mov(__qword_ptr[rsp + 0x20], rcx))).IsNull().Because("the stack of the method is gone anyway");
			await Assert.That(Check(c => c.mov(__dword_ptr[rcx + 0x10], 0))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(Check(c => c.idiv(ecx))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(Check(c => c.@lock.or(__dword_ptr[rsp], 0))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(Check(c => c.call(harness.Binary.GetAddress(Game.FindMethod("Unit", "Enlist"))!.Value))).IsEqualTo(StubReason.ControlFlow);
		}
	}

	[Test]
	public async Task AThrowHelperMustNeverReturn()
	{
		harness.Services = harness.Services with { Helpers = new ReturningHelpers(harness.Binary) };

		await Assert.That(harness.FindReason("Unit", "Attack", c =>
		{
			Label fail = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rdx, rdx);
			c.je(fail);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref fail);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		})).IsEqualTo(StubReason.ControlFlow);
	}

	[Test]
	public async Task ANullCheckOfANumberIsRefused()
	{
		await Assert.That(harness.FindReason("Unit", "SetHealth", c =>
		{
			Label fail = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(edx, edx);
			c.je(fail);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref fail);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		})).IsEqualTo(StubReason.Throw);
	}

	[Test]
	public async Task AWriteBarrierBelongsToAStore()
	{
		StubReason? Barrier(int offset)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				c.sub(rsp, 0x28);
				c.mov(__qword_ptr[rcx + 0x28], rdx);
				c.add(rcx, offset);
				c.call(harness.Binary.GetHelper(HelperRole.WriteBarrier));
				c.add(rsp, 0x28);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Barrier(0x28)).IsNull();
			await Assert.That(Barrier(0x20)).IsEqualTo(StubReason.UnknownNativeFunction);
		}
	}

	[Test]
	public async Task AMemoryBarrierIsKept()
	{
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			c.mov(eax, __dword_ptr[rcx + 0x10]);
			c.@lock.or(__dword_ptr[rsp], 0);
			c.add(eax, __dword_ptr[rcx + 0x10]);
			c.mfence();
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.MemoryBarrier, EffectKind.MemoryBarrier])).IsTrue();
			await Assert.That(lifted.Blocks[0].Exit.Value!.Arguments.Length).IsEqualTo(2).Because("the field can have changed in between");
		}
	}

	[Test]
	public async Task GuardsAreLimited()
	{
		harness.Terms = new TermFactory(EngineLimits.Default with { Guards = 1 });

		await Assert.That(harness.FindReason("Unit", "GetHealth", c => AccessRegistryTwice(c, c2 => { }))).IsEqualTo(StubReason.PassLimit);
	}

	private LiftedMethod LiftWithGuard(Action<Assembler> more)
	{
		return harness.Lift("Unit", "Describe", c => DescribeWithGuard(c, more));
	}

	private StubReason? FindReasonWithGuard(Action<Assembler> more)
	{
		return harness.FindReason("Unit", "Describe", c => DescribeWithGuard(c, more));
	}

	private void DescribeWithGuard(Assembler c, Action<Assembler> more)
	{
		c.push(rbx);
		c.sub(rsp, 0x20);
		c.mov(rbx, rcx);
		harness.LoadMetadata(c, ["unit"], () => more(c));
		LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot("unit"));
		c.add(rsp, 0x20);
		c.pop(rbx);
		c.ret();
	}

	/// <summary>
	/// Sets two static fields of another class, which is initialized before each access.
	/// </summary>
	private void AccessRegistryTwice(Assembler c, Action<Assembler> more)
	{
		ulong slot = harness.Binary.GetSlot(Game.Registry);
		c.push(rbx);
		c.sub(rsp, 0x20);
		c.mov(rbx, rcx);
		harness.LoadMetadata(c, [Game.Registry]);
		for (int i = 0; i < 2; i++)
		{
			Label ready = c.CreateLabel();
			LifterHarness.LoadGlobal(c, rcx, slot);
			c.cmp(__dword_ptr[rcx + ConstructorFinished], 0);
			c.jne(ready);
			c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
			more(c);
			c.Label(ref ready);
			LifterHarness.LoadGlobal(c, rcx, slot);
			c.mov(rcx, __qword_ptr[rcx + StaticFields]);
			c.mov(__qword_ptr[rcx], 0);
		}
		c.xor(eax, eax);
		c.add(rsp, 0x20);
		c.pop(rbx);
		c.ret();
	}

	/// <summary>
	/// Helpers of which none is known not to return.
	/// </summary>
	private sealed class ReturningHelpers(IRuntimeHelpers helpers) : IRuntimeHelpers
	{
		public RuntimeHelper? Find(ulong address)
		{
			return helpers.Find(address) is { } helper ? helper with { NeverReturns = false } : null;
		}

		public IReadOnlyList<RuntimeHelper> GetAll(HelperRole role)
		{
			return helpers.GetAll(role);
		}
	}
}
