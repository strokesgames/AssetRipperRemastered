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
