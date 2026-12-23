using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The code of a function without a name takes the place of its call in ARM64 code, too, where the return address is in x30.
/// </summary>
internal class Arm64InlinedFunctionTests
{
	private const int StackPointer = 31;
	private const ulong First = 0x180020000;
	private const ulong Second = 0x180021000;

	private readonly LifterHarness harness = new(NativePlatform.Arm64);
	private readonly AddedFunctions functions;

	public Arm64InlinedFunctionTests()
	{
		functions = new AddedFunctions(harness);
	}

	[Test]
	public async Task TheMethodDoesWhatTheFunctionDoes()
	{
		// str w1, [x0, #16], and add w0, w1, #1
		functions.AddArm64(First, c => c.StrW(1, 0, 16).Word(0x11000420).Ret());
		LiftedMethod lifted = harness.LiftArm64(harness.Game.FindMethod("Unit", "GetHealth"), c => c.Enter().Mov(19, 0).MovImmediate(1, 5).Bl(First).StrW(0, 19, 16)
			.Mov(0, 19).MovImmediate(1, 7).Bl(First).Leave().Ret());

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).Distinct().Single()).IsEqualTo(EffectKind.Store);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => (int)e.Arguments[1].Value).SequenceEqual([5, 6, 7])).IsTrue().Because("each call has its own arguments");
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(harness.Terms.Constant(8, 32));
		}
	}

	[Test]
	public async Task AFunctionCanBranchAndCallAnotherOne()
	{
		functions.AddArm64(Second, c => c.StrW(1, 0, 16).Ret());
		functions.AddArm64(First, c => c.Enter().LdrW(8, 0, 16).Cbz(8, "end", false).MovImmediate(1, 3).Bl(Second).Label("end").MovImmediate(0, 4).Leave().Ret());
		LiftedMethod lifted = harness.LiftArm64(harness.Game.FindMethod("Unit", "GetHealth"), CallFirst);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Branch);
			await Assert.That(lifted.Blocks.SelectMany(b => b.Effects).Single().Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(lifted.Blocks[^1].Exit.Value).IsSameReferenceAs(harness.Terms.Constant(4, 32));
		}
	}

	/// <summary>
	/// A jump to another function is a call, and one to a function that throws must not come back behind the call.
	/// </summary>
	[Test]
	public async Task AFunctionCanEndWithAJump()
	{
		functions.AddArm64(Second, c => c.StrW(2, 1, 16).Ret());
		functions.AddArm64(First, c => c.Cbz(1, "null").MovImmediate(2, 3).B(Second).Label("null").B(harness.Binary.GetHelper(HelperRole.ThrowNullReference)));
		LiftedMethod lifted = harness.LiftArm64(harness.Game.FindMethod("Unit", "Attack"), CallFirst);

		await Assert.That(lifted.Blocks.Single().Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Store])).IsTrue();
	}

	[Test]
	public async Task WhatIsNotUnderstoodInTheFunctionKeepsTheMethodAStub()
	{
		functions.AddArm64(Second, c => c.StrW(2, 1, 16).Ret());

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(c => c.MovImmediate(0, 0).Ret())).IsNull();
			await Assert.That(FindReason(c => c.Ret())).IsEqualTo(StubReason.UnknownNativeFunction).Because("nobody knows what was there");
			await Assert.That(FindReason(c => c.Mov(30, 1).Ret())).IsEqualTo(StubReason.UnknownNativeFunction).Because("it returns to another place");
			await Assert.That(FindReason(c => c.MovImmediate(2, 3).Bl(Second).Ret())).IsEqualTo(StubReason.UnknownNativeFunction).Because("the call has changed x30");
			await Assert.That(FindReason(c => c.Bl(harness.Binary.GetHelper(HelperRole.MemoryBarrier)).Ret())).IsEqualTo(StubReason.UnknownNativeFunction).Because("a real call changes x30, too");
			await Assert.That(FindReason(c => c.Mov(19, 1).Ret())).IsEqualTo(StubReason.UndefinedValue).Because("the caller of the method needs x19");
			await Assert.That(FindReason(c => c.Add(StackPointer, StackPointer, -16).Ret())).IsNotNull().Because("the stack is not the same afterwards");
			await Assert.That(FindReason(c => c.Br(30))).IsEqualTo(StubReason.UnknownNativeFunction).Because("a return is no call");
			await Assert.That(FindReason(c => c.Enter().Bl(First).Leave().Ret())).IsEqualTo(StubReason.UnknownNativeFunction).Because("it calls itself");
		}
	}

	private StubReason? FindReason(Action<Arm64Assembler> function)
	{
		functions.AddArm64(First, function);
		// str x30, [sp, #-16]!, and ldr x30, [sp], #16. The method does not use x19, so it is not saved.
		return harness.FindArm64Reason(harness.Game.FindMethod("Unit", "Attack"), c => c.Word(0xF81F0FFE).Bl(First).Word(0xF84107FE).Ret());
	}

	private static void CallFirst(Arm64Assembler c)
	{
		c.Enter().Bl(First).Leave().Ret();
	}
}
