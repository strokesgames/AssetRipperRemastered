using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Calls, returns, divisions and the end of what the lifter understands.
/// </summary>
internal class NativeEvaluatorTests
{
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	[Test]
	public async Task AReturnValueIsCutDownToItsType()
	{
		LiftedMethod lifted = harness.Lift("Unit", "IsAlive", c =>
		{
			c.mov(eax, __dword_ptr[rcx + 0x10]);
			c.ret();
		});
		Term health = new EffectRecorder(Terms, 0, [], []).Load(Terms.FieldAddress(Terms.Argument(0, Game.Unit), Game.FindField("Unit", "health")), Game.Int32);

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.Truncate(health, 8));
	}

	/// <summary>
	/// Such a call is an operation: nothing before it has to be read again, and it is no effect.
	/// </summary>
	[Test]
	public async Task AFunctionOfTheCLibraryComputesANumber()
	{
		ManagedField speed = Game.FindField("Unit", "speed");
		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.movss(xmm1, __dword_ptr[rbx + 0x18]);
			c.movaps(xmm0, xmm1);
			c.call(harness.Binary.GetHelper(HelperRole.ComputeNumber));
			c.movss(__dword_ptr[rbx + 0x18], xmm0);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});
		Term address = Terms.FieldAddress(Terms.Argument(0, Game.Unit), speed);
		Term before = new EffectRecorder(Terms, 0, [], []).Load(address, Game.Single);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects).HasSingleItem();
			await Assert.That(lifted.Blocks[0].Effects[0].Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments[1]).IsSameReferenceAs(Terms.FloatFunction(NumberFunction.Power, before, before));
			await Assert.That(harness.FindReason("Unit", "Enlist", c => c.jmp(harness.Binary.GetHelper(HelperRole.ComputeNumber)))).IsEqualTo(StubReason.UndefinedValue).Because("nothing has set the operands");
		}
	}

	[Test]
	public async Task AReturnCanHaveASizeOfZero()
	{
		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "Enlist", c => c.ret(0))).IsNull();
			await Assert.That(harness.FindReason("Unit", "Enlist", c => c.ret(8))).IsEqualTo(StubReason.UnsupportedInstruction);
		}
	}

	[Test]
	public async Task UndefinedValuesAreRefused()
	{
		ulong getHealth = harness.Binary.GetAddress(Game.FindMethod("Unit", "GetHealth"))!.Value;
		(string Name, string Method, Action<Assembler> Assemble)[] samples =
		[
			("a register that is no argument", "GetHealth", c => c.nop()),
			("the upper half of an argument", "SetHealth", c => c.mov(__qword_ptr[rcx + 0x10], rdx)),
			("a register after a call", "SetHealth", c =>
			{
				c.push(rbx);
				c.sub(rsp, 0x20);
				c.mov(rbx, rcx);
				c.call(getHealth);
				c.mov(__dword_ptr[rbx + 0x10], edx);
				c.add(rsp, 0x20);
				c.pop(rbx);
			}),
			("the space for arguments after a call", "SetHealth", c =>
			{
				c.push(rbx);
				c.sub(rsp, 0x20);
				c.mov(rbx, rcx);
				c.mov(__dword_ptr[rsp + 8], edx);
				c.call(getHealth);
				c.mov(eax, __dword_ptr[rsp + 8]);
				c.mov(__dword_ptr[rbx + 0x10], eax);
				c.add(rsp, 0x20);
				c.pop(rbx);
			}),
			("the space below the stack pointer after a call", "SetHealth", c =>
			{
				c.push(rbx);
				c.push(rdx);
				c.pop(rax);
				c.sub(rsp, 0x20);
				c.mov(rbx, rcx);
				c.call(getHealth);
				c.add(rsp, 0x20);
				c.mov(eax, __dword_ptr[rsp - 8]);
				c.mov(__dword_ptr[rbx + 0x10], eax);
				c.pop(rbx);
			}),
			("a flag after a multiplication", "SetHealth", c =>
			{
				c.imul(edx, edx);
				c.sete(al);
				c.mov(__byte_ptr[rcx + 0x14], al);
			}),
			("a register that is not restored", "Enlist", c => c.xor(ebx, ebx)),
			("the stack pointer", "Enlist", c => c.sub(rsp, 8)),
		];

		using (Assert.Multiple())
		{
			foreach ((string name, string method, Action<Assembler> assemble) in samples)
			{
				await Assert.That(harness.FindReason("Unit", method, c =>
				{
					assemble(c);
					c.ret();
				})).IsEqualTo(StubReason.UndefinedValue).Because(name);
			}
		}
	}

	[Test]
	public async Task AStackSlotOfTheCallerOutlivesACall()
	{
		// The place is above the space that the callee may use.
		LiftedMethod lifted = harness.Lift("Unit", "SetHealth", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x30);
			c.mov(rbx, rcx);
			c.mov(__dword_ptr[rsp + 0x20], edx);
			c.call(harness.Binary.GetAddress(Game.FindMethod("Unit", "GetHealth"))!.Value);
			c.mov(edx, __dword_ptr[rsp + 0x20]);
			c.mov(__dword_ptr[rbx + 0x10], edx);
			c.add(rsp, 0x30);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Effects[^1].Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Int32));
	}

	[Test]
	public async Task ArgumentsThatCannotBePassedAreRefused()
	{
		ulong setHealth = harness.Binary.GetAddress(Game.FindMethod("Unit", "SetHealth"))!.Value;
		ulong attack = harness.Binary.GetAddress(Game.FindMethod("Unit", "Attack"))!.Value;

		using (Assert.Multiple())
		{
			await Assert.That(FindReasonOfCall(setHealth, c => c.mov(edx, r10d))).IsEqualTo(StubReason.UndefinedValue).Because("nothing has set the register");
			await Assert.That(FindReasonOfCall(attack, c => { })).IsEqualTo(StubReason.NotExpressible).Because("the register still holds the MethodInfo of the caller");
			await Assert.That(FindReasonOfCall(attack, c => c.lea(rdx, __[rsp + 0x20]))).IsEqualTo(StubReason.StackAddressEscapes);
			await Assert.That(FindReasonOfCall(attack, c => c.lea(rdx, __[rcx + 0x20]))).IsEqualTo(StubReason.ReferenceUsedAsInteger);
			await Assert.That(FindReasonOfCall(attack, c => c.xor(edx, edx))).IsNull();
			await Assert.That(FindReasonOfCall(0x180006000, c => { })).IsEqualTo(StubReason.UnknownNativeFunction);
		}
	}

	[Test]
	public async Task ArgumentsOnTheStackAreBehindTheReturnAddress()
	{
		harness.UseConvention(new StackConvention(harness.Services.Convention));
		ulong setHealth = harness.Binary.GetAddress(Game.FindMethod("Unit", "SetHealth"))!.Value;
		// The caller gets its number on the stack and passes it on twice: with a call and with a jump.
		LiftedMethod called = harness.Lift("Unit", "SetHealth", c =>
		{
			c.sub(rsp, 0x38);
			c.mov(eax, __dword_ptr[rsp + 0x60]);
			c.mov(__dword_ptr[rsp + 0x20], eax);
			c.call(setHealth);
			c.add(rsp, 0x38);
			c.ret();
		});
		LiftedMethod jumped = harness.Lift("Unit", "SetHealth", c => c.jmp(setHealth));
		StubReason? reused = harness.FindReason("Unit", "SetHealth", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x30);
			c.mov(rbx, rcx);
			c.mov(eax, __dword_ptr[rsp + 0x60]);
			c.mov(__dword_ptr[rsp + 0x20], eax);
			c.call(setHealth);
			c.mov(eax, __dword_ptr[rsp + 0x20]);
			c.mov(__dword_ptr[rbx + 0x10], eax);
			c.add(rsp, 0x30);
			c.pop(rbx);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(called.Blocks[0].Effects.Single().Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Int32));
			await Assert.That(jumped.Blocks[0].Effects.Single().Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Int32));
			await Assert.That(reused).IsEqualTo(StubReason.UndefinedValue).Because("the callee may have overwritten its argument");
		}
	}

	[Test]
	public async Task CodeWithoutAKnownWayOnIsRefused()
	{
		(StubReason Reason, string Name, Action<Assembler> Assemble)[] samples =
		[
			(StubReason.UnsupportedInstruction, "by a counter", c =>
			{
				Label end = c.CreateLabel();
				c.jrcxz(end);
				c.Label(ref end);
				c.ret();
			}),
			(StubReason.JumpTable, "computed", c => c.jmp(rdx)),
			(StubReason.VirtualCall, "computed call", c => c.call(rdx)),
			(StubReason.ControlFlow, "a trap", c => c.int3()),
			(StubReason.JumpOutOfMethod, "past the end", c => c.nop()),
			(StubReason.UnknownNativeFunction, "out of the method", c => c.jmp(0x180007000)),
			(StubReason.UndecodableCode, "into data", c => c.db((byte)0x06)),
		];

		using (Assert.Multiple())
		{
			foreach ((StubReason reason, string name, Action<Assembler> assemble) in samples)
			{
				await Assert.That(harness.FindReason("Unit", "SetHealth", assemble)).IsEqualTo(reason).Because(name);
			}
		}
	}

	[Test]
	public async Task ADecidedBranchIsFollowed()
	{
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			Label other = c.CreateLabel();
			c.xor(eax, eax);
			c.test(eax, eax);
			c.jne(other);
			c.mov(eax, 7);
			c.ret();
			c.Label(ref other);
			c.mov(eax, 8);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.Int32(7));
	}

	[Test]
	public async Task AVirtualCallIsRecognized()
	{
		harness.Services = harness.Services with { Layout = new VirtualTableLayout(harness.Binary) };

		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "Enlist", c =>
			{
				c.mov(rax, __qword_ptr[rcx]);
				c.jmp(__qword_ptr[rax + 0x138]);
			})).IsEqualTo(StubReason.VirtualCall);
			await Assert.That(harness.FindReason("Unit", "Enlist", c =>
			{
				c.mov(rax, __qword_ptr[rcx]);
				c.mov(rax, __qword_ptr[rax + 0x80]);
				c.ret();
			})).IsEqualTo(StubReason.TypeTest);
		}
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task ADivisionByAConstantNeedsNoCheck(NativePlatform platform)
	{
		LifterHarness divider = new(platform);
		LiftedMethod lifted = divider.Lift("Unit", "GetHealth", c =>
		{
			c.mov(eax, __dword_ptr[divider.First + 0x10]);
			c.mov(r8d, 7);
			c.cdq();
			c.idiv(r8d);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects).IsEmpty();
			await Assert.That(lifted.Blocks[0].Exit.Value!.Kind).IsEqualTo(TermKind.DivideSigned);
		}
	}

	[Test]
	public async Task ADivisionByAVariableThrowsOnWindowsAndIsRefusedOtherwise()
	{
		LifterHarness systemV = new(NativePlatform.SystemV);
		LiftedMethod signed = harness.Lift("Unit", "GetHealth", c => DivideFields(harness, c, true, false));
		LiftedMethod unsigned = harness.Lift("Unit", "GetHealth", c => DivideFields(harness, c, false, false));

		using (Assert.Multiple())
		{
			await Assert.That(signed.Blocks[0].Effects.Select(e => e.Exception).SequenceEqual([RuntimeException.DivideByZero, RuntimeException.Overflow])).IsTrue();
			await Assert.That(unsigned.Blocks[0].Effects.Select(e => e.Exception).SequenceEqual([RuntimeException.DivideByZero])).IsTrue();
			await Assert.That(systemV.FindReason("Unit", "GetHealth", c => DivideFields(systemV, c, true, false))).IsEqualTo(StubReason.UnprovenDivision);
			await Assert.That(systemV.FindReason("Unit", "GetHealth", c => DivideFields(systemV, c, false, false))).IsEqualTo(StubReason.UnprovenDivision);
		}
	}

	[Test]
	public async Task ADivisionThatCanFailMustBeTheOnlyEffect()
	{
		// try { return a / b; } finally { count++; } looks the same as count++; return a / b; because the compiler removes the handler.
		await Assert.That(harness.FindReason("Unit", "GetHealth", c => DivideFields(harness, c, true, true))).IsEqualTo(StubReason.UnprovenDivision);
	}

	/// <summary>
	/// Divides one field by another one and may also store to a third one.
	/// </summary>
	private static void DivideFields(LifterHarness divider, Assembler c, bool isSigned, bool hasStore)
	{
		c.mov(eax, __dword_ptr[divider.First + 0x10]);
		c.mov(r9d, __dword_ptr[divider.First + 0x30]);
		if (hasStore)
		{
			c.inc(__dword_ptr[divider.First + 0x34]);
		}
		if (isSigned)
		{
			c.cdq();
			c.idiv(r9d);
		}
		else
		{
			c.xor(edx, edx);
			c.div(r9d);
		}
		c.ret();
	}

	[Test]
	public async Task LimitsStopAMethod()
	{
		static void Assemble(Assembler c)
		{
			for (int i = 0; i < 30; i++)
			{
				c.imul(edx, edx);
				c.shr(edx, 1);
			}
			c.mov(__dword_ptr[rcx + 0x10], edx);
			c.ret();
		}

		StubReason? Limit(EngineLimits limits)
		{
			harness.Terms = new TermFactory(limits);
			return harness.FindReason("Unit", "SetHealth", Assemble);
		}

		using (Assert.Multiple())
		{
			await Assert.That(Limit(EngineLimits.Default)).IsNull();
			await Assert.That(Limit(EngineLimits.Default with { Instructions = 50 })).IsEqualTo(StubReason.CodeSizeLimit);
			await Assert.That(Limit(EngineLimits.Default with { TermWork = 100 })).IsEqualTo(StubReason.WorkLimit);
		}
	}

	private StubReason? FindReasonOfCall(ulong target, Action<Assembler> setArguments)
	{
		return harness.FindReason("Unit", "Enlist", c =>
		{
			c.sub(rsp, 0x38);
			setArguments(c);
			c.call(target);
			c.add(rsp, 0x38);
			c.ret();
		});
	}

	/// <summary>
	/// A convention that passes the last argument on the stack, as if there were more before it.
	/// </summary>
	private sealed class StackConvention(ICallingConvention convention) : ICallingConvention
	{
		public int ShadowSpace => convention.ShadowSpace;

		public MethodPlacement GetPlacement(ManagedMethod method)
		{
			MethodPlacement placement = convention.GetPlacement(method);
			ArgumentPlacement last = placement.Arguments[^1];
			PlacedPiece piece = new(NativeLocation.OnStack(0x28), 0, last.Pieces[0].Size);
			return new MethodPlacement([.. placement.Arguments[..^1], last with { Pieces = [piece] }], placement.MethodInfo, placement.ReturnPieces, null, false);
		}

		public bool IsPreserved(Register register)
		{
			return convention.IsPreserved(register);
		}
	}

	/// <summary>
	/// The offsets of the samples with that of the table of virtual methods.
	/// </summary>
	private sealed class VirtualTableLayout(IRuntimeLayout layout) : IRuntimeLayout
	{
		public RuntimeOffsetStatus GetStatus(RuntimeOffset offset)
		{
			return offset is RuntimeOffset.ClassVirtualTable ? RuntimeOffsetStatus.Proven : layout.GetStatus(offset);
		}

		public bool TryGet(RuntimeOffset offset, out int value)
		{
			value = 0x138;
			return offset is RuntimeOffset.ClassVirtualTable || layout.TryGet(offset, out value);
		}
	}
}
