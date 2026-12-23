using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Traps behind a call, which a compiler writes if it knows that the called method only throws.
/// </summary>
internal class TrapTests
{
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private SampleGame Game => harness.Game;

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task NothingComesBehindACallWithATrap(bool isUndefinedInstruction)
	{
		ManagedMethod attack = Game.FindMethod("Unit", "Attack");
		LiftedMethod lifted = harness.Lift("Unit", "SetHealth", c =>
		{
			Label isFine = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(edx, edx);
			c.jne(isFine);
			c.mov(rdx, rcx);
			c.call(harness.Binary.GetAddress(attack)!.Value);
			if (isUndefinedInstruction)
			{
				c.ud2();
			}
			else
			{
				c.int3();
			}
			c.Label(ref isFine);
			c.add(rsp, 0x28);
			c.ret();
		});
		LiftedBlock end = lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Throw);

		using (Assert.Multiple())
		{
			await Assert.That(end.Effects[^1].Method).IsSameReferenceAs(attack);
			await Assert.That(end.Exit.Value).IsSameReferenceAs(lifted.Terms.NeverReturned(attack));
			await Assert.That(lifted.Blocks.Count(b => b.Exit.Kind is BlockExitKind.Return)).IsEqualTo(1);
		}
	}

	/// <summary>
	/// A trap that no call explains can be anything, for example what a program does that has noticed an error.
	/// </summary>
	[Test]
	public async Task ATrapSomewhereElseIsRefused()
	{
		ulong attack = harness.Binary.GetAddress(Game.FindMethod("Unit", "Attack"))!.Value;
		(string Because, Action<Assembler> Assemble)[] cases =
		[
			("there is no call", c => c.int3()),
			("something comes between the call and the trap", c =>
			{
				c.sub(rsp, 0x28);
				c.mov(rdx, rcx);
				c.call(attack);
				c.nop();
				c.int3();
			}),
			("the runtime function returns", c =>
			{
				c.sub(rsp, 0x28);
				c.mov(rcx, rdx);
				c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
				c.int3();
			}),
			("the call is on another way", c =>
			{
				Label trap = c.CreateLabel();
				c.sub(rsp, 0x28);
				c.mov(rdx, rcx);
				c.call(attack);
				c.test(edx, edx);
				c.jne(trap);
				c.add(rsp, 0x28);
				c.ret();
				c.Label(ref trap);
				c.int3();
			}),
			("the program asks the system for something", c =>
			{
				c.sub(rsp, 0x28);
				c.mov(rdx, rcx);
				c.call(attack);
				c.@int(0x29);
			}),
		];

		using (Assert.Multiple())
		{
			foreach ((string because, Action<Assembler> assemble) in cases)
			{
				await Assert.That(harness.FindReason("Unit", "SetHealth", assemble)).IsNotNull().Because(because);
			}
		}
	}
}
