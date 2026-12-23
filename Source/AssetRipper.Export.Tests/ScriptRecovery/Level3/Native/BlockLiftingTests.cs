using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// What the blocks of a method know about registers, the stack, the flags and the runtime when several ways lead to them.
/// </summary>
internal class BlockLiftingTests
{
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private ulong GetHealth => harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "GetHealth"))!.Value;

	[Test]
	public async Task AConditionalJumpToAnotherMethodIsACall()
	{
		ulong tick = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "Tick"))!.Value;

		await Expect("Unit", "SetHealth", c =>
		{
			c.test(edx, edx);
			c.je(tick);
			c.ret();
		},
			"""
			0() [arg0]
			  Branch Equal(arg1, 0:32) -> 2() -> 1()
			1() [arg0]
			  Return 
			2() [arg0]
			  Call<Unit::Tick()>(arg0)
			  Return 
			""");
	}

	[Test]
	public async Task AJumpToTheStartIsALoopBehindTheStart()
	{
		await Expect("Unit", "SetHealth", c =>
		{
			Label end = c.CreateLabel();
			c.test(edx, edx);
			c.je(end);
			c.dec(edx);
			c.jmp(LifterHarness.Start);
			c.Label(ref end);
			c.ret();
		},
			"""
			0() [arg0]
			  Jump  -> 1(arg1)
			1(symbol1.0:32 System.Int32) [arg0]
			  Branch Equal(symbol1.0, 0:32) -> 3() -> 2(symbol1.0)
			2(symbol2.0:32 System.Int32) [arg0]
			  Jump  -> 1((symbol2.0 + -1))
			3() [arg0]
			  Return 
			""");
	}

	/// <summary>
	/// <c>if (target != null) { return target.health; } return 0;</c>, which reads the field twice.
	/// </summary>
	[Test]
	public async Task AFieldThatIsReadAgainIsStillNotNull()
	{
		await Expect("Unit", "GetHealth", c =>
		{
			Label isNull = c.CreateLabel();
			c.cmp(__qword_ptr[rcx + 0x28], 0);
			c.je(isNull);
			c.mov(rax, __qword_ptr[rcx + 0x28]);
			c.mov(eax, __dword_ptr[rax + 0x10]);
			c.ret();
			c.Label(ref isNull);
			c.xor(eax, eax);
			c.ret();
		},
			"""
			0() [arg0]
			  Branch Equal(Load:64<Unit>(memory0.0, FieldAddress:64<Unit::target>(arg0)), 0:64) -> 2() -> 1()
			1() [Load:64<Unit>(memory1.0, FieldAddress:64<Unit::target>(arg0)), arg0]
			  Return Load:32<System.Int32>(memory1.0, FieldAddress:64<Unit::health>(Load:64<Unit>(memory1.0, FieldAddress:64<Unit::target>(arg0))))
			2() [arg0]
			  Return 0:32
			""");
	}

	/// <summary>
	/// <c>char c = Read(); if ((ushort)(c - 48) &lt;= 9) { return 1; } return c == '.' ? 2 : 0;</c>
	/// </summary>
	/// <remarks>
	/// One register holds the character and another one the difference. The second block needs only the lower half of the first one.
	/// </remarks>
	[Test]
	public async Task ANumberFromWhichAnotherOneIsMadeIsKept()
	{
		ManagedMethod read = harness.AddStaticMethod("Read", harness.Game.Model.GetManagedType(harness.Game.Scripts.CorLibTypeFactory.Char));
		harness.Binary.AddMethod(read);
		ulong address = harness.Binary.GetAddress(read)!.Value;
		LiftedMethod lifted = harness.Lift(harness.AddStaticMethod("Run", harness.Game.Int32), c =>
		{
			Label isDigit = c.CreateLabel();
			Label isOther = c.CreateLabel();
			Label isDone = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.call(address);
			c.movzx(ecx, ax);
			c.lea(eax, __[rcx - 48]);
			c.cmp(ax, 9);
			c.jbe(isDigit);
			c.cmp(cx, 46);
			c.jne(isOther);
			c.mov(eax, 2);
			c.jmp(isDone);
			c.Label(ref isDigit);
			c.mov(eax, 1);
			c.jmp(isDone);
			c.Label(ref isOther);
			c.xor(eax, eax);
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
		});

		LiftedBlock second = lifted.Blocks[1];
		using (Assert.Multiple())
		{
			await Assert.That(second.Parameters.Length).IsEqualTo(1);
			await Assert.That(second.Exit.Value).IsSameReferenceAs(harness.Terms.Not(harness.Terms.Equal(second.Parameters[0], harness.Terms.Constant(46, 16))));
			await Assert.That(lifted.Blocks[0].Exit.Edges.Single(e => e.Target == 1).Arguments.Single()).IsSameReferenceAs(lifted.Blocks[0].Effects[^1].Result);
		}
	}

	/// <summary>
	/// The machine code can look at a part of an address, and the address follows from the index. The block needs only a part of the
	/// index then, which is no reason to forget the address.
	/// </summary>
	[Test]
	public async Task APartOfANumberIsEnoughForAPartOfWhatFollowsFromIt()
	{
		ManagedMethod read = harness.AddStaticMethod("Read", harness.Game.Int32);
		harness.Binary.AddMethod(read);
		ulong address = harness.Binary.GetAddress(read)!.Value;
		LiftedMethod lifted = harness.Lift(harness.AddStaticMethod("Run", harness.Game.Int32, harness.Game.Boolean), c =>
		{
			Label isZero = c.CreateLabel();
			Label isDone = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.movzx(ebx, cl);
			c.call(address);
			c.movsxd(rcx, eax);
			c.lea(r8, __[rcx * 8 + 0x20]);
			c.xor(eax, eax);
			c.test(ebx, ebx);
			c.je(isDone);
			c.cmp(r8w, 0x40);
			c.jne(isZero);
			c.mov(eax, 2);
			c.jmp(isDone);
			c.Label(ref isZero);
			c.cmp(cl, 7);
			c.sete(al);
			c.movzx(eax, al);
			c.Label(ref isDone);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(lifted.Blocks[1].Exit.Value!.Contains(TermContents.Inexpressible)).IsFalse();
		await Assert.That(lifted.Blocks[1].Parameters.Length).IsEqualTo(1);
	}

	/// <summary>
	/// The same field holds something else after a call, so what is known about it does not go on.
	/// </summary>
	[Test]
	public async Task ACallEndsWhatIsKnownAboutAField()
	{
		ulong enlist = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "Enlist"))!.Value;
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c =>
		{
			Label isNull = c.CreateLabel();
			Label isDone = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.cmp(__qword_ptr[rcx + 0x28], 0);
			c.je(isNull);
			c.call(enlist);
			c.cmp(__dword_ptr[rbx + 0x10], 0);
			c.je(isNull);
			c.mov(rax, __qword_ptr[rbx + 0x28]);
			c.mov(eax, __dword_ptr[rax + 0x10]);
			c.jmp(isDone);
			c.Label(ref isNull);
			c.xor(eax, eax);
			c.Label(ref isDone);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(lifted.Blocks.Count(b => b.KnownNonNull.Any(t => t.Kind is TermKind.Load))).IsEqualTo(1).Because("only the block before the call knows it");
	}

	[Test]
	public async Task FlagsAreKeptFromOneBlockToTheNext()
	{
		// The second jump looks at the comparison before the first one.
		await Expect("Battle", "Smaller", c =>
		{
			Label equal = c.CreateLabel();
			Label greater = c.CreateLabel();
			c.lea(eax, __dword_ptr[rcx + 1]);
			c.cmp(eax, edx);
			c.je(equal);
			c.jg(greater);
			c.mov(eax, 1);
			c.ret();
			c.Label(ref equal);
			c.mov(eax, 2);
			c.ret();
			c.Label(ref greater);
			c.mov(eax, 3);
			c.ret();
		},
			"""
			0() []
			  Branch Equal((arg0 + -1*arg1), -1:32) -> 4() -> 1()
			1() []
			  Branch LessSigned(arg1, (arg0 + 1)) -> 3() -> 2()
			2() []
			  Return 1:32
			3() []
			  Return 3:32
			4() []
			  Return 2:32
			""");
	}

	/// <summary>
	/// <c>if (amount == 0) { amount = 7; } unit.target.health = amount;</c>, where the address of the field is computed before the branch.
	/// </summary>
	[Test]
	public async Task TheAddressOfAFieldGoesOnAsItsObject()
	{
		SampleGame game = harness.Game;
		LiftedMethod lifted = harness.Lift(harness.AddStaticMethod("Choose", null, game.Unit, game.Int32), c =>
		{
			Label isSet = c.CreateLabel();
			Label isNull = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.mov(rcx, __qword_ptr[rcx + 0x28]);
			c.test(rcx, rcx);
			c.je(isNull);
			c.add(rcx, 0x10);
			c.test(edx, edx);
			c.jne(isSet);
			c.mov(edx, 7);
			c.Label(ref isSet);
			c.mov(__dword_ptr[rcx], edx);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref isNull);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		});
		LiftedBlock last = lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Return);
		Effect store = last.Effects.Single();

		await Assert.That(store.Arguments[0]).IsSameReferenceAs(lifted.Terms.FieldAddress(last.Parameters.Single(p => p.IsReference), game.FindField("Unit", "health")));
	}

	/// <summary>
	/// The comparison of two objects of Unity has three ways with a comparison each, and one instruction for all of them.
	/// </summary>
	[Test]
	public async Task OneInstructionCanReadTheResultOfDifferentComparisons()
	{
		await Expect("Battle", "Smaller", c =>
		{
			Label other = c.CreateLabel();
			Label join = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(other);
			c.cmp(ecx, edx);
			c.jmp(join);
			c.Label(ref other);
			c.cmp(dl, 5);
			c.Label(ref join);
			c.sete(al);
			c.movzx(eax, al);
			c.ret();
		},
			"""
			0() []
			  Branch Equal(arg0, 0:32) -> 2() -> 1()
			1() []
			  Jump  -> 3(Equal(arg0, arg1))
			2() []
			  Jump  -> 3(Equal(Extract:8[0](arg1), 5:8))
			3(symbol3.0:1 System.Boolean) []
			  Return ZeroExtend:32(symbol3.0)
			""");
	}

	/// <summary>
	/// The number is only in the flags when the ways meet, and the jump looks at nothing but its sign. Parts of numbers are whole bytes.
	/// </summary>
	[Test]
	public async Task FlagsAreKeptIfOnlyAPartOfThemIsNeeded()
	{
		await Expect("Battle", "Smaller", c =>
		{
			Label other = c.CreateLabel();
			Label join = c.CreateLabel();
			Label negative = c.CreateLabel();
			c.cmp(ecx, edx);
			c.je(other);
			c.cmp(ecx, 0);
			c.jmp(join);
			c.Label(ref other);
			c.lea(eax, __dword_ptr[rdx + 7]);
			c.cmp(eax, 0);
			c.Label(ref join);
			c.mov(eax, 1);
			c.js(negative);
			c.ret();
			c.Label(ref negative);
			c.mov(eax, 2);
			c.ret();
		},
			"""
			0() []
			  Branch Equal(arg0, arg1) -> 2() -> 1()
			1() []
			  Jump  -> 3(Extract:8[24](arg0))
			2() []
			  Jump  -> 3(Extract:8[24]((arg1 + 7)))
			3(symbol3.0:8 ?) []
			  Branch Extract[7](symbol3.0) -> 5() -> 4()
			4() []
			  Return 1:32
			5() []
			  Return 2:32
			""");
	}

	[Test]
	public async Task FlagsOfDifferentWaysAreNotMixed()
	{
		// One way compares integers and the other one compares numbers with a point.
		await Assert.That(harness.FindReason("Battle", "Smaller", c =>
		{
			Label other = c.CreateLabel();
			Label join = c.CreateLabel();
			Label less = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(other);
			c.cmp(ecx, edx);
			c.jmp(join);
			c.Label(ref other);
			c.xorps(xmm0, xmm0);
			c.xorps(xmm1, xmm1);
			c.ucomiss(xmm0, xmm1);
			c.Label(ref join);
			c.jb(less);
			c.mov(eax, 1);
			c.ret();
			c.Label(ref less);
			c.mov(eax, 2);
			c.ret();
		})).IsEqualTo(StubReason.UndefinedValue);
	}

	/// <summary>
	/// The zero flag alone does not say which number is less, and one way must have compared something at all.
	/// </summary>
	[Test]
	[Arguments(false, true)]
	[Arguments(true, false)]
	public async Task OnlyTheZeroFlagIsKeptOfDifferentComparisons(bool isEquality, bool isCompared)
	{
		await Assert.That(harness.FindReason("Battle", "Smaller", c =>
		{
			Label other = c.CreateLabel();
			Label join = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(other);
			c.cmp(ecx, edx);
			c.jmp(join);
			c.Label(ref other);
			if (isCompared)
			{
				c.cmp(dl, 5);
			}
			else
			{
				c.mul(edx);
			}
			c.Label(ref join);
			if (isEquality)
			{
				c.sete(al);
			}
			else
			{
				c.setle(al);
			}
			c.movzx(eax, al);
			c.ret();
		})).IsEqualTo(StubReason.UndefinedValue);
	}

	[Test]
	public async Task RegistersAreRestoredOnEveryWayOut()
	{
		void Assemble(Assembler c, bool restores)
		{
			Label other = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(ebx, edx);
			c.call(GetHealth);
			c.test(eax, eax);
			c.je(other);
			c.mov(eax, ebx);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
			c.Label(ref other);
			c.add(rsp, 0x20);
			if (restores)
			{
				c.pop(rbx);
			}
			else
			{
				c.pop(rcx);
			}
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Expect("Battle", "Smaller", c =>
			{
				c.mov(rcx, 0);
				c.xor(ecx, ecx);
				Assemble(c, true);
			},
				"""
				0() []
				  result0.0 = Call<Unit::GetHealth()>(0:64)
				  Branch Equal(result0.0, 0:32) -> 2(result0.0) -> 1()
				1() []
				  Return arg1
				2(symbol2.0:32 System.Int32) []
				  Return symbol2.0
				""");
			await Assert.That(harness.FindReason("Battle", "Smaller", c => Assemble(c, false))).IsEqualTo(StubReason.UndefinedValue);
		}
	}

	[Test]
	public async Task AValueThatIsMissingOnOneWayIsUndefined()
	{
		void Assemble(Assembler c, bool uses)
		{
			Label skip = c.CreateLabel();
			c.test(edx, edx);
			c.je(skip);
			c.mov(eax, 5);
			c.Label(ref skip);
			if (!uses)
			{
				c.xor(eax, eax);
			}
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Battle", "Smaller", c => Assemble(c, true))).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(harness.FindReason("Battle", "Smaller", c => Assemble(c, false))).IsNull();
		}
	}

	[Test]
	public async Task OnlyTheBitsThatEveryWayDefinesAreThere()
	{
		// The upper bits of an argument of type bool are undefined, those of the constant are zero.
		void Assemble(Assembler c, bool usesAll)
		{
			Label skip = c.CreateLabel();
			c.test(rcx, rcx);
			c.je(skip);
			c.mov(edx, 1);
			c.Label(ref skip);
			if (usesAll)
			{
				c.mov(eax, edx);
			}
			else
			{
				c.movzx(eax, dl);
			}
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Battle", "Score", c => Assemble(c, true))).IsEqualTo(StubReason.UndefinedValue);
			await Expect("Battle", "Score", c => Assemble(c, false),
				"""
				0() []
				  Branch Equal(arg0, 0:64) -> 2(arg1) -> 1()
				1() [arg0]
				  Jump  -> 2(1:1)
				2(symbol2.0:1 System.Boolean) []
				  Return ZeroExtend:32(symbol2.0)
				""");
		}
	}

	[Test]
	public async Task TwoVariablesCanUseTheSamePlaceOnTheStack()
	{
		await Expect("Battle", "Smaller", c =>
		{
			Label other = c.CreateLabel();
			Label join = c.CreateLabel();
			c.sub(rsp, 0x18);
			c.test(ecx, ecx);
			c.je(other);
			c.mov(__dword_ptr[rsp], ecx);
			c.mov(__dword_ptr[rsp + 4], edx);
			c.jmp(join);
			c.Label(ref other);
			c.mov(__qword_ptr[rsp], 0x11);
			c.Label(ref join);
			c.mov(eax, __dword_ptr[rsp]);
			c.add(eax, __dword_ptr[rsp + 4]);
			c.add(rsp, 0x18);
			c.ret();
		},
			"""
			0() []
			  Branch Equal(arg0, 0:32) -> 2() -> 1()
			1() []
			  Jump  -> 3(arg0, arg1)
			2() []
			  Jump  -> 3(17:32, 0:32)
			3(symbol3.0:32 System.Int32, symbol3.1:32 System.Int32) []
			  Return (symbol3.0 + symbol3.1)
			""");
	}

	[Test]
	public async Task ALoopCanExchangeItsVariables()
	{
		await Expect("Battle", "Smaller", c =>
		{
			Label repeat = c.CreateLabel();
			c.mov(eax, 10);
			c.Label(ref repeat);
			c.mov(r8d, ecx);
			c.mov(ecx, edx);
			c.mov(edx, r8d);
			c.dec(eax);
			c.jne(repeat);
			c.mov(eax, ecx);
			c.ret();
		},
			"""
			0() []
			  Jump  -> 1(10:32, arg0, arg1)
			1(symbol1.0:32 ?, symbol1.1:32 System.Int32, symbol1.2:32 System.Int32) []
			  Branch Not(Equal(symbol1.0, 1:32)) -> 1((symbol1.0 + -1), symbol1.2, symbol1.1) -> 2(symbol1.2)
			2(symbol2.0:32 System.Int32) []
			  Return symbol2.0
			""");
	}

	[Test]
	public async Task ALoopWithTwoEntriesIsLifted()
	{
		await Assert.That(harness.FindReason("Battle", "Smaller", c =>
		{
			Label first = c.CreateLabel();
			Label second = c.CreateLabel();
			c.xor(eax, eax);
			c.test(ecx, ecx);
			c.je(second);
			c.Label(ref first);
			c.inc(eax);
			c.Label(ref second);
			c.add(eax, 2);
			c.cmp(eax, edx);
			c.jl(first);
			c.ret();
		})).IsNull();
	}

	[Test]
	public async Task MetadataMustBeLoadedOnEveryWay()
	{
		void Assemble(Assembler c, bool isLoadedBefore)
		{
			Label skip = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(ebx, ecx);
			if (isLoadedBefore)
			{
				harness.LoadMetadata(c, [harness.Game.Unit]);
			}
			c.test(bl, bl);
			c.je(skip);
			if (!isLoadedBefore)
			{
				harness.LoadMetadata(c, [harness.Game.Unit]);
				c.nop();
			}
			c.Label(ref skip);
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(harness.Game.Unit));
			c.mov(rdx, __qword_ptr[rcx + 184]);
			c.mov(__dword_ptr[rdx], 1);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Battle", "Clear", c => Assemble(c, false))).IsEqualTo(StubReason.UnresolvedMetadata);
			await Assert.That(harness.FindReason("Battle", "Clear", c => Assemble(c, true))).IsNull();
		}
	}

	[Test]
	public async Task AClassThatOneWayInitializesIsNotInitialized()
	{
		void Initialize(Assembler c)
		{
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(harness.Game.Registry));
			c.call(harness.Binary.GetHelper(HelperRole.InitializeClass));
		}

		void Assemble(Assembler c, bool both)
		{
			Label other = c.CreateLabel();
			Label join = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(ebx, ecx);
			harness.LoadMetadata(c, [harness.Game.Registry]);
			c.test(bl, bl);
			c.je(other);
			Initialize(c);
			c.jmp(join);
			c.Label(ref other);
			if (both)
			{
				Initialize(c);
			}
			c.nop();
			c.Label(ref join);
			Initialize(c);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		}

		using (Assert.Multiple())
		{
			await Expect("Battle", "Clear", c => Assemble(c, true),
				"""
				0() []
				  Branch Not(arg0) -> 2() -> 1()
				1() []
				  ClassInitialization<Registry>()
				  Jump  -> 3()
				2() []
				  ClassInitialization<Registry>()
				  Jump  -> 3()
				3() [Registry]
				  Return 
				""");
			await Expect("Battle", "Clear", c => Assemble(c, false),
				"""
				0() []
				  Branch Not(arg0) -> 2() -> 1()
				1() []
				  ClassInitialization<Registry>()
				  Jump  -> 3()
				2() []
				  Jump  -> 3()
				3() []
				  ClassInitialization<Registry>()
				  Return 
				""");
		}
	}

	[Test]
	public async Task ADivisionBehindABranchIsRefused()
	{
		await Assert.That(harness.FindReason("Battle", "Smaller", c =>
		{
			Label skip = c.CreateLabel();
			c.mov(eax, ecx);
			c.mov(r8d, edx);
			c.test(ecx, ecx);
			c.je(skip);
			c.cdq();
			c.idiv(r8d);
			c.Label(ref skip);
			c.ret();
		})).IsEqualTo(StubReason.UnprovenDivision);
	}

	[Test]
	public async Task AThrownObjectEndsABlock()
	{
		await Expect("Unit", "Attack", c =>
		{
			Label other = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rdx, rdx);
			c.jne(other);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref other);
			c.mov(rcx, rdx);
			c.xor(edx, edx);
			c.call(harness.Binary.GetHelper(HelperRole.Throw));
			c.int3();
		},
			"""
			0() [arg0]
			  Branch Not(Equal(arg1, 0:64)) -> 2() -> 1()
			1() [arg0]
			  Return 
			2() [arg0, arg1]
			  Throw arg1
			""");
	}

	/// <summary>
	/// <c>if (target != null) { target.Tick(); }</c> reads the field twice and checks it once. The fact goes on to the second block as long as
	/// nothing can have changed the field.
	/// </summary>
	[Test]
	public async Task ATestedFieldIsStillNotNullInTheNextBlock()
	{
		await Expect("Unit", "SetHealth", c => TickTarget(c, false),
			"""
			0() [arg0]
			  Branch Equal(Load:64<Unit>(memory0.0, FieldAddress:64<Unit::target>(arg0)), 0:64) -> 2() -> 1()
			1() [Load:64<Unit>(memory1.0, FieldAddress:64<Unit::target>(arg0)), arg0]
			  Call<Unit::Tick()>(Load:64<Unit>(memory1.0, FieldAddress:64<Unit::target>(arg0)))
			  Jump  -> 2()
			2() [arg0]
			  Return 
			""");
		await Expect("Unit", "SetHealth", c => TickTarget(c, true),
			"""
			0() [arg0]
			  Store<Unit>(FieldAddress:64<Unit::target>(arg0), 0:64)
			  Branch Equal(Load:64<Unit>(memory0.0, FieldAddress:64<Unit::target>(arg0)), 0:64) -> 2() -> 1()
			1() [arg0]
			  Call<Unit::Tick()>(Load:64<Unit>(memory1.0, FieldAddress:64<Unit::target>(arg0)))
			  Jump  -> 2()
			2() [arg0]
			  Return 
			""");
	}

	private void TickTarget(Assembler c, bool isChanged)
	{
		ulong tick = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "Tick"))!.Value;
		Label end = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.mov(rax, __qword_ptr[rcx + SampleMethods.TargetOffset]);
		if (isChanged)
		{
			c.mov(__qword_ptr[rcx + SampleMethods.TargetOffset], 0);
		}
		c.test(rax, rax);
		c.je(end);
		c.mov(rcx, __qword_ptr[rcx + SampleMethods.TargetOffset]);
		c.call(tick);
		c.Label(ref end);
		c.add(rsp, 0x28);
		c.ret();
	}

	/// <summary>
	/// <c>Unit unit = Spawn(); if (unit != null &amp;&amp; unit.target != null) { unit.target.Tick(); }</c>, where the object is a parameter of the block.
	/// </summary>
	[Test]
	public async Task AFactAboutAFieldOfAParameterGoesOn()
	{
		ulong spawn = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "Spawn"))!.Value;
		ulong tick = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "Tick"))!.Value;

		await Expect("Unit", "SetHealth", c =>
		{
			Label end = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.call(spawn);
			c.test(rax, rax);
			c.je(end);
			c.cmp(__qword_ptr[rax + SampleMethods.TargetOffset], 0);
			c.je(end);
			c.mov(rcx, __qword_ptr[rax + SampleMethods.TargetOffset]);
			c.call(tick);
			c.Label(ref end);
			c.add(rsp, 0x28);
			c.ret();
		},
			"""
			0() [arg0]
			  result0.0 = Call<Unit::Spawn()>(arg0)
			  Branch Equal(result0.0, 0:64) -> 3() -> 1(result0.0)
			1(symbol1.0:64 Unit) [arg0, symbol1.0]
			  Branch Equal(Load:64<Unit>(memory1.0, FieldAddress:64<Unit::target>(symbol1.0)), 0:64) -> 3() -> 2(symbol1.0)
			2(symbol2.0:64 Unit) [Load:64<Unit>(memory2.0, FieldAddress:64<Unit::target>(symbol2.0)), arg0, symbol2.0]
			  Call<Unit::Tick()>(Load:64<Unit>(memory2.0, FieldAddress:64<Unit::target>(symbol2.0)))
			  Jump  -> 3()
			3() [arg0]
			  Return 
			""");
	}

	private async Task Expect(string type, string method, Action<Assembler> assemble, string expected)
	{
		string actual = LiftedMethodText.Create(harness.Lift(type, method, assemble));

		await Assert.That(actual).IsEqualTo(expected.ReplaceLineEndings("\n"));
	}
}
