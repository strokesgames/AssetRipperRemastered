using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// How memory accesses become fields, constants and metadata.
/// </summary>
internal class MemoryLiftingTests
{
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	private Term Self => Terms.Argument(0, Game.Unit);

	[Test]
	public async Task APartOfAFieldIsAPartOfItsValue()
	{
		// return *((byte*)&health + 1) != 0, more or less
		LiftedMethod lifted = harness.Lift("Unit", "IsAlive", c =>
		{
			c.movzx(eax, __byte_ptr[rcx + 0x11]);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.Extract(LoadField("health", Game.Int32), 8, 8));
	}

	[Test]
	public async Task AWideStoreIsDividedIntoFields()
	{
		LiftedMethod lifted = harness.Lift("Unit", "SetHealth", c =>
		{
			c.mov(eax, edx);
			c.mov(rdx, 0x4000000000050100);
			c.or(rax, rdx);
			c.mov(__qword_ptr[rcx + 0x10], rax);
			c.ret();
		});
		Effect[] effects = [.. lifted.Blocks[0].Effects];

		using (Assert.Multiple())
		{
			await Assert.That(effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.Store, EffectKind.Store])).IsTrue();
			await Assert.That(effects[0].Arguments[0]).IsSameReferenceAs(GetAddress("health"));
			await Assert.That(effects[0].Arguments[1]).IsSameReferenceAs(Terms.Or(Terms.Argument(1, Game.Int32), Terms.Int32(0x50100)));
			await Assert.That(effects[1].Arguments[0]).IsSameReferenceAs(GetAddress("alive"));
			await Assert.That(effects[1].Arguments[1]).IsSameReferenceAs(Terms.Constant(0, 8));
			await Assert.That(effects[2].Arguments[0]).IsSameReferenceAs(GetAddress("level"));
			await Assert.That(effects[2].Arguments[1]).IsSameReferenceAs(Terms.Constant(0x4000, 16));
		}
	}

	[Test]
	public async Task PaddingIsNotStored()
	{
		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c =>
		{
			c.xorps(xmm0, xmm0);
			c.movups(__xmmword_ptr[rcx + 0x18], xmm0);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Arguments[0]).SequenceEqual([GetAddress("speed"), GetAddress("name")])).IsTrue();
	}

	[Test]
	public async Task PaddingIsUndefined()
	{
		// The upper half of the register comes from the gap behind the field.
		StubReason? lowHalf = harness.FindReason("Unit", "GetHealth", c =>
		{
			c.mov(rax, __qword_ptr[rcx + 0x18]);
			c.ret();
		});
		StubReason? highHalf = harness.FindReason("Unit", "GetHealth", c =>
		{
			c.mov(rax, __qword_ptr[rcx + 0x18]);
			c.shr(rax, 32);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lowHalf).IsNull();
			await Assert.That(highHalf).IsEqualTo(StubReason.UndefinedValue);
		}
	}

	[Test]
	public async Task TwoFieldsCanBeCopiedAtOnce()
	{
		LiftedMethod lifted = harness.Lift("Unit", "Attack", c =>
		{
			c.movups(xmm0, __xmmword_ptr[rdx + 0x20]);
			c.movups(__xmmword_ptr[rcx + 0x20], xmm0);
			c.ret();
		});
		Term other = Terms.Argument(1, Game.Unit);
		EffectRecorder expected = new(Terms, 0, [], []);
		Term name = expected.Load(Terms.FieldAddress(other, Game.FindField("Unit", "name")), Game.Model.StringType);
		Term target = expected.Load(Terms.FieldAddress(other, Game.FindField("Unit", "target")), Game.Unit);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Length).IsEqualTo(2);
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments.SequenceEqual([GetAddress("name"), name])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[1].Arguments.SequenceEqual([GetAddress("target"), target])).IsTrue();
		}
	}

	[Test]
	public async Task AFieldInAStructureHasAPath()
	{
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			c.mov(eax, __dword_ptr[rcx + 0x34]);
			c.ret();
		});
		Term address = Terms.FieldAddress(GetAddress("position"), Game.FindField("Point", "Y"));

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(new EffectRecorder(Terms, 0, [], []).Load(address, Game.Int32));
	}

	[Test]
	public async Task ConstantsInTheImageAreRead()
	{
		// The number is behind the code, which nothing can change.
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			Label number = c.CreateLabel();
			c.mov(eax, __dword_ptr[number]);
			c.ret();
			c.Label(ref number);
			c.dd(0x12345678);
		}, isReadable: true);

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.Int32(0x12345678));
	}

	[Test]
	public async Task AnAddressInTheBinaryIsNoNumber()
	{
		StubReason? address = harness.FindReason("Unit", "Enlist", c =>
		{
			c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rax, LifterHarness.Global(harness.Binary.GuardFlag)));
			c.mov(__dword_ptr[rcx + 0x10], eax);
			c.ret();
		});

		await Assert.That(address).IsEqualTo(StubReason.NotExpressible);
	}

	[Test]
	public async Task AccessesThatAreNoFieldsAreRefused()
	{
		(StubReason Reason, string Name, Action<Assembler> Assemble)[] samples =
		[
			(StubReason.PartialFieldStore, "a part of a number", c => c.mov(__byte_ptr[rcx + 0x10], 1)),
			(StubReason.PartialFieldStore, "a part of the last field", c => c.mov(__qword_ptr[rcx + 0x2C], 0)),
			(StubReason.PartialFieldStore, "a part of a reference", c => c.mov(__dword_ptr[rcx + 0x20], 0)),
			(StubReason.UnknownField, "a part of a loaded reference", c => c.mov(eax, __dword_ptr[rcx + 0x24])),
			(StubReason.UnknownField, "behind the object", c => c.mov(__dword_ptr[rcx + 0x100], 1)),
			(StubReason.UnknownField, "the header", c => c.mov(eax, __dword_ptr[rcx + 8])),
			(StubReason.UntypedMemory, "a number as an address", c => c.mov(eax, __dword_ptr[r10])),
			(StubReason.UntypedMemory, "a fixed address", c => c.AddInstruction(Instruction.Create(Code.Mov_r32_rm32, Register.EAX, new MemoryOperand(Register.None, 0x1000, 4)))),
			(StubReason.UntypedMemory, "an index", c => c.mov(eax, __dword_ptr[rcx + rdx * 4])),
			(StubReason.UntypedMemory, "a global variable", c => c.AddInstruction(Instruction.Create(Code.Mov_rm32_imm32, LifterHarness.Global(harness.Binary.GuardFlag + 0x100), 1))),
			(StubReason.StackAddressEscapes, "a variable place on the stack", c => c.mov(__dword_ptr[rsp + rdx * 4 - 0x20], 1)),
			(StubReason.StackAddressEscapes, "the return address", c => c.mov(__qword_ptr[rsp], 1)),
			(StubReason.StackAddressEscapes, "the frame of the caller", c => c.mov(__qword_ptr[rsp + 0x28], 1)),
			(StubReason.StackAddressEscapes, "a stored stack address", c => c.mov(__qword_ptr[rcx + 0x20], rsp)),
			(StubReason.ReferenceUsedAsInteger, "arithmetic on a reference", c =>
			{
				c.imul(rcx, rcx, 3);
				c.mov(__dword_ptr[rax], ecx);
			}),
		];

		using (Assert.Multiple())
		{
			foreach ((StubReason reason, string name, Action<Assembler> assemble) in samples)
			{
				StubReason? actual = harness.FindReason("Unit", "SetHealth", c =>
				{
					c.mov(rax, rcx);
					c.add(rax, 0x10);
					c.movsxd(r10, edx);
					assemble(c);
					c.ret();
				});
				await Assert.That(actual).IsEqualTo(reason).Because(name);
			}
		}
	}

	[Test]
	public async Task ReferencesAndNumbersAreNotMixedUp()
	{
		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "Attack", c =>
			{
				c.mov(__dword_ptr[rcx + 0x10], edx);
				c.ret();
			})).IsEqualTo(StubReason.ReferenceUsedAsInteger).Because("half a reference as a number");
			await Assert.That(harness.FindReason("Unit", "SetHealth", c =>
			{
				c.mov(edx, edx);
				c.mov(__qword_ptr[rcx + 0x20], rdx);
				c.ret();
			})).IsEqualTo(StubReason.UntypedMemory).Because("a number as a reference");
			await Assert.That(harness.FindReason("Unit", "Enlist", c =>
			{
				c.and(__qword_ptr[rcx + 0x20], 0);
				c.ret();
			})).IsNull().Because("zero is null");
		}
	}

	[Test]
	public async Task AMetadataSlotNeedsItsGuard()
	{
		void ReturnSlot(Assembler c)
		{
			LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot("unit"));
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "Describe", ReturnSlot)).IsEqualTo(StubReason.UnresolvedMetadata);
			await Assert.That(harness.FindReason("Unit", "Describe", c =>
			{
				c.push(rbx);
				c.sub(rsp, 0x20);
				harness.LoadMetadata(c, [Game.Unit]);
				c.add(rsp, 0x20);
				c.pop(rbx);
				ReturnSlot(c);
			})).IsEqualTo(StubReason.UnresolvedMetadata).Because("the guard loads another slot");
			await Assert.That(harness.FindReason("Unit", "Describe", c =>
			{
				c.push(rbx);
				c.sub(rsp, 0x20);
				harness.LoadMetadata(c, [Game.Unit, "unit"]);
				c.add(rsp, 0x20);
				c.pop(rbx);
				ReturnSlot(c);
			})).IsNull();
		}
	}

	[Test]
	public async Task AnUnprovenOffsetCostsOnlyTheMethodsThatNeedIt()
	{
		harness.Services = harness.Services with { Layout = new PartialLayout(harness.Binary, RuntimeOffset.ClassStaticFields) };

		using (Assert.Multiple())
		{
			await Assert.That(FindReasonOfSample("GetCount")).IsEqualTo(StubReason.RuntimeLayout);
			await Assert.That(FindReasonOfSample("GetHealth")).IsNull();
			await Assert.That(FindReasonOfSample("Describe")).IsNull();
		}
	}

	private StubReason? FindReasonOfSample(string name)
	{
		try
		{
			harness.Lift(Game.FindMethod("Unit", name));
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	private Term GetAddress(string field)
	{
		return Terms.FieldAddress(Self, Game.FindField("Unit", field));
	}

	private Term LoadField(string field, ManagedType type)
	{
		return new EffectRecorder(Terms, 0, [], []).Load(GetAddress(field), type);
	}

	/// <summary>
	/// A layout in which one offset is not proven.
	/// </summary>
	private sealed class PartialLayout(IRuntimeLayout layout, RuntimeOffset missing) : IRuntimeLayout
	{
		public RuntimeOffsetStatus GetStatus(RuntimeOffset offset)
		{
			return offset == missing ? RuntimeOffsetStatus.Contradicted : layout.GetStatus(offset);
		}

		public bool TryGet(RuntimeOffset offset, out int value)
		{
			value = 0;
			return offset != missing && layout.TryGet(offset, out value);
		}
	}
}
