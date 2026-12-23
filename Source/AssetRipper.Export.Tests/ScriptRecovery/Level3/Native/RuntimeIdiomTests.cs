using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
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
	private const int ClassType = 32;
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
	public async Task AGuardCanCompareWithAValueThatIsZero()
	{
		StubReason? Guard(Action<Assembler, Label> test)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				Label loaded = c.CreateLabel();
				Label end = c.CreateLabel();
				c.push(rbx);
				c.sub(rsp, 0x20);
				c.mov(rbx, rdx);
				test(c, end);
				c.AddInstruction(Instruction.Create(Code.Cmp_rm8_r8, LifterHarness.Global(harness.Binary.GuardFlag), bl));
				c.jne(loaded);
				c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(harness.Binary.GetSlot("unit"))));
				c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
				c.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 1));
				c.Label(ref loaded);
				c.nop();
				c.Label(ref end);
				c.add(rsp, 0x20);
				c.pop(rbx);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Guard((c, end) =>
			{
				c.test(rbx, rbx);
				c.jne(end);
			})).IsNull();
			await Assert.That(Guard((c, end) =>
			{
				c.test(rbx, rbx);
				c.je(end);
			})).IsEqualTo(StubReason.ControlFlow).Because("the object is there");
			await Assert.That(Guard((c, end) =>
			{
				c.mov(rax, __qword_ptr[rcx + 0x28]);
				c.test(rax, rax);
				c.jne(end);
			})).IsEqualTo(StubReason.ControlFlow).Because("another object is null");
			await Assert.That(Guard((c, end) =>
			{
				Label join = c.CreateLabel();
				c.cmp(__dword_ptr[rcx + 0x10], 5);
				c.je(join);
				c.test(rbx, rbx);
				c.jne(end);
				c.Label(ref join);
				c.nop();
			})).IsEqualTo(StubReason.ControlFlow).Because("nobody has asked on the other way");
			await Assert.That(Guard((c, end) => c.nop())).IsEqualTo(StubReason.ControlFlow).Because("nobody has asked");
		}
	}

	/// <summary>
	/// The value is not used for anything else, so the block does not know it any more, only that it is zero.
	/// </summary>
	[Test]
	public async Task AClassInitializationCanCompareWithAFieldThatIsNull()
	{
		StubReason? Guard(bool isAsked)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				Label ready = c.CreateLabel();
				Label end = c.CreateLabel();
				c.push(rdi);
				c.push(rsi);
				c.sub(rsp, 0x28);
				c.mov(rsi, rdx);
				harness.LoadMetadata(c, [Game.Registry]);
				c.mov(rdi, __qword_ptr[rsi + 0x28]);
				if (isAsked)
				{
					c.test(rdi, rdi);
				}
				else
				{
					c.cmp(__dword_ptr[rsi + 0x10], 3);
				}
				c.jne(end);
				LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(Game.Registry));
				c.cmp(__dword_ptr[rcx + ConstructorFinished], edi);
				c.jne(ready);
				c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
				c.Label(ref ready);
				c.nop();
				c.Label(ref end);
				c.add(rsp, 0x28);
				c.pop(rsi);
				c.pop(rdi);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Guard(true)).IsNull();
			await Assert.That(Guard(false)).IsEqualTo(StubReason.ControlFlow).Because("the field can hold an object");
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
	public async Task AMetadataGuardMustLoadSomethingAndSetItsVariable()
	{
		StubReason? Guard(bool hasLoad, int distance, int value)
		{
			return harness.FindReason("Unit", "Enlist", c =>
			{
				Label loaded = c.CreateLabel();
				c.sub(rsp, 0x28);
				c.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 0));
				c.jne(loaded);
				if (hasLoad)
				{
					c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(harness.Binary.GetSlot("unit"))));
					c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
				}
				c.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag + (ulong)distance), value));
				c.Label(ref loaded);
				c.add(rsp, 0x28);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Guard(true, 0, 1)).IsNull();
			await Assert.That(Guard(false, 0, 1)).IsEqualTo(StubReason.ControlFlow).Because("it loads nothing");
			await Assert.That(Guard(true, 1, 1)).IsEqualTo(StubReason.ControlFlow).Because("it sets another variable");
			await Assert.That(Guard(true, 0, 0)).IsEqualTo(StubReason.ControlFlow).Because("it would run again");
		}
	}

	[Test]
	public async Task AClassInitializationIsForTheTestedClass()
	{
		await Assert.That(harness.FindReason("Unit", "Enlist", c =>
		{
			Label ready = c.CreateLabel();
			c.sub(rsp, 0x28);
			harness.LoadMetadata(c, [Game.Registry, Game.Unit]);
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(Game.Registry));
			c.cmp(__dword_ptr[rcx + ConstructorFinished], 0);
			c.jne(ready);
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(Game.Unit));
			c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
			c.Label(ref ready);
			c.add(rsp, 0x28);
			c.ret();
		})).IsEqualTo(StubReason.ControlFlow);
	}

	/// <summary>
	/// Some builds call a function for the check instead of testing the reference in the method.
	/// </summary>
	[Test]
	public async Task AFunctionCanCheckForNull()
	{
		LiftedMethod lifted = harness.Lift("Unit", "Attack", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rdx);
			c.mov(rcx, rdx);
			c.call(harness.Binary.GetHelper(HelperRole.CheckNull));
			c.mov(__dword_ptr[rbx + 0x10], 3);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});
		StubReason? number = harness.FindReason("Unit", "SetHealth", c =>
		{
			c.sub(rsp, 0x28);
			c.mov(ecx, edx);
			c.call(harness.Binary.GetHelper(HelperRole.CheckNull));
			c.add(rsp, 0x28);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Store])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments[0]).IsSameReferenceAs(Terms.Argument(1, Game.Unit));
			await Assert.That(number).IsEqualTo(StubReason.NotExpressible);
		}
	}

	[Test]
	public async Task AFunctionCanBeAMemoryBarrier()
	{
		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.mov(__dword_ptr[rbx + 0x10], 3);
			c.call(harness.Binary.GetHelper(HelperRole.MemoryBarrier));
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.MemoryBarrier])).IsTrue();
	}

	[Test]
	[Arguments("Registry", 1)]
	[Arguments("Unit", 0)]
	public async Task OldVersionsAskFirstWhetherThereIsAStaticConstructor(string type, int count)
	{
		const int HasConstructor = 303;
		harness.Binary.HasConstructorBit = (HasConstructor * 8) + 1;
		ManagedType owner = type == "Unit" ? Game.Unit : Game.Registry;

		LiftedMethod Lift(int offset, int mask)
		{
			return harness.Lift("Unit", "Enlist", c =>
			{
				Label ready = c.CreateLabel();
				c.sub(rsp, 0x28);
				harness.LoadMetadata(c, [owner]);
				LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(owner));
				c.test(__byte_ptr[rcx + offset], mask);
				c.je(ready);
				c.cmp(__dword_ptr[rcx + ConstructorFinished], 0);
				c.jne(ready);
				c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
				c.Label(ref ready);
				c.add(rsp, 0x28);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Lift(HasConstructor, 2).Blocks[0].Effects.Count(e => e.Kind is EffectKind.ClassInitialization)).IsEqualTo(count);
			await Assert.That(() => Lift(HasConstructor, 4)).Throws<StubException>().Because("nothing is known about the other bits");
			await Assert.That(() => Lift(HasConstructor - 1, 2)).Throws<StubException>().Because("nothing is known about the other bytes");
		}
	}

	[Test]
	public async Task AMethodCanLoadAListOfMetadata()
	{
		harness.Binary.Lists.Add(7, [harness.Binary.GetSlot("unit"), harness.Binary.GetSlot(Game.Unit)]);
		harness.Binary.Lists.Add(8, [harness.Binary.GetSlot(Game.Unit)]);

		StubReason? Describe(Action<Assembler> number, Action<Assembler>? more = null)
		{
			return harness.FindReason("Unit", "Describe", c =>
			{
				Label loaded = c.CreateLabel();
				c.push(rbx);
				c.sub(rsp, 0x20);
				c.mov(rbx, rcx);
				c.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 0));
				c.jne(loaded);
				number(c);
				c.call(harness.Binary.GetHelper(HelperRole.InitializeMethodMetadata));
				more?.Invoke(c);
				c.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 1));
				c.Label(ref loaded);
				LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot("unit"));
				c.add(rsp, 0x20);
				c.pop(rbx);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Describe(c => c.mov(ecx, 7))).IsNull();
			await Assert.That(Describe(c => c.mov(ecx, 8))).IsEqualTo(StubReason.UnresolvedMetadata).Because("the text is not in the list");
			await Assert.That(Describe(c => c.mov(ecx, 9))).IsEqualTo(StubReason.UnresolvedMetadata).Because("there is no such list");
			await Assert.That(Describe(c => c.mov(ecx, __dword_ptr[rbx + 0x10]))).IsEqualTo(StubReason.UnresolvedMetadata).Because("the number is not constant");
			await Assert.That(Describe(c => c.mov(ecx, 7), c => c.mov(__dword_ptr[rbx + 0x10], 1))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
			await Assert.That(Describe(c => c.mov(ecx, 7), c => c.call(harness.Binary.GetHelper(HelperRole.InitializeClass)))).IsEqualTo(StubReason.ControlFlow).Because("it initializes a class");
		}
	}

	[Test]
	public async Task RegistersThatOnlyTheGuardChangesAreUndefined()
	{
		StubReason? changed = harness.FindReason("Unit", "SetHealth", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			harness.LoadMetadata(c, ["unit"]);
			// The call in the guard may have overwritten this register.
			c.mov(__dword_ptr[rbx + 0x10], edx);
			c.add(rsp, 0x20);
			c.pop(rbx);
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
			await Assert.That(harness.FindReason("Unit", "GetHealth", c => AccessRegistryTwice(c, c2 => c2.mfence()))).IsEqualTo(StubReason.UnsupportedInstruction);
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
			await Assert.That(Check(c => c.mov(__dword_ptr[rcx + 0x10], 0))).IsEqualTo(StubReason.Throw);
			await Assert.That(Check(c => c.idiv(ecx))).IsEqualTo(StubReason.UnsupportedInstruction);
			await Assert.That(Check(c => c.@lock.or(__dword_ptr[rsp], 0))).IsEqualTo(StubReason.Throw);
			await Assert.That(Check(c => c.call(harness.Binary.GetAddress(Game.FindMethod("Unit", "Enlist"))!.Value))).IsEqualTo(StubReason.Throw);
		}
	}

	[Test]
	public async Task AThrowHelperMustNeverReturn()
	{
		void Assemble(Assembler c)
		{
			Label fail = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rdx, rdx);
			c.je(fail);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref fail);
			// Nothing follows, as if the compiler knew that the function does not return.
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
		}

		StubReason? proven = harness.FindReason("Unit", "Attack", Assemble);
		harness.Services = harness.Services with { Helpers = new ReturningHelpers(harness.Binary) };
		StubReason? unproven = harness.FindReason("Unit", "Attack", Assemble);

		using (Assert.Multiple())
		{
			await Assert.That(proven).IsNull();
			await Assert.That(unproven).IsEqualTo(StubReason.Throw);
		}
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
	public async Task BothCopiesOfTheRestOfAMethodCount()
	{
		void Assemble(Assembler c, int first, int second)
		{
			Label loaded = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 0));
			c.jne(loaded);
			c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(harness.Binary.GetSlot("unit"))));
			c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
			c.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, LifterHarness.Global(harness.Binary.GuardFlag), 1));
			c.mov(__dword_ptr[rbx + 0x10], first);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
			c.Label(ref loaded);
			c.mov(__dword_ptr[rbx + 0x10], second);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		}

		LiftedMethod same = harness.Lift("Unit", "Enlist", c => Assemble(c, 5, 5));

		using (Assert.Multiple())
		{
			await Assert.That(same.Blocks[0].Effects.Single().Arguments[1]).IsSameReferenceAs(Terms.Constant(5, 32));
			await Assert.That(harness.FindReason("Unit", "Enlist", c => Assemble(c, 5, 6))).IsEqualTo(StubReason.ControlFlow);
		}
	}

	[Test]
	public async Task AMethodCanEndWithAClassInitialization()
	{
		void Assemble(Assembler c, Action<Assembler> beforeJump)
		{
			Label ready = c.CreateLabel();
			c.sub(rsp, 0x28);
			harness.LoadMetadata(c, [Game.Registry]);
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(Game.Registry));
			c.cmp(__dword_ptr[rcx + ConstructorFinished], 0);
			c.jne(ready);
			c.add(rsp, 0x28);
			beforeJump(c);
			c.jmp(harness.Binary.GetHelper(HelperRole.InitializeClass));
			c.Label(ref ready);
			c.add(rsp, 0x28);
			c.ret();
		}

		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c => Assemble(c, c2 => { }));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.ClassInitialization);
			await Assert.That(harness.FindReason("Unit", "Enlist", c => Assemble(c, c2 => c2.mfence()))).IsEqualTo(StubReason.UnsupportedInstruction);
			await Assert.That(harness.FindReason("Unit", "Enlist", c => Assemble(c, c2 => c2.mov(__qword_ptr[rsp + 8], rcx)))).IsNull().Because("the space belongs to the method");
		}
	}

	[Test]
	public async Task WaysThroughAMethodAreLimited()
	{
		harness.Terms = new TermFactory(EngineLimits.Default with { Passes = 1 });

		await Assert.That(harness.FindReason("Unit", "Enlist", c =>
		{
			Label ready = c.CreateLabel();
			c.sub(rsp, 0x28);
			harness.LoadMetadata(c, [Game.Registry]);
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(Game.Registry));
			c.add(rsp, 0x28);
			c.cmp(__dword_ptr[rcx + ConstructorFinished], 0);
			c.jne(ready);
			c.jmp(harness.Binary.GetHelper(HelperRole.InitializeClass));
			c.Label(ref ready);
			c.ret();
		})).IsEqualTo(StubReason.PassLimit);
	}

	[Test]
	public async Task ACopyOfTheWriteBarrierIsLeftOut()
	{
		harness.SetImageCode(harness.Binary.GetHelper(HelperRole.WriteBarrier), c =>
		{
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});
		LiftedMethod same = harness.Lift("Unit", "Attack", c =>
		{
			c.mov(__qword_ptr[rcx + 0x28], rdx);
			c.add(rcx, 0x28);
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});
		LiftedMethod rearranged = harness.Lift("Unit", "Attack", c =>
		{
			// Other registers, and the table is reached from an address before it.
			c.lea(r9, __[rcx + 0x28]);
			c.mov(__qword_ptr[r9], rdx);
			WriteBarrier(c, r9, r11, r10, 0x40);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(same.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(rearranged.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Store);
		}
	}

	/// <summary>
	/// <c>if (target != null) { this.target = this; } else { this.target = target; }</c>, with one barrier for both stores behind them.
	/// </summary>
	/// <param name="isLoaded">Whether the object is <c>this.target</c> and not <c>this</c>, so that only a register has its address.</param>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TwoWaysCanShareACopyOfTheWriteBarrier(bool isLoaded)
	{
		harness.SetImageCode(harness.Binary.GetHelper(HelperRole.WriteBarrier), c =>
		{
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});

		void Assemble(Assembler c, Action<Assembler> beforeBarrier, Action<Assembler>? inside)
		{
			Label isNull = c.CreateLabel();
			Label isStored = c.CreateLabel();
			Label isMissing = c.CreateLabel();
			c.sub(rsp, 0x28);
			if (isLoaded)
			{
				c.mov(r9, __qword_ptr[rcx + 0x28]);
				c.test(r9, r9);
				c.je(isMissing);
				c.add(r9, 0x28);
			}
			else
			{
				c.lea(r9, __[rcx + 0x28]);
			}
			c.test(rdx, rdx);
			c.je(isNull);
			c.mov(__qword_ptr[r9], rcx);
			c.jmp(isStored);
			c.Label(ref isNull);
			c.mov(__qword_ptr[r9], rdx);
			c.Label(ref isStored);
			beforeBarrier(c);
			WriteBarrier(c, r9, r8, r10, 0, inside);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref isMissing);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		}

		LiftedMethod lifted = harness.Lift("Unit", "Attack", c => Assemble(c, c => c.nop(), null));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.SelectMany(b => b.Effects).Where(e => e.Kind is not EffectKind.NullCheck).Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.Store])).IsTrue();
			await Assert.That(lifted.Blocks[^1].Parameters.IsEmpty).IsTrue().Because("nobody needs the address");
			await Assert.That(harness.FindReason("Unit", "Attack", c => Assemble(c, c => c.mov(r9, rcx), null))).IsEqualTo(StubReason.ControlFlow).Because("it marks the object itself");
			await Assert.That(harness.FindReason("Unit", "Attack", c => Assemble(c, c => c.nop(), c => c.shr(r9, 1)))).IsEqualTo(StubReason.ControlFlow).Because("it marks something else");
			await Assert.That(harness.FindReason("Unit", "Attack", c => Assemble(c, c => c.nop(), c => c.mov(__dword_ptr[rcx + 0x10], 1)))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
		}
	}

	/// <summary>
	/// Every unknown function is compared with the barrier, and one that also begins with the comparison of a variable is no barrier.
	/// </summary>
	[Test]
	public async Task AFunctionThatComparesARegisterWithAVariableIsNoWriteBarrier()
	{
		const ulong Function = 0x180020000;
		AddedFunctions functions = new(harness);
		functions.Add(harness.Binary.GetHelper(HelperRole.WriteBarrier), c =>
		{
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});
		functions.Add(Function, c =>
		{
			c.AddInstruction(Instruction.Create(Code.Cmp_r32_rm32, ecx, LifterHarness.Global(harness.Binary.GuardFlag + 0x10)));
			c.sete(al);
			c.ret();
		});

		await Assert.That(harness.FindReason("Unit", "Attack", c =>
		{
			c.sub(rsp, 0x28);
			c.call(Function);
			c.add(rsp, 0x28);
			c.ret();
		})).IsNotEqualTo(StubReason.InternalError);
	}

	[Test]
	public async Task ACopyOfTheWriteBarrierMustMarkTheStoredReference()
	{
		harness.SetImageCode(harness.Binary.GetHelper(HelperRole.WriteBarrier), c =>
		{
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});

		StubReason? Copy(Action<Assembler> beforeBarrier, Action<Assembler>? inside = null)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				c.mov(r11, rcx);
				c.lea(r9, __[rcx + 0x28]);
				beforeBarrier(c);
				WriteBarrier(c, r9, r8, r10, 0, inside);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Copy(c => c.mov(__qword_ptr[r9], rdx))).IsNull();
			await Assert.That(Copy(c => c.nop())).IsEqualTo(StubReason.ControlFlow).Because("nothing is stored");
			await Assert.That(Copy(c => c.mov(__qword_ptr[r9 - 8], rdx))).IsEqualTo(StubReason.ControlFlow).Because("another field is stored");
			await Assert.That(Copy(c => c.mov(__qword_ptr[r9], rdx), c => c.mov(__dword_ptr[r11 + 0x10], 1))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
			await Assert.That(Copy(c => c.mov(__qword_ptr[r9], rdx), c => c.shr(r9, 1))).IsEqualTo(StubReason.ControlFlow).Because("it marks something else");
			await Assert.That(Copy(c => c.mov(__qword_ptr[r9], rdx), c => c.call(harness.Binary.GetHelper(HelperRole.InitializeClass)))).IsEqualTo(StubReason.ControlFlow).Because("it calls something");
			await Assert.That(harness.FindReason("Unit", "Attack", c =>
			{
				Label end = c.CreateLabel();
				c.mov(r11, rcx);
				c.lea(r9, __[rcx + 0x28]);
				c.mov(__qword_ptr[r9], rdx);
				WriteBarrier(c, r9, r8, r10, 0, null, end);
				c.mov(__dword_ptr[r11 + 0x10], 1);
				c.ret();
				c.Label(ref end);
				c.mov(__dword_ptr[r11 + 0x10], 1);
				c.ret();
			})).IsNull().Because("the same follows on both ways");
		}
	}

	[Test]
	public async Task ACopyOfTheWriteBarrierCanMarkAPlaceOnTheStack()
	{
		harness.SetImageCode(harness.Binary.GetHelper(HelperRole.WriteBarrier), c =>
		{
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});

		StubReason? Mark(Action<Assembler> address, Action<Assembler>? inside = null)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				c.sub(rsp, 0x28);
				c.mov(__qword_ptr[rsp + 0x20], rdx);
				address(c);
				WriteBarrier(c, r9, r8, r10, 0, inside);
				c.add(rsp, 0x28);
				c.ret();
			});
		}

		using (Assert.Multiple())
		{
			await Assert.That(Mark(c => c.lea(r9, __[rsp + 0x20]))).IsNull();
			await Assert.That(Mark(c => c.lea(r9, __[rcx + 0x20]))).IsEqualTo(StubReason.ControlFlow).Because("nothing is stored to the field");
			await Assert.That(Mark(c => c.lea(r9, __[rsp + 0x20]), c => c.shr(r9, 1))).IsEqualTo(StubReason.ControlFlow).Because("it marks another page");
			await Assert.That(Mark(c => c.lea(r9, __[rsp + 0x20]), c => c.mov(__dword_ptr[rcx + 0x10], 1))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
		}
	}

	[Test]
	public async Task CopiesOfTheWriteBarrierCanShareOneTestedValue()
	{
		ulong flag = harness.Binary.GuardFlag + 0x10;
		harness.SetImageCode(harness.Binary.GetHelper(HelperRole.WriteBarrier), c =>
		{
			WriteBarrier(c, rcx, r8, rdx, 0);
			c.ret();
		});

		StubReason? Store(Action<Assembler> between, bool isBranching)
		{
			return harness.FindReason("Unit", "Attack", c =>
			{
				Label other = c.CreateLabel();
				c.mov(r11, rcx);
				c.lea(r9, __[rcx + 0x28]);
				c.mov(__qword_ptr[r9], rdx);
				WriteBarrier(c, r9, r8, r10, 0, value: ecx);
				if (isBranching)
				{
					// Each way has read the variable at another place, or not at all since the first time.
					c.cmp(__dword_ptr[r11 + 0x10], 5);
					c.je(other);
					c.mov(__dword_ptr[r11 + 0x10], 5);
					LoadFlag(c);
					c.Label(ref other);
				}
				between(c);
				c.lea(r9, __[r11 + 0x28]);
				c.mov(__qword_ptr[r9], 0);
				WriteBarrier(c, r9, r8, r10, 0, value: ecx, isRead: true);
				c.ret();
			});
		}

		void LoadFlag(Assembler c)
		{
			c.AddInstruction(Instruction.Create(Code.Mov_r32_rm32, ecx, LifterHarness.Global(flag)));
		}

		using (Assert.Multiple())
		{
			await Assert.That(Store(c => c.nop(), false)).IsNull();
			await Assert.That(Store(c => c.nop(), true)).IsNull();
			await Assert.That(Store(c => c.mov(ecx, __dword_ptr[r11 + 0x10]), false)).IsEqualTo(StubReason.UntypedMemory).Because("a field decides whether the page is marked");
			await Assert.That(Store(c => c.mov(__dword_ptr[r11 + 0x10], ecx), false)).IsEqualTo(StubReason.NotExpressible).Because("the state of the garbage collector gets into a field");
		}
	}

	[Test]
	public async Task ACopyIsRecognizedByTheExportedFunctionIfNothingCallsTheBarrier()
	{
		StubReason? Copy(Action<Assembler> export, bool isExported = true)
		{
			const ulong Address = 0x180009000;
			harness.SetImageCode(Address, export);
			harness.Binary.StoreFunction = isExported ? Address : null;
			return harness.FindReason("Unit", "Attack", c =>
			{
				c.lea(r9, __[rcx + 0x28]);
				c.mov(__qword_ptr[r9], rdx);
				WriteBarrier(c, r9, r11, r10, 0x40);
				c.ret();
			});
		}

		void Store(Assembler c, Action<Assembler> store, Action<Assembler>? inside = null)
		{
			c.mov(r9, rdx);
			store(c);
			WriteBarrier(c, r9, rcx, rdx, 0, inside);
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx], r8)))).IsNull();
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx], r8)), false)).IsEqualTo(StubReason.ControlFlow).Because("nothing shows what a barrier is");
			await Assert.That(Copy(c => Store(c, c2 => c2.nop()))).IsEqualTo(StubReason.ControlFlow).Because("it stores nothing");
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx], rcx)))).IsEqualTo(StubReason.ControlFlow).Because("it stores another argument");
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx + 8], r8)))).IsEqualTo(StubReason.ControlFlow).Because("it stores next to the address");
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__dword_ptr[rdx], r8d)))).IsEqualTo(StubReason.ControlFlow).Because("it stores half of the reference");
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx], r8), c2 => c2.mov(__qword_ptr[r9], r8)))).IsEqualTo(StubReason.ControlFlow).Because("it stores twice");
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx], r8), c2 => c2.add(r9, 0x1000)))).IsEqualTo(StubReason.ControlFlow).Because("it marks another page");
			await Assert.That(Copy(c => Store(c, c2 => c2.mov(__qword_ptr[rdx], r8), c2 => c2.call(harness.Binary.GetHelper(HelperRole.InitializeClass))))).IsEqualTo(StubReason.ControlFlow).Because("it calls something");
			await Assert.That(Copy(c =>
			{
				c.mov(__qword_ptr[rdx], r8);
				c.ret();
			})).IsEqualTo(StubReason.ControlFlow).Because("it marks nothing");
		}	}

	/// <summary>
	/// The barrier that methods call has no name if the linker has put it into the exported function too.
	/// </summary>
	[Test]
	public async Task AFunctionThatSetsTheSameMarksIsTheWriteBarrier()
	{
		const ulong Export = 0x180009000;
		const ulong Function = 0x180009200;

		StubReason? Call(Action<Assembler> before, bool isStored = true)
		{
			SyntheticImage image = new(NativePlatform.Windows, harness.Binary.BaseAddress);
			Add(Export, c =>
			{
				c.mov(r9, rdx);
				c.mov(__qword_ptr[rdx], r8);
				WriteBarrier(c, r9, rcx, rdx, 0);
				c.ret();
			});
			Add(Function, c =>
			{
				before(c);
				WriteBarrier(c, rcx, r8, rdx, 0x40);
				c.ret();
			});
			harness.Binary.StoreFunction = Export;
			harness.Services = harness.Services with { Image = image };
			return harness.FindReason("Unit", "Attack", c =>
			{
				c.sub(rsp, 0x28);
				if (isStored)
				{
					c.mov(__qword_ptr[rcx + 0x28], rdx);
				}
				c.add(rcx, 0x28);
				c.call(Function);
				c.add(rsp, 0x28);
				c.ret();
			});

			void Add(ulong address, Action<Assembler> assemble)
			{
				Assembler assembler = new(64);
				assemble(assembler);
				using MemoryStream stream = new();
				assembler.Assemble(new StreamCodeWriter(stream), address);
				image.Add(address, stream.ToArray(), true);
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(Call(c => c.nop())).IsNull();
			await Assert.That(Call(c => c.nop(), false)).IsEqualTo(StubReason.UnknownNativeFunction).Because("nothing is stored");
			await Assert.That(Call(c => c.add(rcx, 0x1000))).IsEqualTo(StubReason.UnknownNativeFunction).Because("it marks another page");
			await Assert.That(Call(c => c.mov(__qword_ptr[rcx], 0))).IsEqualTo(StubReason.UnknownNativeFunction).Because("it stores something");
		}
	}

	[Test]
	public async Task TheObjectOfATypeIsACallOfGetTypeFromHandle()
	{
		ModuleDefinition core = Game.GetCore();
		TypeDefinition handle = core.AddType("System", "RuntimeTypeHandle", core.GetAllTypes().Single(t => t.Name == "ValueType"));
		handle.AddField("value", core.CorLibTypeFactory.IntPtr);
		TypeDefinition type = core.AddType("System", "Type");
		MethodDefinition get = type.AddMethod("GetTypeFromHandle", MethodAttributes.Static | MethodAttributes.Public, type.ToTypeSignature(), handle.ToTypeSignature());
		ulong token = harness.Binary.AddTypeSlot(Game.Unit);
		harness.Binary.Lists.Add(1, [token, harness.Binary.GetSlot(Game.Unit)]);

		void Assemble(Assembler c, ulong slot, int? offset = null)
		{
			c.sub(rsp, 0x28);
			c.mov(ecx, 1);
			c.call(harness.Binary.GetHelper(HelperRole.InitializeMethodMetadata));
			LifterHarness.LoadGlobal(c, rcx, slot);
			if (offset is { } inClass)
			{
				// The runtime goes from the type to its class and back.
				c.mov(dl, 1);
				c.call(harness.Binary.GetHelper(HelperRole.GetClass));
				c.lea(rcx, __[rax + inClass]);
			}
			c.call(harness.Binary.GetHelper(HelperRole.GetTypeObject));
			c.add(rsp, 0x28);
			c.ret();
		}

		ManagedMethod method = harness.AddStaticMethod("GetUnitType", Game.Model.GetManagedType(type));
		LiftedMethod lifted = harness.Lift(method, c => Assemble(c, token));
		Effect call = lifted.Blocks[0].Effects.Single();
		Effect throughClass = harness.Lift(method, c => Assemble(c, token, ClassType)).Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.Call);
			await Assert.That(call.Method!.Definition).IsEqualTo(get);
			await Assert.That(call.Arguments.Single().Arguments.Single()).IsSameReferenceAs(Terms.TypeToken(Game.Unit));
			await Assert.That(throughClass.IsSameAs(call)).IsTrue();
			await Assert.That(harness.FindReason(method, c => Assemble(c, token, ClassType + 8))).IsEqualTo(StubReason.UnknownNativeFunction).Because("another part of the class is no type");
			await Assert.That(harness.FindReason(method, c => Assemble(c, harness.Binary.GetSlot(Game.Unit), ClassType))).IsEqualTo(StubReason.UnknownNativeFunction).Because("only a type has a class");
			await Assert.That(harness.FindReason(method, c => Assemble(c, harness.Binary.GetSlot(Game.Unit)))).IsEqualTo(StubReason.UnknownNativeFunction).Because("a class is no type");
		}
	}

	[Test]
	public async Task TheTypeInTheClassOfAnObjectIsACallOfGetType()
	{
		ModuleDefinition core = Game.GetCore();
		TypeDefinition type = core.AddType("System", "Type");
		MethodDefinition get = Game.Model.ObjectType.Definition!.AddMethod("GetType", MethodAttributes.Public, type.ToTypeSignature());

		void Assemble(Assembler c, int offset)
		{
			Label isNull = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(isNull);
			c.mov(rcx, __qword_ptr[rcx]);
			c.add(rcx, offset);
			c.call(harness.Binary.GetHelper(HelperRole.GetTypeObject));
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref isNull);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		}

		ManagedMethod method = harness.AddStaticMethod("Describe", Game.Model.GetManagedType(type), Game.Unit);
		LiftedMethod lifted = harness.Lift(method, c => Assemble(c, ClassType));
		Effect call = lifted.Blocks[0].Effects[^1];
		ManagedMethod getType = Game.Model.GetManagedMethod(get);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Call])).IsTrue();
			await Assert.That(call.Method).IsSameReferenceAs(getType);
			await Assert.That(call.Arguments.Single()).IsSameReferenceAs(Terms.Argument(0, Game.Unit));
			await Assert.That(harness.FindReason(method, c => Assemble(c, ClassType + 8))).IsEqualTo(StubReason.UnknownNativeFunction).Because("another part of the class is no type");
			await Assert.That(harness.FindReason(getType, c => Assemble(c, ClassType))).IsEqualTo(StubReason.UnknownNativeFunction).Because("the method would call itself without end");
		}
	}

	/// <summary>
	/// <c>if (target as Unit == null) { Registry.Use(); }</c>
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheResultOfAFailedTypeTestIsZero(bool isFailed)
	{
		StubReason? reason = harness.FindReason("Unit", "Attack", c =>
		{
			Label ready = c.CreateLabel();
			Label end = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rdx);
			harness.LoadMetadata(c, [Game.Unit, Game.Registry]);
			LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
			c.mov(rcx, rbx);
			c.call(harness.Binary.GetHelper(HelperRole.IsInstance));
			c.test(rax, rax);
			if (isFailed)
			{
				c.jne(end);
			}
			else
			{
				c.je(end);
			}
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(Game.Registry));
			c.cmp(__dword_ptr[rcx + ConstructorFinished], eax);
			c.jne(ready);
			c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
			c.Label(ref ready);
			c.nop();
			c.Label(ref end);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(reason).IsEqualTo(isFailed ? null : StubReason.ControlFlow);
	}

	[Test]
	public async Task AnAtomicExchangeOfAFieldIsACallOfCompareExchange()
	{
		ModuleDefinition core = Game.GetCore();
		TypeDefinition interlocked = core.AddType("System.Threading", "Interlocked");
		GenericParameterSignature parameter = new(GenericParameterType.Method, 0);
		MethodDefinition exchange = new("CompareExchange", MethodAttributes.Static | MethodAttributes.Public, MethodSignature.CreateStatic(parameter, 1, (IEnumerable<TypeSignature>)[parameter.MakeByReferenceType(), parameter, parameter]));
		exchange.GenericParameters.Add(new AsmResolver.DotNet.GenericParameter("T"));
		interlocked.Methods.Add(exchange);

		void Assemble(Assembler c, int offset)
		{
			c.sub(rsp, 0x28);
			c.add(rcx, offset);
			c.xor(r8d, r8d);
			c.call(harness.Binary.GetHelper(HelperRole.CompareExchange));
			c.add(rsp, 0x28);
			c.ret();
		}

		LiftedMethod lifted = harness.Lift("Unit", "Attack", c => Assemble(c, 0x28));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Method!.Definition).IsEqualTo(exchange);
			await Assert.That(call.Method!.GenericArguments.Single()).IsEqualTo(Game.Unit).Because("that is the type of the field");
			await Assert.That(call.Arguments[0].Kind).IsEqualTo(TermKind.FieldAddress);
			await Assert.That(call.Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Unit));
			await Assert.That(call.Arguments[2].IsZero).IsTrue();
			await Assert.That(harness.FindReason("Unit", "Attack", c => Assemble(c, 0x10))).IsEqualTo(StubReason.UnknownNativeFunction).Because("the field holds a number");
			await Assert.That(harness.FindReason("Unit", "Attack", c => Assemble(c, 0))).IsEqualTo(StubReason.UnknownNativeFunction).Because("the object itself is no place");
			await Assert.That(harness.FindReason(Game.Model.GetCompareExchange(Game.Unit)!, c =>
			{
				c.sub(rsp, 0x28);
				c.call(harness.Binary.GetHelper(HelperRole.CompareExchange));
				c.add(rsp, 0x28);
				c.ret();
			})).IsEqualTo(StubReason.UnknownNativeFunction).Because("the method would call itself without end");
		}
	}

	[Test]
	public async Task AMemoryBarrierIsKept()
	{
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			c.mov(eax, __dword_ptr[rcx + 0x10]);
			c.xor(edx, edx);
			c.@lock.or(__dword_ptr[rsp], edx);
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

	/// <summary>
	/// Marks the page of an address in a table, if a global variable says that the garbage collector needs it.
	/// </summary>
	/// <param name="c">Where to write.</param>
	/// <param name="address">The register with the address, which is overwritten.</param>
	/// <param name="table">A free register.</param>
	/// <param name="mark">Another free register.</param>
	/// <param name="distance">How far before the table the register for it points.</param>
	/// <param name="inside">Writes further code between the test and the marks.</param>
	/// <param name="otherEnd">Where to go on if no mark is needed, unless it is behind the marks.</param>
	/// <param name="value">The register that gets the value of the variable, before the test and again behind the marks, or null for none.</param>
	/// <param name="isRead">Whether the register already has the value.</param>
	private void WriteBarrier(Assembler c, AssemblerRegister64 address, AssemblerRegister64 table, AssemblerRegister64 mark, int distance, Action<Assembler>? inside = null, Label? otherEnd = null, AssemblerRegister32? value = null, bool isRead = false)
	{
		ulong flag = harness.Binary.GuardFlag + 0x10;
		ulong marks = harness.Binary.GuardFlag + 0x1000;
		Label end = c.CreateLabel();
		Label retry = c.CreateLabel();
		if (value is { } register)
		{
			if (!isRead)
			{
				c.AddInstruction(Instruction.Create(Code.Mov_r32_rm32, register, LifterHarness.Global(flag)));
			}
			c.test(register, register);
		}
		else
		{
			c.AddInstruction(Instruction.Create(Code.Cmp_rm32_imm8, LifterHarness.Global(flag), 0));
		}
		c.je(otherEnd ?? end);
		inside?.Invoke(c);
		c.mov(mark, address);
		c.shr(mark, 12);
		c.and(mark, 0x1FFFFF);
		c.AddInstruction(Instruction.Create(Code.Lea_r64_m, table, LifterHarness.Global(marks - (ulong)distance)));
		c.mov(rax, mark);
		c.shr(rax, 6);
		c.lea(table, __[table + rax * 8]);
		c.prefetchw(__byte_ptr[table + distance]);
		c.Label(ref retry);
		c.mov(rax, __qword_ptr[table + distance]);
		c.mov(address, rax);
		c.bts(address, mark);
		c.@lock.cmpxchg(__qword_ptr[table + distance], address);
		c.jne(retry);
		if (value is { } again && !isRead)
		{
			c.AddInstruction(Instruction.Create(Code.Mov_r32_rm32, again, LifterHarness.Global(flag)));
		}
		c.Label(ref end);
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
		public ulong? StoreFunction => helpers.StoreFunction;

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
