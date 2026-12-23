using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Structures as arguments, return values and in memory, with the calling conventions of both platforms.
/// </summary>
internal class StructureLiftingTests
{
	private readonly LifterHarness windows = Create(NativePlatform.Windows);
	private readonly LifterHarness systemV = Create(NativePlatform.SystemV);

	[Test]
	public async Task ASmallStructureIsPassedInARegister()
	{
		// position = point
		LiftedMethod lifted = windows.Lift("Unit", "MoveTo", c =>
		{
			c.mov(__qword_ptr[rcx + 0x30], rdx);
			c.ret();
		});

		await Assert.That(Describe(lifted)).IsEqualTo("X=Member:32<System.Int32>[0](arg1) Y=Member:32<System.Int32>[1](arg1)");
	}

	/// <summary>
	/// <c>spot.place = position; while (spot.place.X &lt; 5) { spot.place.X++; } SetHealth(spot.place.Y);</c>, where the place is copied at once and
	/// changed in parts. The copy of the argument is far away from the rest of the stack.
	/// </summary>
	[Test]
	public async Task APartOfALargeArgumentCanChangeInALoop()
	{
		LiftedMethod lifted = windows.Lift("Unit", "Turn", c =>
		{
			Label start = c.CreateLabel();
			Label end = c.CreateLabel();
			c.push(rbx);
			c.mov(rax, __qword_ptr[rcx + 0x30]);
			c.mov(__qword_ptr[rdx], rax);
			c.Label(ref start);
			c.cmp(__dword_ptr[rdx], 5);
			c.jge(end);
			c.inc(__dword_ptr[rdx]);
			c.jmp(start);
			c.Label(ref end);
			c.mov(eax, __dword_ptr[rdx + 4]);
			c.mov(__dword_ptr[rcx + 0x10], eax);
			c.pop(rbx);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.SelectMany(b => b.Effects).Count(e => e.Kind is EffectKind.Store)).IsEqualTo(1);
			await Assert.That(lifted.Blocks.Any(b => b.Exit.Edges.Any(e => e.Target <= b.Index))).IsTrue();
		}
	}

	[Test]
	public async Task ASmallStructureIsReturnedInARegister()
	{
		LiftedMethod lifted = windows.Lift("Unit", "Locate", c =>
		{
			c.mov(rax, __qword_ptr[rcx + 0x30]);
			c.ret();
		});
		Term value = lifted.Blocks[0].Exit.Value!;

		using (Assert.Multiple())
		{
			await Assert.That(value.Kind).IsEqualTo(TermKind.Aggregate);
			await Assert.That(value.Type).IsSameReferenceAs(windows.Game.Point);
			await Assert.That(value.Arguments[1]).IsSameReferenceAs(LoadPosition(windows, "Y"));
		}
	}

