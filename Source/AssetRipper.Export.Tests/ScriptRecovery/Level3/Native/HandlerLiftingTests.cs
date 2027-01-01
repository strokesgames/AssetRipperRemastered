using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Lifts code with exception handlers.
/// </summary>
internal class HandlerLiftingTests
{
	private const int PositionOffset = 0x30;

	private readonly LifterHarness harness = new(NativePlatform.SystemV);
	private readonly ManagedMethod step;
	private readonly ManagedMethod method;

	public HandlerLiftingTests()
	{
		step = harness.AddStaticMethod("Step", null, harness.Game.Int32);
		harness.Binary.AddMethod(step);
		method = harness.AddStaticMethod("Guard", harness.Game.Int32, harness.Game.Int32);
	}

	private ulong Step => harness.Binary.GetAddress(step)!.Value;

	/// <summary>
	/// <c>try { Step(x); } catch { return 5; } return x;</c>
	/// </summary>
	[Test]
	public async Task AHandlerGetsTheExceptionAndTheRegistersOfTheCall()
	{
		LiftedMethod lifted = harness.LiftWithHandlers(method, c => Write(c, (_, _) => { }, _ => c.mov(eax, 5)));

		await Assert.That(LiftedMethodText.Create(lifted)).IsEqualTo("""
			0() [] throws to 1()
			  Call<Unit::Step(System.Int32)>(arg0)
			  Jump  -> 2(arg0)
			1() [symbol1.2147483647] catches
			  Jump  -> 2(5:32)
			2(symbol2.0:32 System.Int32) []
			  Return symbol2.0
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// <c>x++</c> between two calls: the handler finds what the variable was at the call that has thrown.
	/// </summary>
	[Test]
	public async Task EachCallHasItsOwnValues()
	{
		LiftedMethod lifted = harness.LiftWithHandlers(method, c => Write(c, (_, _) =>
		{
			c.inc(ebx);
			c.mov(edi, ebx);
			c.call(Step);
		}, _ => c.mov(eax, ebx)));

		await Assert.That(LiftedMethodText.Create(lifted)).IsEqualTo("""
			0() [] throws to 2(arg0)
			  Call<Unit::Step(System.Int32)>(arg0)
			  Jump  -> 1()
			1() [] throws to 2((arg0 + 1))
			  Call<Unit::Step(System.Int32)>((arg0 + 1))
			  Jump  -> 3((arg0 + 1))
			2(symbol2.0:32 System.Int32) [symbol2.2147483647] catches
			  Jump  -> 3(symbol2.0)
			3(symbol3.0:32 System.Int32) []
			  Return symbol3.0
			""".ReplaceLineEndings("\n"));
	}

	[Test]
	public async Task TheExceptionCanGoOnOrBeThrownAgain()
	{
		LiftedMethod passedOn = Lift(HelperRole.Rethrow);
		LiftedMethod thrown = Lift(HelperRole.Throw);

		using (Assert.Multiple())
		{
			LiftedBlock handler = passedOn.Blocks.Single(b => b.Exception is not null);
			await Assert.That(handler.Exit.Kind).IsEqualTo(BlockExitKind.Rethrow);
			await Assert.That(handler.Exit.Value).IsEqualTo(handler.Exception);
			handler = thrown.Blocks.Single(b => b.Exception is not null);
			await Assert.That(handler.Exit.Kind).IsEqualTo(BlockExitKind.Throw);
			await Assert.That(handler.Exit.Value).IsEqualTo(handler.Exception);
		}

		LiftedMethod Lift(HelperRole role)
		{
			return harness.LiftWithHandlers(method, c => Write(c, (_, _) => { }, _ =>
			{
				c.mov(rdi, r14);
				c.call(harness.Binary.GetHelper(role));
			}));
		}
	}

	/// <summary>
	/// <c>try { Step(x); } catch { return 5; } return x;</c> in a method that has asked for more memory on the stack before. The handler gets
	/// the frame from which the tables count, and the method goes on with the stack pointer that it had at the call.
	/// </summary>
	[Test]
	[Arguments(0)]
	[Arguments(0x10)]
	public async Task AHandlerFindsTheFrameBehindMoreMemory(int memory)
	{
		LifterHarness windows = new(NativePlatform.Windows);
		ManagedMethod called = windows.AddStaticMethod("Step", null, windows.Game.Int32);
		windows.Binary.AddMethod(called);
		ManagedMethod guard = windows.AddStaticMethod("Guard", windows.Game.Int32, windows.Game.Int32);

		LiftedMethod lifted = windows.LiftWithSeparateHandler(guard, 0x30, (5, 0x20), c => WriteWithMoreMemory(c, windows.Binary.GetAddress(called)!.Value, memory));

		await Assert.That(LiftedMethodText.Create(lifted)).IsEqualTo("""
			0() [] throws to 1()
			  Call<Unit::Step(System.Int32)>(arg0)
			  Jump  -> 2(arg0)
			1() [symbol1.2147483647] catches
			  Jump  -> 2(5:32)
			2(symbol2.0:32 System.Int32) []
			  Return symbol2.0
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// The same method with a copy of its code for the exception: the ways do not meet any more.
	/// </summary>
	[Test]
	public async Task AnExceptionCanGetItsOwnCopyOfTheCode()
	{
		LifterHarness windows = new(NativePlatform.Windows);
		ManagedMethod called = windows.AddStaticMethod("Step", null, windows.Game.Int32);
		windows.Binary.AddMethod(called);
		ManagedMethod guard = windows.AddStaticMethod("Guard", windows.Game.Int32, windows.Game.Int32);

		LiftedMethod lifted = windows.LiftWithSeparateHandler(guard, 0x30, (5, 0x20), c => WriteWithMoreMemory(c, windows.Binary.GetAddress(called)!.Value, 0), true);

		await Assert.That(LiftedMethodText.Create(lifted)).IsEqualTo("""
			0() [] throws to 1()
			  Call<Unit::Step(System.Int32)>(arg0)
			  Return arg0
			1() [symbol1.2147483647] catches
			  Return 5:32
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// Writes a method that asks for more memory on the stack and has a handler that is a function of its own.
	/// </summary>
	private static (Label Start, Label End, Label Handler, Label Next) WriteWithMoreMemory(Assembler c, ulong called, int memory)
	{
		(Label start, Label end, Label handler, Label next) = (c.CreateLabel(), c.CreateLabel(), c.CreateLabel(), c.CreateLabel());
		c.push(rbp);
		c.sub(rsp, 0x40);
		c.lea(rbp, __[rsp + 0x20]);
		c.mov(__dword_ptr[rbp + 8], ecx);
		c.sub(rsp, memory);
		c.Label(ref start);
		c.call(called);
		c.nop();
		c.Label(ref end);
		c.nop();
		c.Label(ref next);
		c.mov(eax, __dword_ptr[rbp + 8]);
		c.lea(rsp, __[rbp + 0x20]);
		c.pop(rbp);
		c.ret();
		c.Label(ref handler);
		c.mov(__qword_ptr[rsp + 0x10], rdx);
		c.push(rbp);
		c.sub(rsp, 0x20);
		c.lea(rbp, __[rdx + 0x20]);
		c.mov(rax, __qword_ptr[rbp + 0x10]);
		c.mov(rax, __qword_ptr[rax]);
		c.mov(__qword_ptr[rbp + 0x18], rax);
		c.mov(__dword_ptr[rbp + 8], 5);
		c.lea(rax, __[next]);
		c.add(rsp, 0x20);
		c.pop(rbp);
		c.ret();
		return (start, end, handler, next);
	}

	/// <summary>
	/// <c>try { Step(x); } finally { Step(1); } return 1;</c> from an older version of IL2CPP. The block is there once, and a list of numbers
	/// says where the method goes on behind it. The list is empty if there is an exception, so only a copy of the block for the exception
	/// shows which number is read.
	/// </summary>
	[Test]
	public async Task ABlockWithAListOfNumbersIsReadForEachWay()
	{
		LifterHarness windows = new(NativePlatform.Windows);
		ManagedMethod called = windows.AddStaticMethod("Step", null, windows.Game.Int32);
		windows.Binary.AddMethod(called);
		ManagedMethod guard = windows.AddStaticMethod("Guard", windows.Game.Int32, windows.Game.Int32);

		LiftedMethod lifted = windows.LiftWithSeparateHandler(guard, 0x30, (5, 0x20), c =>
		{
			(Label start, Label end, Label handler, Label next) = (c.CreateLabel(), c.CreateLabel(), c.CreateLabel(), c.CreateLabel());
			(Label pass, Label done) = (c.CreateLabel(), c.CreateLabel());
			c.push(rbp);
			c.sub(rsp, 0x50);
			c.lea(rbp, __[rsp + 0x20]);
			c.xor(eax, eax);
			c.mov(__qword_ptr[rbp + 0x18], rax);
			c.mov(__dword_ptr[rbp + 0x20], -1);
			c.Label(ref start);
			c.call(windows.Binary.GetAddress(called)!.Value);
			c.nop();
			c.Label(ref end);
			c.inc(__dword_ptr[rbp + 0x20]);
			c.movsxd(rax, __dword_ptr[rbp + 0x20]);
			c.mov(__dword_ptr[rbp + rax * 4], 7);
			c.Label(ref next);
			c.mov(ecx, 1);
			c.call(windows.Binary.GetAddress(called)!.Value);
			c.movsxd(rax, __dword_ptr[rbp + 0x20]);
			c.test(eax, eax);
			c.js(pass);
			c.cmp(__dword_ptr[rbp + rax * 4], 7);
			c.je(done);
			c.Label(ref pass);
			c.mov(rcx, __qword_ptr[rbp + 0x18]);
			c.test(rcx, rcx);
			c.je(done);
			c.xor(edx, edx);
			c.call(windows.Binary.GetHelper(HelperRole.Throw));
			c.int3();
			c.Label(ref done);
			c.mov(eax, 1);
			c.lea(rsp, __[rbp + 0x30]);
			c.pop(rbp);
			c.ret();
			c.Label(ref handler);
			c.mov(__qword_ptr[rsp + 0x10], rdx);
			c.push(rbp);
			c.sub(rsp, 0x20);
			c.lea(rbp, __[rdx + 0x20]);
			c.mov(rax, __qword_ptr[rbp + 0x10]);
			c.mov(rax, __qword_ptr[rax]);
			c.mov(__qword_ptr[rbp + 0x18], rax);
			c.lea(rax, __[next]);
			c.add(rsp, 0x20);
			c.pop(rbp);
			c.ret();
			return (start, end, handler, next);
		});

		using (Assert.Multiple())
		{
			await Assert.That(LiftedMethodText.Create(lifted)).IsEqualTo("""
				0() [] throws to 2()
				  Call<Unit::Step(System.Int32)>(arg0)
				  Jump  -> 1()
				1() []
				  Call<Unit::Step(System.Int32)>(1:32)
				  Return 1:32
				2() [symbol2.2147483647] catches
				  Call<Unit::Step(System.Int32)>(1:32)
				  Throw symbol2.2147483647
				""".ReplaceLineEndings("\n"));
			await Assert.That(lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Throw).Exit.HasNoSource).IsTrue();
		}
	}

	/// <summary>
	/// The function that throws gets the method in which that happens. There is none if an exception goes on behind a <c>finally</c> block.
	/// </summary>
	[Test]
	public async Task AnExceptionThatGoesOnHasNoMethod()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Lift(c => c.xor(esi, esi)).HasNoSource).IsTrue();
			await Assert.That(Lift(c => c.mov(esi, 1)).HasNoSource).IsFalse();
			await Assert.That(Lift(_ => { }).HasNoSource).IsFalse().Because("nobody knows what is in the register");
		}

		BlockExit Lift(Action<Assembler> pass)
		{
			return harness.LiftWithHandlers(method, c => Write(c, (_, _) => { }, _ =>
			{
				c.mov(rdi, r14);
				pass(c);
				c.call(harness.Binary.GetHelper(HelperRole.Throw));
			})).Blocks.Single(b => b.Exception is not null).Exit;
		}
	}

	/// <summary>
	/// Unity 2018 has another argument between the exception and the method. It is null for a <c>throw</c> statement, too.
	/// </summary>
	[Test]
	public async Task TheMethodThatThrowsCanBeTheThirdArgument()
	{
		harness.Binary.AddMethodSlot(step);

		using (Assert.Multiple())
		{
			await Assert.That(Lift(c =>
			{
				c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rdi, LifterHarness.Global(harness.Binary.GetSlot(step))));
				c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
				c.mov(rdx, rax);
			}).HasNoSource).IsFalse();
			await Assert.That(Lift(c => c.xor(edx, edx)).HasNoSource).IsTrue();
		}

		BlockExit Lift(Action<Assembler> pass)
		{
			return harness.LiftWithHandlers(method, c => Write(c, (_, _) => { }, _ =>
			{
				pass(c);
				c.xor(esi, esi);
				c.mov(rdi, r14);
				c.call(harness.Binary.GetHelper(HelperRole.Throw));
			})).Blocks.Single(b => b.Exception is not null).Exit;
		}
	}

	/// <summary>
	/// In Unity 2020, a handler asks for the metadata of a class each time that it needs the class, also between the test whether its static
	/// constructor has run and the call that runs it.
	/// </summary>
	[Test]
	public async Task AHandlerCanAskForAClassWhileItInitializesIt()
	{
		using (Assert.Multiple())
		{
			await Assert.That(LiftedMethodText.Create(Lift(harness.Game.Registry))).IsEqualTo("""
				0() [] throws to 1()
				  Call<Unit::Step(System.Int32)>(arg0)
				  Jump  -> 2(arg0)
				1() [symbol1.2147483647] catches
				  ClassInitialization<Registry>()
				  Jump  -> 2(5:32)
				2(symbol2.0:32 System.Int32) []
				  Return symbol2.0
				""".ReplaceLineEndings("\n"));
			await Assert.That(() => Lift(harness.Game.Unit)).Throws<StubException>().Because("the code asks for another class");
		}

		LiftedMethod Lift(ManagedType asked)
		{
			return harness.LiftWithHandlers(method, c => Write(c, (_, _) => { }, _ =>
			{
				Label ready = c.CreateLabel();
				Ask(c, harness.Game.Registry);
				c.cmp(__dword_ptr[rax + 224], 0);
				c.jne(ready);
				Ask(c, asked);
				c.mov(rdi, rax);
				c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
				c.Label(ref ready);
				c.mov(eax, 5);
			}));
		}

		void Ask(Assembler c, ManagedType type)
		{
			c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rdi, LifterHarness.Global(harness.Binary.GetSlot(type))));
			c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
		}
	}

	/// <summary>
	/// The tables leave out a call that never throws, also if it is between two others. Any other call that they leave out ends the program
	/// if it throws.
	/// </summary>
	[Test]
	public async Task ACallThatNeverThrowsNeedsNoHandler()
	{
		ManagedMethod quiet = harness.AddStaticMethod("Quiet", null);
		harness.Binary.AddMethod(quiet);

		using (Assert.Multiple())
		{
			await Assert.That(() => Lift()).Throws<StubException>();
			harness.QuietMethods.Add(quiet);
			LiftedMethod lifted = Lift();
			LiftedBlock block = lifted.Blocks.Single(b => b.Effects.Any(e => e.Method == quiet));
			await Assert.That(block.Effects.Single(e => e.Method == quiet).CanThrow).IsFalse();
			await Assert.That(lifted.Blocks.Where(b => b.Effects.Any(e => e.Method == step)).All(b => b.Handler is not null)).IsTrue();
		}

		LiftedMethod Lift()
		{
			return harness.LiftWithHandlers(method, c =>
			{
				Label before = c.CreateLabel();
				Label behind = c.CreateLabel();
				(Label start, Label end, Label? handler) = Write(c, (_, _) =>
				{
					c.Label(ref before);
					c.call(harness.Binary.GetAddress(quiet)!.Value);
					c.Label(ref behind);
					c.mov(edi, ebx);
					c.call(Step);
				}, _ => c.mov(eax, 5))[0];
				return [(start, before, handler), (behind, end, handler)];
			});
		}
	}

	/// <summary>
	/// Compilers bring handlers together that do the same: then one of them is nothing but a jump to another.
	/// </summary>
	[Test]
	public async Task AHandlerThatOnlyJumpsIsTheOtherOne()
	{
		LiftedMethod lifted = harness.LiftWithHandlers(method, c =>
		{
			Label middle = c.CreateLabel();
			Label jump = c.CreateLabel();
			(Label, Label, Label?)[] ranges = Write(c, (_, handler) =>
			{
				c.Label(ref middle);
				c.mov(edi, ebx);
				c.call(Step);
			}, _ => c.mov(eax, 5));
			c.Label(ref jump);
			c.jmp(ranges[0].Item3!.Value);
			return [(ranges[0].Item1, middle, jump), (middle, ranges[0].Item2, ranges[0].Item3), ranges[1]];
		});

		await Assert.That(lifted.Blocks.Count(b => b.Exception is not null)).IsEqualTo(1);
		await Assert.That(lifted.Blocks.Where(b => b.Handler is not null).Select(b => b.Handler!.Target).Distinct().Count()).IsEqualTo(1);
	}

	/// <summary>
	/// <c>try { Step(5); unit.health = 5; count = 5; } catch { }</c>: the check for null can throw, and its only statement is the store behind it.
	/// So this store is still in the <c>try</c> block, although the store itself never throws. The next one is not.
	/// </summary>
	[Test]
	public async Task TheStoreOfACheckStaysInTheBlock()
	{
		LiftedMethod lifted = LiftStores(c =>
		{
			c.mov(__dword_ptr[rbx + SampleMethods.HealthOffset], 5);
			c.mov(__word_ptr[rbx + SampleMethods.HealthOffset + 6], 5);
		});

		LiftedBlock store = lifted.Blocks.Single(b => b.Effects.Any(e => e.Kind is EffectKind.NullCheck));
		using (Assert.Multiple())
		{
			await Assert.That(store.Handler).IsNotNull();
			await Assert.That(store.Effects.Last().Kind).IsEqualTo(EffectKind.Store).Because("the check has no statement without it");
			await Assert.That(store.Effects.Count(e => e.Kind is EffectKind.Store)).IsEqualTo(1);
			await Assert.That(lifted.Blocks.Single(b => b.Handler is null && b.Effects.Any(e => e.Kind is EffectKind.Store)).Effects.Length).IsEqualTo(1);
		}
	}

	/// <summary>
	/// <c>try { Step(5); unit.position = new Point(5, 5); } catch { }</c>: one instruction stores both numbers, and both belong to the check.
	/// </summary>
	[Test]
	public async Task AStructureBehindACheckStaysInTheBlockAsAWhole()
	{
		LiftedMethod lifted = LiftStores(c =>
		{
			c.mov(rax, 0x5_0000_0005);
			c.mov(__qword_ptr[rbx + PositionOffset], rax);
		});

		LiftedBlock store = lifted.Blocks.Single(b => b.Effects.Any(e => e.Kind is EffectKind.NullCheck));
		using (Assert.Multiple())
		{
			await Assert.That(store.Handler).IsNotNull();
			await Assert.That(store.Effects.SkipWhile(e => e.Kind is not EffectKind.NullCheck).Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Store, EffectKind.Store])).IsTrue();
		}
	}

	/// <summary>
	/// <c>try { Step(5); (stores to unit) } catch { }</c>, where the unit is in rbx.
	/// </summary>
	private LiftedMethod LiftStores(Action<Assembler> writeStores)
	{
		ManagedMethod change = harness.AddStaticMethod("Change", null, harness.Game.Unit);
		return harness.LiftWithHandlers(change, c =>
		{
			Label start = c.CreateLabel();
			Label end = c.CreateLabel();
			Label exit = c.CreateLabel();
			Label isNull = c.CreateLabel();
			Label handler = c.CreateLabel();
			Label last = c.CreateLabel();
			c.push(rbx);
			c.mov(rbx, rdi);
			c.mov(edi, 5);
			c.Label(ref start);
			c.call(Step);
			c.test(rbx, rbx);
			c.je(isNull);
			writeStores(c);
			c.Label(ref exit);
			c.pop(rbx);
			c.ret();
			c.Label(ref isNull);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.Label(ref end);
			c.ud2();
			c.Label(ref handler);
			c.mov(rdi, rax);
			c.call(harness.Binary.GetHelper(HelperRole.BeginCatch));
			c.call(harness.Binary.GetHelper(HelperRole.EndCatch));
			c.jmp(exit);
			c.Label(ref last);
			c.ud2();
			return [(start, end, handler), (handler, last, null)];
		});
	}

	/// <summary>
	/// <c>Step(x); try { if (x != 0) { Step(x); } else { Step(5); } } finally { }</c>: the test is in the same block of the machine code as the call
	/// before the <c>try</c> block, which then has two starts.
	/// </summary>
	[Test]
	public async Task ABlockThatStartsWithATestGetsAStart()
	{
		LiftedMethod lifted = harness.LiftWithHandlers(method, c =>
		{
			Label before = c.CreateLabel();
			(Label start, Label end, Label? handler) = Write(c, (_, _) =>
			{
				Label other = c.CreateLabel();
				Label join = c.CreateLabel();
				c.Label(ref before);
				c.test(ebx, ebx);
				c.je(other);
				c.mov(edi, ebx);
				c.call(Step);
				c.jmp(join);
				c.Label(ref other);
				c.mov(edi, 5);
				c.call(Step);
				c.Label(ref join);
				c.nop();
			}, _ => c.mov(eax, 5))[0];
			return [(start, before, null), (before, end, handler)];
		});

		LiftedBlock test = lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Branch);
		using (Assert.Multiple())
		{
			await Assert.That(test.Effects.Length).IsEqualTo(0).Because("the call before belongs to another block");
			await Assert.That(lifted.Blocks[0].Handler).IsNull();
			await Assert.That(lifted.Blocks.Count(b => b.Handler is not null)).IsEqualTo(2);
		}
	}

	/// <summary>
	/// The landing pad gets only the registers that a call preserves, and nothing is known about a call that no range contains.
	/// </summary>
	[Test]
	public async Task WhatIsNotKnownIsRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason((_, _) => { }, c => c.mov(eax, esi))).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(FindReason((c, _) => c.call(Step), c => c.mov(eax, ebx), true)).IsEqualTo(StubReason.ExceptionHandler);
			await Assert.That(FindReason((_, _) => { }, c => c.mov(rax, __[r14]))).IsNotNull().Because("the exception is an object with a header");
		}

		StubReason? FindReason(Action<Assembler, Label> more, Action<Assembler> handle, bool isShort = false)
		{
			try
			{
				harness.LiftWithHandlers(method, c =>
				{
					(Label, Label, Label?)[] ranges = Write(c, (_, l) => more(c, l), _ => handle(c));
					// Then nothing says what happens if the calls in the block throw.
					return isShort ? ranges[1..] : ranges;
				});
				return null;
			}
			catch (StubException exception)
			{
				return exception.Reason;
			}
		}
	}

	/// <summary>
	/// Writes a method with one <c>try</c> block, in which it calls <c>Step(x)</c>.
	/// </summary>
	/// <param name="assembler">Where to write.</param>
	/// <param name="more">Writes the rest of the block. It gets the labels of its start and of the handler.</param>
	/// <param name="handle">Writes what the handler does after it has ended the exception, whose object is in <c>r14</c>.</param>
	private (Label, Label, Label?)[] Write(Assembler assembler, Action<Label, Label> more, Action<Label> handle)
	{
		Label start = assembler.CreateLabel();
		Label end = assembler.CreateLabel();
		Label exit = assembler.CreateLabel();
		Label handler = assembler.CreateLabel();
		Label other = assembler.CreateLabel();
		assembler.push(rbx);
		assembler.push(r14);
		assembler.push(rax);
		assembler.mov(ebx, edi);
		assembler.Label(ref start);
		assembler.call(Step);
		more(start, handler);
		assembler.Label(ref end);
		assembler.mov(eax, ebx);
		assembler.Label(ref exit);
		assembler.add(rsp, 8);
		assembler.pop(r14);
		assembler.pop(rbx);
		assembler.ret();
		assembler.Label(ref handler);
		assembler.cmp(edx, 1);
		assembler.jne(other);
		assembler.mov(rdi, rax);
		assembler.call(harness.Binary.GetHelper(HelperRole.BeginCatch));
		assembler.mov(r14, __qword_ptr[rax]);
		assembler.call(harness.Binary.GetHelper(HelperRole.EndCatch));
		handle(exit);
		assembler.jmp(exit);
		assembler.Label(ref other);
		assembler.ud2();
		return [(start, end, handler), (handler, other, null)];
	}
}
