using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Exception handlers in ARM64 code. The landing pad gets the exception in x0 and the number of the type in x1.
/// </summary>
internal class Arm64HandlerTests
{
	private readonly LifterHarness harness = new(NativePlatform.Arm64);
	private readonly ManagedMethod step;
	private readonly ManagedMethod method;

	public Arm64HandlerTests()
	{
		step = harness.AddStaticMethod("Step", null, harness.Game.Int32);
		harness.Binary.AddMethod(step);
		method = harness.AddStaticMethod("Guard", harness.Game.Int32, harness.Game.Int32);
	}

	/// <summary>
	/// <c>try { Step(x); } catch { return 5; } return x;</c>
	/// </summary>
	[Test]
	public async Task AHandlerGetsTheException()
	{
		LiftedMethod lifted = Lift(c => c.MovImmediate(0, 5));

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

	[Test]
	public async Task AHandlerGetsOnlyTheRegistersThatACallPreserves()
	{
		LiftedMethod preserved = Lift(c => c.Mov(0, 19));

		using (Assert.Multiple())
		{
			await Assert.That(preserved.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Return).Exit.Value).IsNotNull();
			await Assert.That(FindReason(c => c.Mov(0, 1))).IsEqualTo(StubReason.UndefinedValue).Because("the helpers have changed x1");
			await Assert.That(FindReason(c => c.Mov(0, 9))).IsEqualTo(StubReason.UndefinedValue).Because("Step has changed x9");
			// ldr w0, [x20], which is not a field of an exception that the method can know
			await Assert.That(FindReason(c => c.LdrW(0, 20))).IsNotNull();
		}
	}

	/// <summary>
	/// A call may change the upper half of v8, and the runtime of C++ brings back only the lower one.
	/// </summary>
	[Test]
	public async Task AHandlerGetsTheLowerHalfOfAVectorRegister()
	{
		ManagedMethod scale = harness.AddStaticMethod("Scale", harness.Game.Single, harness.Game.Single);
		using (Assert.Multiple())
		{
			// fmov s0, s8
			LiftedMethod lifted = LiftScale(0x1E204100);
			LiftedBlock handler = lifted.Blocks.Single(b => b.Exception is not null);
			await Assert.That(handler.Exit.Edges.Single().Arguments.Single()).IsSameReferenceAs(harness.Terms.Argument(0, harness.Game.Single));
			// mov s0, v8.s[2]
			await Assert.That(() => LiftScale(0x5E140500)).Throws<StubException>();
		}

		LiftedMethod LiftScale(uint read)
		{
			ulong start = 0;
			ulong end = 0;
			ulong handler = 0;
			ulong last = 0;
			return harness.LiftArm64(scale, c =>
			{
				// str d8, [sp, #-16]!, fmov s8, s0
				c.Word(0xFC1F0FE8).Enter().Word(0x1E204008).MovImmediate(0, 1);
				start = c.Position;
				c.Bl(harness.Binary.GetAddress(step)!.Value);
				end = c.Position;
				// fmov s0, wzr, and ldr d8, [sp], #16
				c.Word(0x1E2703E0).Label("exit").Leave().Word(0xFC4107E8).Ret();
				handler = c.Position;
				c.Bl(harness.Binary.GetHelper(HelperRole.BeginCatch)).Bl(harness.Binary.GetHelper(HelperRole.EndCatch)).Word(read).B("exit");
				last = c.Position;
			}, _ => new FunctionHandlers([new NativeHandler(0, handler, 1, null)], [], [new ProtectedRange(start, end, 0), new ProtectedRange(handler, last, ProtectedRange.None)], false));
		}
	}

	[Test]
	public async Task TheExceptionCanBeThrownAgain()
	{
		LiftedMethod lifted = Lift(c => c.Mov(0, 20).Bl(harness.Binary.GetHelper(HelperRole.Rethrow)));
		LiftedBlock handler = lifted.Blocks.Single(b => b.Exception is not null);

		using (Assert.Multiple())
		{
			await Assert.That(handler.Exit.Kind).IsEqualTo(BlockExitKind.Rethrow);
			await Assert.That(handler.Exit.Value).IsEqualTo(handler.Exception);
		}
	}

	/// <summary>
	/// Nothing says what happens if a call throws that is not in the tables.
	/// </summary>
	[Test]
	public async Task ACallThatIsNotInTheTablesIsRefused()
	{
		await Assert.That(FindReason(c => c.MovImmediate(0, 5), false)).IsEqualTo(StubReason.ExceptionHandler);
	}

	private StubReason? FindReason(Action<Arm64Assembler> handle, bool isComplete = true)
	{
		try
		{
			Lift(handle, isComplete);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	/// <summary>
	/// Lifts a method with one <c>try</c> block, in which it calls <c>Step(x)</c>.
	/// </summary>
	/// <param name="handle">Writes what the handler does after it has ended the exception, whose object is in x20.</param>
	/// <param name="isComplete">Whether the tables contain the call.</param>
	private LiftedMethod Lift(Action<Arm64Assembler> handle, bool isComplete = true)
	{
		ulong start = 0;
		ulong end = 0;
		ulong handler = 0;
		ulong other = 0;
		return harness.LiftArm64(method, c =>
		{
			// stp x20, x19, [sp, #-16]!
			c.Word(0xA9BF4FF4).Enter().Mov(19, 0);
			start = c.Position;
			c.Bl(harness.Binary.GetAddress(step)!.Value);
			end = c.Position;
			// ldp x20, x19, [sp], #16
			c.Mov(0, 19).Label("exit").Leave().Word(0xA8C14FF4).Ret();
			handler = c.Position;
			// cmp w1, #1
			c.Word(0x7100043F).BIf(1, "other").Bl(harness.Binary.GetHelper(HelperRole.BeginCatch)).Ldr(20, 0).Bl(harness.Binary.GetHelper(HelperRole.EndCatch));
			handle(c);
			c.B("exit").Label("other");
			other = c.Position;
			c.Trap();
		}, _ => new FunctionHandlers([new NativeHandler(0, handler, 1, null)], [],
			[.. isComplete ? [new ProtectedRange(start, end, 0)] : Array.Empty<ProtectedRange>(), new ProtectedRange(handler, other, ProtectedRange.None)], false));
	}
}