	/// <summary>
	/// The caller passes the address of a copy on Windows and the copy itself on the stack on Linux.
	/// </summary>
	[Test]
	public async Task ALargeStructureIsACopy()
	{
		// position = spot.place; speed = spot.angle
		LiftedMethod onWindows = windows.Lift("Unit", "Turn", c =>
		{
			c.mov(rax, __qword_ptr[rdx]);
			c.mov(__qword_ptr[rcx + 0x30], rax);
			c.movss(xmm0, __dword_ptr[rdx + 8]);
			c.movss(__dword_ptr[rcx + 0x18], xmm0);
			c.ret();
		});
		LiftedMethod onLinux = systemV.Lift("Unit", "Turn", c =>
		{
			c.mov(rax, __qword_ptr[rsp + 8]);
			c.mov(__qword_ptr[rdi + 0x30], rax);
			c.movss(xmm0, __dword_ptr[rsp + 0x10]);
			c.movss(__dword_ptr[rdi + 0x18], xmm0);
			c.ret();
		});
		string expected = "X=Member:32<System.Int32>[0](arg1) Y=Member:32<System.Int32>[1](arg1) speed=Member:32<System.Single>[2](arg1)";

		using (Assert.Multiple())
		{
			await Assert.That(Describe(onWindows)).IsEqualTo(expected);
			await Assert.That(Describe(onLinux)).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task ALargeStructureIsReturnedThroughAnAddress()
	{
		// return new Spot { place = unit.position, angle = 1f, owner = unit }
		LiftedMethod lifted = windows.Lift("Unit", "GetSpot", c =>
		{
			Label isNull = c.CreateLabel();
			c.test(rdx, rdx);
			c.je(isNull);
			c.mov(rax, __qword_ptr[rdx + 0x30]);
			c.mov(__qword_ptr[rcx], rax);
			c.mov(rax, rcx);
			c.mov(__dword_ptr[rcx + 8], 0x3F800000);
			c.mov(__qword_ptr[rcx + 0x10], rdx);
			c.ret();
			c.Label(ref isNull);
			c.call(windows.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		});
		Term value = lifted.Blocks[0].Exit.Value!;

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.NullCheck).Because("filling the return value is no effect");
			await Assert.That(value.Type).IsSameReferenceAs(windows.Game.FindType("Spot"));
			await Assert.That(value.Arguments[2]).IsSameReferenceAs(windows.Terms.Constant(0x3F800000, 32));
			await Assert.That(value.Arguments[3]).IsSameReferenceAs(windows.Terms.Argument(0, windows.Game.Unit));
		}
	}

	[Test]
	public async Task AStructureThatIsNotFilledIsRefused()
	{
		StubReason? partly = windows.FindReason("Unit", "GetSpot", c =>
		{
			c.mov(rax, rcx);
			c.mov(__dword_ptr[rcx + 8], 0x3F800000);
			c.ret();
		});
		StubReason? half = windows.FindReason("Unit", "Locate", c =>
		{
			c.mov(al, 5);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(partly).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(half).IsEqualTo(StubReason.UndefinedValue);
		}
	}

	[Test]
	public async Task ACallTakesAndReturnsStructures()
	{
		AddMethods("Turn", "GetSpot");
		// Turn(GetSpot(this))
		LiftedMethod lifted = windows.Lift("Unit", "Enlist", c =>
		{
			c.push(rbx);
			c.sub(rsp, 0x60);
			c.mov(rbx, rcx);
			c.mov(rdx, rcx);
			c.lea(rcx, __[rsp + 0x20]);
			c.call(GetAddress("GetSpot"));
			c.movups(xmm0, __xmmword_ptr[rax]);
			c.mov(rax, __qword_ptr[rax + 0x10]);
			c.movups(__xmmword_ptr[rsp + 0x40], xmm0);
			c.mov(__qword_ptr[rsp + 0x50], rax);
			c.lea(rdx, __[rsp + 0x40]);
			c.mov(rcx, rbx);
			c.call(GetAddress("Turn"));
			c.add(rsp, 0x60);
			c.pop(rbx);
			c.ret();
		});
		Effect[] effects = [.. lifted.Blocks[0].Effects];

		using (Assert.Multiple())
		{
			await Assert.That(effects.Length).IsEqualTo(2);
			await Assert.That(effects[1].Arguments[1]).IsSameReferenceAs(effects[0].Result!).Because("the copy is the same structure");
		}
	}

	/// <summary>
	/// A callee can change the copy that it gets, so nobody may read it afterwards.
	/// </summary>
	[Test]
	public async Task ACopyBelongsToTheCallee()
	{
		AddMethods("Turn");
		StubReason? reason = windows.FindReason("Unit", "Turn", c =>
		{
			c.push(rbx);
			c.push(rdi);
			c.sub(rsp, 0x28);
			c.mov(rbx, rcx);
			c.mov(rdi, rdx);
			c.call(GetAddress("Turn"));
			c.mov(rax, __qword_ptr[rdi]);
			c.mov(__qword_ptr[rbx + 0x30], rax);
			c.add(rsp, 0x28);
			c.pop(rdi);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(reason).IsEqualTo(StubReason.UndefinedValue);
	}

	/// <summary>
	/// The memory that the caller lends for the argument and the return value is still there behind a branch, and each field of the
	/// return value is a value of its own where the ways meet.
	/// </summary>
	[Test]
	public async Task StructuresAreKeptFromOneBlockToTheNext()
	{
		// return unit == null ? new Spot() : new Spot { place = unit.position, angle = 1f, owner = unit }
		string returned = LiftedMethodText.Create(windows.Lift("Unit", "GetSpot", c =>
		{
			Label isNull = c.CreateLabel();
			Label end = c.CreateLabel();
			c.test(rdx, rdx);
			c.je(isNull);
			c.mov(rax, __qword_ptr[rdx + 0x30]);
			c.mov(__qword_ptr[rcx], rax);
			c.mov(__dword_ptr[rcx + 8], 0x3F800000);
			c.jmp(end);
			c.Label(ref isNull);
			c.xor(eax, eax);
			c.mov(__qword_ptr[rcx], rax);
			c.mov(__dword_ptr[rcx + 8], eax);
			c.Label(ref end);
			c.mov(__qword_ptr[rcx + 0x10], rdx);
			c.mov(rax, rcx);
			c.ret();
		}));
		// if (spot.place.X != 5) { position.X = spot.place.Y; }
		string passed = LiftedMethodText.Create(windows.Lift("Unit", "Turn", c =>
		{
			Label skip = c.CreateLabel();
			c.cmp(__dword_ptr[rdx], 5);
			c.je(skip);
			c.mov(eax, __dword_ptr[rdx + 4]);
			c.mov(__dword_ptr[rcx + 0x30], eax);
			c.Label(ref skip);
			c.ret();
		}));

		using (Assert.Multiple())
		{
			await Assert.That(returned).IsEqualTo("""
				0() []
				  Branch Equal(arg0, 0:64) -> 2() -> 1()
				1() [arg0]
				  Jump  -> 3(Load:32<System.Int32>(memory1.0, FieldAddress:64<Point::X>(FieldAddress:64<Unit::position>(arg0))), Load:32<System.Int32>(memory1.0, FieldAddress:64<Point::Y>(FieldAddress:64<Unit::position>(arg0))), 0x3f800000:32)
				2() []
				  Jump  -> 3(0:32, 0:32, 0:32)
				3(symbol3.0:32 System.Int32, symbol3.1:32 System.Int32, symbol3.2:32 ?) []
				  Return Aggregate<Spot>(symbol3.0, symbol3.1, symbol3.2, arg0)
				""".ReplaceLineEndings("\n"));
			await Assert.That(passed).IsEqualTo("""
				0() [arg0]
				  Branch Equal(Member:32<System.Int32>[0](arg1), 5:32) -> 2() -> 1()
				1() [arg0]
				  Store<System.Int32>(FieldAddress:64<Point::X>(FieldAddress:64<Unit::position>(arg0)), Member:32<System.Int32>[1](arg1))
				  Jump  -> 2()
				2() [arg0]
				  Return 
				""".ReplaceLineEndings("\n"));
		}
	}

	[Test]
	public async Task AReturnValueInTheMiddleOfAnObjectIsRefused()
	{
		AddMethods("GetSpot");
		StubReason? reason = windows.FindReason("Unit", "Enlist", c =>
		{
			c.sub(rsp, 0x28);
			c.mov(rdx, rcx);
			c.add(rcx, 0x30);
			c.call(GetAddress("GetSpot"));
			c.add(rsp, 0x28);
			c.ret();
		});

		await Assert.That(reason).IsEqualTo(StubReason.StructValue).Because("the callee could see the half filled field");
	}

	private static string Describe(LiftedMethod lifted)
	{
		return string.Join(" ", lifted.Blocks[0].Effects.Select(e => $"{((ManagedField)e.Arguments[0].Tag!).Name}={e.Arguments[1]}"));
	}

	private static Term LoadPosition(LifterHarness harness, string field)
	{
		TermFactory terms = harness.Terms;
		Term position = terms.FieldAddress(terms.Argument(0, harness.Game.Unit), harness.Game.FindField("Unit", "position"));
		return terms.Load(terms.Memory(0, 0), terms.FieldAddress(position, harness.Game.FindField("Point", field)), harness.Game.Int32);
	}

	private void AddMethods(params string[] names)
	{
		foreach (string name in names)
		{
			windows.Binary.AddMethod(windows.Game.FindMethod("Unit", name));
		}
	}

	private ulong GetAddress(string name)
	{
		return windows.Binary.GetAddress(windows.Game.FindMethod("Unit", name))!.Value;
	}

	private static LifterHarness Create(NativePlatform platform)
	{
		LifterHarness harness = new(platform);
		SampleTypeLayout layout = new(harness.Game.Model);
		harness.UseConvention(platform is NativePlatform.Windows
			? new WindowsCallingConvention(layout, _ => false)
			: new SystemVCallingConvention(harness.Game.Model, layout, _ => false));
		return harness;
	}
}
