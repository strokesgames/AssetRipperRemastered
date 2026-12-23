using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// How places on the stack become variables when their address is passed.
/// </summary>
internal class FrameVariableTests
{
	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly ulong addToAddress;
	private readonly ulong getXAddress;

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	private Term Self => Terms.Argument(0, Game.Unit);

	private Term Number => Terms.VariableAddress(0, Game.Int32);

	private ManagedMethod AddTo => Game.FindMethod("Unit", "AddTo");

	private ManagedMethod GetX => Game.FindMethod("Point", "GetX");

	public FrameVariableTests()
	{
		// The code there belongs to other methods, but only its extent matters.
		addToAddress = harness.Binary.GetAddress(Game.FindMethod("Unit", "SetHealth"))!.Value;
		getXAddress = harness.Binary.GetAddress(Game.FindMethod("Unit", "GetHealth"))!.Value;
		FixedMethods methods = new();
		methods.Add(addToAddress, AddTo);
		methods.Add(getXAddress, GetX);
		harness.Services = harness.Services with { Methods = methods, Resolver = new OnlyOwnerResolver(methods, harness.Services.Convention) };
	}

	/// <summary><c>int number = 5; AddTo(ref number); return number;</c></summary>
	[Test]
	public async Task AVariableIsStoredPassedAndRead()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(__dword_ptr[rsp + 0x30], 5);
			PassAddress(c, 0x30);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
		});
		EffectRecorder expected = new(Terms, 0, [Self], []);
		expected.Store(0, Number, Game.Int32, Terms.Int32(5));
		expected.Call(0, AddTo, [Self, Number]);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Variables.SequenceEqual([new FrameVariable(0, Game.Int32)])).IsTrue();
			await AreSame(lifted, expected);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(expected.Load(Number, Game.Int32));
		}
	}

	[Test]
	public async Task AVariableNeedsAValueUnlessItGetsOne()
	{
		StubReason? before = FindReason();
		AddTo.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "total", ParameterAttributes.Out));
		StubReason? after = FindReason();
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(__dword_ptr[rsp + 0x30], 0);
			PassAddress(c, 0x30);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
		});

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(after).IsNull();
			await Assert.That(lifted.Blocks[0].Effects.Length).IsEqualTo(1).Because("the value in front of an out argument is lost");
		}

		StubReason? FindReason()
		{
			return FindRefusal(c =>
			{
				PassAddress(c, 0x30);
				c.mov(eax, __dword_ptr[rsp + 0x30]);
			});
		}
	}

	/// <summary>
	/// The linker gives the first field of a structure and a number the same method. Which one it is shows what the caller has on the stack.
	/// </summary>
	[Test]
	public async Task AMethodThatNeedsMoreThanThePlaceHoldsIsNotTheCallee()
	{
		const int Place = 0x30;
		MethodDefinition read = new("Read", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(Game.Int32.Signature, [Game.Int32.Signature.MakeByReferenceType()]));
		Game.Registry.Definition!.Methods.Add(read);
		ManagedMethod ofNumbers = Game.Model.GetManagedMethod(read);
		FixedMethods methods = new();
		methods.Add(getXAddress, GetX, ofNumbers);
		harness.Services = harness.Services with { Methods = methods, Resolver = new CalleeResolver(Game.Model, methods, harness.Services.Convention, new AccessRules(Game.Model)) };

		Effect Call(bool isComplete)
		{
			return Lift(c =>
			{
				c.mov(__dword_ptr[rsp + Place], 5);
				if (isComplete)
				{
					c.mov(__dword_ptr[rsp + Place + 4], 6);
				}
				c.lea(rcx, __[rsp + Place]);
				c.call(getXAddress);
			}).Blocks[0].Effects[^1];
		}

		using (Assert.Multiple())
		{
			await Assert.That(Call(false).Method).IsSameReferenceAs(ofNumbers).Because("the second number of the structure has no value");
			await Assert.That(Call(true).Method).IsSameReferenceAs(GetX).Because("both are possible, and it comes first");
		}
	}

	[Test]
	public async Task LaterStoresGoToTheVariable()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(__dword_ptr[rsp + 0x30], 5);
			PassAddress(c, 0x30);
			c.mov(__dword_ptr[rsp + 0x30], 7);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
			c.mov(ecx, eax);
		});
		Effect last = lifted.Blocks[0].Effects[^1];

		using (Assert.Multiple())
		{
			await Assert.That(last.Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(last.Arguments.SequenceEqual([Number, Terms.Int32(7)])).IsTrue();
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.Int32(7));
		}
	}

	/// <summary><c>Point point; point.X = 1; point.Y = 2; return point.GetX();</c></summary>
	[Test]
	public async Task AStructureIsAVariableForItsMethods()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(rax, 0x200000001);
			c.mov(__qword_ptr[rsp + 0x30], rax);
			c.lea(rcx, __[rsp + 0x30]);
			c.call(getXAddress);
		});
		Term point = Terms.VariableAddress(0, Game.Point);
		EffectRecorder expected = new(Terms, 0, [Self], []);
		expected.Store(0, Terms.FieldAddress(point, Game.FindField("Point", "X")), Game.Int32, Terms.Int32(1));
		expected.Store(0, Terms.FieldAddress(point, Game.FindField("Point", "Y")), Game.Int32, Terms.Int32(2));
		expected.Call(0, GetX, [point]);

		await AreSame(lifted, expected);
	}

	[Test]
	public async Task AFieldOfAVariableIsPassed()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(rax, 0x200000001);
			c.mov(__qword_ptr[rsp + 0x30], rax);
			c.mov(__qword_ptr[rsp + 0x40], rcx);
			c.lea(rcx, __[rsp + 0x30]);
			c.call(getXAddress);
			c.mov(rcx, __qword_ptr[rsp + 0x40]);
			PassAddress(c, 0x34);
			c.mov(eax, 1);
		});

		await Assert.That(lifted.Blocks[0].Effects[^1].Arguments[1]).IsSameReferenceAs(Terms.FieldAddress(Terms.VariableAddress(0, Game.Point), Game.FindField("Point", "Y")));
	}

	/// <summary>
	/// The number lies where the structure begins, so the structure takes over what is there.
	/// </summary>
	[Test]
	public async Task TwoVariablesCanShareAPlace()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(__dword_ptr[rsp + 0x30], 5);
			PassAddress(c, 0x30);
			c.mov(__dword_ptr[rsp + 0x34], 6);
			c.lea(rcx, __[rsp + 0x30]);
			c.call(getXAddress);
		});
		Term point = Terms.VariableAddress(1, Game.Point);
		EffectRecorder expected = new(Terms, 0, [Self], []);
		expected.Store(0, Number, Game.Int32, Terms.Int32(5));
		expected.Call(0, AddTo, [Self, Number]);
		expected.Store(0, Terms.FieldAddress(point, Game.FindField("Point", "X")), Game.Int32, expected.Load(Number, Game.Int32));
		expected.Store(0, Terms.FieldAddress(point, Game.FindField("Point", "Y")), Game.Int32, Terms.Int32(6));
		expected.Call(0, GetX, [point]);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Variables.Length).IsEqualTo(2);
			await AreSame(lifted, expected);
		}
	}

	/// <summary>
	/// The object takes the place of the number, which is not needed any more, and is read back later.
	/// </summary>
	[Test]
	public async Task APlaceCanBeUsedForSomethingElseLater()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(__dword_ptr[rsp + 0x30], 5);
			c.mov(rbx, rcx);
			PassAddress(c, 0x30);
			c.mov(__qword_ptr[rsp + 0x30], rbx);
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			c.mov(__dword_ptr[rsp + 0x34], 7);
			PassAddress(c, 0x34);
			c.mov(eax, __dword_ptr[rsp + 0x34]);
		}, rbx);
		Term second = Terms.VariableAddress(1, Game.Int32);
		EffectRecorder expected = new(Terms, 0, [Self], []);
		expected.Store(0, Number, Game.Int32, Terms.Int32(5));
		expected.Call(0, AddTo, [Self, Number]);
		expected.Store(0, second, Game.Int32, Terms.Int32(7));
		expected.Call(0, AddTo, [Self, second]);

		using (Assert.Multiple())
		{
			await AreSame(lifted, expected);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(expected.Load(second, Game.Int32));
		}
	}

	[Test]
	public async Task AnUnchangedVariableIsNotStoredAgain()
	{
		LiftedMethod lifted = Lift(c =>
		{
			c.mov(__dword_ptr[rsp + 0x30], 5);
			c.mov(rbx, rcx);
			PassAddress(c, 0x30);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
			c.mov(__qword_ptr[rsp + 0x30], rbx);
			c.mov(rcx, rbx);
			c.mov(__dword_ptr[rsp + 0x30], eax);
			PassAddress(c, 0x30);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
		}, rbx);

		await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.Call, EffectKind.Call])).IsTrue();
	}

	[Test]
	public async Task APlaceThatIsReadInAnotherWayIsRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindRefusal(c =>
			{
				c.lea(rax, __[rsp + 0x30]);
				c.mov(__qword_ptr[rcx + 0x20], rax);
				c.mov(eax, 1);
			})).IsEqualTo(StubReason.StackAddressEscapes);
			await Assert.That(FindRefusal(c =>
			{
				c.lea(rax, __[rsp + 0x30]);
			})).IsEqualTo(StubReason.StackAddressEscapes);
		}
	}

	/// <summary>
	/// A method with many parameters could be meant, whose <c>MethodInfo</c> would be where the variable is. That is no reason to give up.
	/// </summary>
	[Test]
	public async Task AVariableIsNoArgumentOfACallee()
	{
		NativeState state = new(Terms, new StackFrame(0x40));
		EffectRecorder recorder = new(Terms, 0, [], []);
		ManagedMemory memory = new(harness.Services, Terms, recorder, new FrameVariables(Terms), []);
		state.Frame.Store(-0x18, Terms.Int32(5));
		memory.GetVariableAddress(state, 0, -0x18, Game.Int32, false);
		CallArguments arguments = new(Terms, state, memory, -0x40);
		MethodPlacement placement = new([new ArgumentPlacement(Game.Int32, [new PlacedPiece(NativeLocation.OnStack(0x28), 0, 4)], false)], NativeLocation.OnStack(0x28), [], null, false);

		using (Assert.Multiple())
		{
			await Assert.That(arguments.ReadMethodInfo(placement).Contains(TermContents.Undefined)).IsTrue();
			await Assert.That(arguments.Read(placement)!.Value[0]).IsSameReferenceAs(Terms.Int32(5));
		}
	}

	/// <summary><c>int number = 5; AddTo(ref number); if (number == 7) { number = 9; } return number;</c></summary>
	[Test]
	public async Task AVariableGoesOnInTheNextBlocks()
	{
		await Expect(c =>
		{
			Label end = c.CreateLabel();
			c.mov(__dword_ptr[rsp + 0x30], 5);
			PassAddress(c, 0x30);
			c.cmp(__dword_ptr[rsp + 0x30], 7);
			c.jne(end);
			c.mov(__dword_ptr[rsp + 0x30], 9);
			c.Label(ref end);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
		},
			"""
			0() [arg0]
			  Store<System.Int32>(VariableAddress:64<System.Int32>[0], 5:32)
			  Call<Unit::AddTo(System.Int32&)>(arg0, VariableAddress:64<System.Int32>[0])
			  Branch Not(Equal(Load:32<System.Int32>(memory0.1, VariableAddress:64<System.Int32>[0]), 7:32)) -> 2() -> 1()
			1() [arg0]
			  Store<System.Int32>(VariableAddress:64<System.Int32>[0], 9:32)
			  Jump  -> 2()
			2() [arg0]
			  Return Load:32<System.Int32>(memory2.0, VariableAddress:64<System.Int32>[0])
			""");
	}

	/// <summary><c>int result = 5; if (health != 0) { int number = 5; AddTo(ref number); result = number; } return result;</c></summary>
	[Test]
	public async Task AVariableOfOneWayBecomesAnOrdinaryValue()
	{
		await Expect(c =>
		{
			Label end = c.CreateLabel();
			c.mov(__dword_ptr[rsp + 0x30], 5);
			c.cmp(__dword_ptr[rcx + 0x10], 0);
			c.je(end);
			PassAddress(c, 0x30);
			c.Label(ref end);
			c.mov(eax, __dword_ptr[rsp + 0x30]);
		},
			"""
			0() [arg0]
			  Branch Equal(Load:32<System.Int32>(memory0.0, FieldAddress:64<Unit::health>(arg0)), 0:32) -> 2(5:32) -> 1()
			1() [arg0]
			  Store<System.Int32>(VariableAddress:64<System.Int32>[0], 5:32)
			  Call<Unit::AddTo(System.Int32&)>(arg0, VariableAddress:64<System.Int32>[0])
			  Jump  -> 2(Load:32<System.Int32>(memory1.1, VariableAddress:64<System.Int32>[0]))
			2(symbol2.0:32 System.Int32) [arg0]
			  Return symbol2.0
			""");
	}

	/// <summary><c>int number = 5; do { AddTo(ref number); } while (number != 0); return 1;</c></summary>
	[Test]
	public async Task AVariableCanBeUsedInALoop()
	{
		await Expect(c =>
		{
			Label start = c.CreateLabel();
			c.mov(__qword_ptr[rsp + 0x38], rcx);
			c.mov(__dword_ptr[rsp + 0x30], 5);
			c.Label(ref start);
			c.mov(rcx, __qword_ptr[rsp + 0x38]);
			PassAddress(c, 0x30);
			c.cmp(__dword_ptr[rsp + 0x30], 0);
			c.jne(start);
			c.mov(eax, 1);
		},
			"""
			0() [arg0]
			  Jump  -> 1(5:32)
			1(symbol1.0:32 System.Int32) [arg0]
			  Store<System.Int32>(VariableAddress:64<System.Int32>[0], symbol1.0)
			  Call<Unit::AddTo(System.Int32&)>(arg0, VariableAddress:64<System.Int32>[0])
			  Branch Not(Equal(Load:32<System.Int32>(memory1.1, VariableAddress:64<System.Int32>[0]), 0:32)) -> 1(Load:32<System.Int32>(memory1.1, VariableAddress:64<System.Int32>[0])) -> 2()
			2() [arg0]
			  Return 1:32
			""");
	}

	/// <summary>
	/// What <c>Find(ref number)</c> returns can still lead to the number, so nothing else may use its place.
	/// </summary>
	[Test]
	public async Task APlaceIsNotUsedAgainWhileSomethingLeadsToIt()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		MethodDefinition definition = new("Find", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(reference.Signature, [reference.Signature]));
		Game.Unit.Definition!.Methods.Add(definition);
		ulong find = harness.Binary.GetAddress(Game.FindMethod("Unit", "Attack"))!.Value;
		FixedMethods methods = new();
		methods.Add(find, Game.Model.GetManagedMethod(definition));
		methods.Add(addToAddress, AddTo);
		harness.Services = harness.Services with { Methods = methods, Resolver = new OnlyOwnerResolver(methods, harness.Services.Convention) };

		using (Assert.Multiple())
		{
			await Assert.That(FindRefusal(c => Use(c, false, false))).IsNull();
			await Assert.That(FindRefusal(c => Use(c, true, false))).IsEqualTo(StubReason.StackAddressEscapes);
			await Assert.That(FindRefusal(c => Use(c, false, true))).IsEqualTo(StubReason.StackAddressEscapes);
		}

		void Use(Assembler c, bool isStoredOver, bool isInOneWay)
		{
			Label end = c.CreateLabel();
			c.mov(__qword_ptr[rsp + 0x38], rcx);
			c.mov(__dword_ptr[rsp + 0x30], 5);
			if (isInOneWay)
			{
				c.cmp(__dword_ptr[rcx + 0x10], 0);
				c.je(end);
			}
			c.lea(rdx, __[rsp + 0x30]);
			c.call(find);
			if (isStoredOver)
			{
				c.mov(rcx, __qword_ptr[rsp + 0x38]);
				c.mov(__qword_ptr[rsp + 0x30], rcx);
			}
			c.mov(__dword_ptr[rax], 6);
			c.Label(ref end);
			c.mov(eax, 1);
		}
	}

	private async Task Expect(Action<Assembler> assemble, string expected)
	{
		await Assert.That(LiftedMethodText.Create(Lift(assemble))).IsEqualTo(expected.ReplaceLineEndings("\n"));
	}

	private void PassAddress(Assembler assembler, int offset)
	{
		assembler.lea(rdx, __[rsp + offset]);
		assembler.call(addToAddress);
	}

	private LiftedMethod Lift(Action<Assembler> assemble)
	{
		return harness.Lift("Unit", "GetHealth", c =>
		{
			c.sub(rsp, 0x48);
			assemble(c);
			c.add(rsp, 0x48);
			c.ret();
		});
	}

	/// <summary>
	/// Lifts code that uses a register which belongs to the caller.
	/// </summary>
	private LiftedMethod Lift(Action<Assembler> assemble, AssemblerRegister64 saved)
	{
		return harness.Lift("Unit", "GetHealth", c =>
		{
			c.push(saved);
			c.sub(rsp, 0x40);
			assemble(c);
			c.add(rsp, 0x40);
			c.pop(saved);
			c.ret();
		});
	}

	private StubReason? FindRefusal(Action<Assembler> assemble)
	{
		try
		{
			Lift(assemble);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	private static async Task AreSame(LiftedMethod lifted, EffectRecorder expected)
	{
		Effect[] actual = [.. lifted.Blocks[0].Effects];
		await Assert.That(actual.Length).IsEqualTo(expected.Effects.Count);
		for (int i = 0; i < actual.Length && i < expected.Effects.Count; i++)
		{
			await Assert.That(actual[i].IsSameAs(expected.Effects[i])).IsTrue().Because($"effect {i} is {actual[i]} instead of {expected.Effects[i]}");
		}
	}

	private sealed class OnlyOwnerResolver(FixedMethods methods, ICallingConvention convention) : ICalleeResolver
	{
		public CalleeResolution Resolve(CallSite site)
		{
			ManagedMethod method = methods.GetOwners(site.Target).Single();
			return new CalleeResolution(method, site.Arguments.Read(convention.GetPlacement(method))!.Value, CalleeEvidence.SoleOwner);
		}
	}

	/// <summary>
	/// If the end of a block is followed again, the variables that only the first attempt has found do not keep their numbers.
	/// </summary>
	[Test]
	public async Task VariablesOfAPartThatIsFollowedAgainAreForgotten()
	{
		FrameVariables variables = new(Terms);
		StackVariable first = new(-8, 4, Game.Int32);
		StackVariable second = new(-16, 4, Game.Int32);
		StackVariable third = new(-24, 4, Game.Single);
		Term address = variables.GetAddress(first);
		int count = variables.Count;
		variables.GetAddress(second);
		variables.GetAddress(third);
		variables.RestartAt(count);

		using (Assert.Multiple())
		{
			await Assert.That(variables.Count).IsEqualTo(1);
			await Assert.That(variables.GetAddress(first)).IsSameReferenceAs(address);
			await Assert.That(variables.GetAddress(third)).IsSameReferenceAs(Terms.VariableAddress(1, Game.Single));
			await Assert.That(variables.GetAddress(second)).IsSameReferenceAs(Terms.VariableAddress(2, Game.Int32));
			await Assert.That(variables.All.Length).IsEqualTo(3);
		}
	}
}
