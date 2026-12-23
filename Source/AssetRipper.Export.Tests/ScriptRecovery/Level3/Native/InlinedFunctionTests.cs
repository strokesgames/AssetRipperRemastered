using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The code of a function without a name takes the place of its call.
/// </summary>
internal class InlinedFunctionTests
{
	private const ulong First = 0x180020000;
	private const ulong Second = 0x180021000;
	private const int FunctionSize = 0x80;

	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly SyntheticImage image = new(NativePlatform.Windows, 0x180000000);
	private readonly FunctionTable table = new();

	private ulong Heal => harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "Enlist"))!.Value;

	public InlinedFunctionTests()
	{
		harness.Services = harness.Services with { Image = image };
		harness.UnwindTable = table;
	}

	[Test]
	public async Task TheMethodDoesWhatTheFunctionDoes()
	{
		AddFunction(First, c =>
		{
			c.push(rbx);
			c.mov(rbx, rcx);
			c.mov(__dword_ptr[rbx + 0x10], edx);
			c.lea(eax, __[rdx + 1]);
			c.pop(rbx);
			c.ret();
		});
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.mov(edx, 5);
			c.call(First);
			c.mov(__dword_ptr[rbx + 0x10], eax);
			c.mov(rcx, rbx);
			c.mov(edx, 7);
			c.call(First);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).Distinct().Single()).IsEqualTo(EffectKind.Store);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => (int)e.Arguments[1].Value).SequenceEqual([5, 6, 7])).IsTrue().Because("each call has its own arguments");
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(harness.Terms.Constant(8, 32));
		}
	}

	[Test]
	public async Task BranchesOfTheFunctionAreBranchesOfTheMethod()
	{
		AddFunction(First, c =>
		{
			Label other = c.CreateLabel();
			c.cmp(__dword_ptr[rcx + 0x10], 0);
			c.jne(other);
			c.mov(eax, 1);
			c.ret();
			c.Label(ref other);
			c.mov(eax, 2);
			c.ret();
		});
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.call(First);
			c.mov(__dword_ptr[rbx + 0x10], eax);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Branch);
			await Assert.That(lifted.Blocks[^1].Parameters.Length).IsEqualTo(1).Because("the two results meet behind the call");
			await Assert.That(lifted.Blocks[^1].Effects.Single().Kind).IsEqualTo(EffectKind.Store);
		}
	}

	[Test]
	public async Task AJumpToAnotherFunctionIsACallInTheMethod()
	{
		AddFunction(First, c =>
		{
			c.add(__dword_ptr[rcx + 0x10], 1);
			c.jmp(Heal);
		});
		AddFunction(Heal, c => c.ret());
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.call(First);
			c.mov(eax, __dword_ptr[rbx + 0x10]);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.Call])).IsTrue();
			await Assert.That(lifted.Blocks[0].Exit.Value!.Kind).IsEqualTo(TermKind.Load).Because("the method goes on behind the call");
		}
	}

	[Test]
	public async Task AFunctionCanCallAnotherOne()
	{
		AddFunction(Second, c =>
		{
			c.mov(__dword_ptr[rcx + 0x10], 3);
			c.ret();
		});
		AddFunction(First, c =>
		{
			c.sub(rsp, 0x28);
			c.call(Second);
			c.mov(eax, 4);
			c.add(rsp, 0x28);
			c.ret();
		});
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", CallFirst);
		AddFunction(First, c => c.jmp(Second));
		LiftedMethod jumping = harness.Lift("Unit", "Enlist", CallFirst);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(harness.Terms.Constant(4, 32));
			await Assert.That(jumping.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Store);
		}
	}

	/// <summary>
	/// A jump to a function that throws must not come back behind the call.
	/// </summary>
	[Test]
	public async Task AFunctionThatThrowsEndsTheMethod()
	{
		AddFunction(First, c =>
		{
			Label isNull = c.CreateLabel();
			c.test(rdx, rdx);
			c.je(isNull);
			c.mov(__dword_ptr[rdx + 0x10], 3);
			c.ret();
			c.Label(ref isNull);
			c.jmp(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
		});
		LiftedMethod lifted = harness.Lift("Unit", "Attack", CallFirst);

		await Assert.That(lifted.Blocks.Single().Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Store])).IsTrue();
	}

	[Test]
	public async Task WhatIsNotUnderstoodInTheFunctionKeepsTheMethodAStub()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(c =>
			{
				c.xor(eax, eax);
				c.ret();
			})).IsNull();
			await Assert.That(FindReason(c => c.ret())).IsEqualTo(StubReason.UnknownNativeFunction).Because("nobody knows what was there");
			await Assert.That(FindReason(c =>
			{
				c.rdtsc();
				c.ret();
			})).IsNotNull().Because("an instruction is not known");
			await Assert.That(FindReason(c =>
			{
				c.mov(__qword_ptr[rsp], rcx);
				c.ret();
			})).IsNotNull().Because("it returns to another place");
			await Assert.That(FindReason(c =>
			{
				c.push(rcx);
				c.ret();
			})).IsNotNull().Because("it leaves something on the stack");
			await Assert.That(FindReason(c =>
			{
				c.test(rdx, rdx);
				c.je(Heal);
				c.ret();
			})).IsEqualTo(StubReason.UnknownNativeFunction).Because("it can jump to another function and also go on");
			await Assert.That(FindReason(c =>
			{
				c.sub(rsp, 0x28);
				c.call(First);
				c.add(rsp, 0x28);
				c.ret();
			})).IsEqualTo(StubReason.UnknownNativeFunction).Because("it calls itself");
			await Assert.That(FindReason(c => c.ret(), true)).IsEqualTo(StubReason.UnknownNativeFunction).Because("it has a handler");
		}
	}

	/// <summary>
	/// The caller relies on the registers that a function has to give back.
	/// </summary>
	[Test]
	public async Task AFunctionThatChangesARegisterOfItsCallerIsSeen()
	{
		AddFunction(First, c =>
		{
			c.mov(rbx, rdx);
			c.ret();
		});

		await Assert.That(harness.FindReason("Unit", "Attack", CallFirst)).IsNotNull().Because("the register of the caller of the method is lost");
	}

	private StubReason? FindReason(Action<Assembler> function, bool hasHandler = false)
	{
		AddFunction(First, function, hasHandler);
		return harness.FindReason("Unit", "Attack", CallFirst);
	}

	private static void CallFirst(Assembler c)
	{
		c.sub(rsp, 0x28);
		c.call(First);
		c.add(rsp, 0x28);
		c.ret();
	}

	private void AddFunction(ulong address, Action<Assembler> assemble, bool hasHandler = false)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		byte[] bytes = new byte[FunctionSize];
		bytes.AsSpan().Fill(0xCC);
		stream.ToArray().CopyTo(bytes, 0);
		image.Replace(address, bytes);
		table.Entries[address] = new UnwindEntry([new CodeRange(address, FunctionSize)], hasHandler);
	}

	private sealed class FunctionTable : IUnwindTable
	{
		public Dictionary<ulong, UnwindEntry> Entries { get; } = [];

		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			return Entries.TryGetValue(address, out entry) ? UnwindLookup.Found : UnwindLookup.Missing;
		}
	}
}
