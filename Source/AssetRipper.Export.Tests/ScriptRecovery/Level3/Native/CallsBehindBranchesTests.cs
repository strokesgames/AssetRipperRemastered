using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// What a block knows about the objects of earlier blocks when it calls something.
/// </summary>
internal class CallsBehindBranchesTests
{
	private const int Entry = 312 + (SampleBinary.TickSlot * 16);

	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private ManagedType Unit => harness.Game.Unit;

	[Test]
	public async Task TheClassOfAnObjectCanBeReadBeforeABranch()
	{
		// if (value != 0) { Tick(); }
		string lifted = LiftedMethodText.Create(harness.Lift("Unit", "SetHealth", c =>
		{
			Label end = c.CreateLabel();
			c.mov(rax, __qword_ptr[rcx]);
			c.test(edx, edx);
			c.je(end);
			c.mov(rdx, __qword_ptr[rax + Entry + 8]);
			c.jmp(__qword_ptr[rax + Entry]);
			c.Label(ref end);
			c.ret();
		}));

		await Assert.That(lifted).IsEqualTo("""
			0() [arg0]
			  Branch Equal(arg1, 0:32) -> 2() -> 1()
			1() [arg0]
			  VirtualCall<Unit::Tick()>(arg0)
			  Return 
			2() [arg0]
			  Return 
			""".ReplaceLineEndings("\n"));
	}

	[Test]
	public async Task AVirtualCallCanBeTheLastInstructionBeforeTheWaysMeet()
	{
		// if (value != 0) { Tick(); } return;
		string lifted = LiftedMethodText.Create(harness.Lift("Unit", "SetHealth", c =>
		{
			Label end = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(edx, edx);
			c.je(end);
			c.mov(rax, __qword_ptr[rcx]);
			c.mov(rdx, __qword_ptr[rax + Entry + 8]);
			c.call(__qword_ptr[rax + Entry]);
			c.Label(ref end);
			c.add(rsp, 0x28);
			c.ret();
		}));

		await Assert.That(lifted).IsEqualTo("""
			0() [arg0]
			  Branch Equal(arg1, 0:32) -> 2() -> 1()
			1() [arg0]
			  VirtualCall<Unit::Tick()>(arg0)
			  Jump  -> 2()
			2() [arg0]
			  Return 
			""".ReplaceLineEndings("\n"));
	}

	[Test]
	public async Task TheObjectOfATableMustBeTheSameOnEveryWay()
	{
		// (value != 0 ? this : target).Tick(), but the class is always the one of this.
		StubReason? reason = harness.FindReason("Unit", "SetHealth", c =>
		{
			Label call = c.CreateLabel();
			c.mov(rax, __qword_ptr[rcx]);
			c.test(edx, edx);
			c.jne(call);
			c.mov(rcx, __qword_ptr[rcx + 0x28]);
			c.Label(ref call);
			c.mov(rdx, __qword_ptr[rax + Entry + 8]);
			c.jmp(__qword_ptr[rax + Entry]);
		});

		await Assert.That(reason).IsEqualTo(StubReason.VirtualCall);
	}

	/// <summary>
	/// The result of a call and a parameter stand for something else in the next block or in the next round of a loop. So does every
	/// address that was found with them.
	/// </summary>
	[Test]
	public async Task AnEntryBelongsToTheBlockOfItsObject()
	{
		TermFactory terms = harness.Terms;
		LiftingContext context = new(harness.Services, [], null!, null!, null!, null!, terms, harness.Game.FindMethod("Unit", "Tick"), null!, null!, new GuardDecisions());
		Term self = terms.Argument(0, Unit);
		Term result = terms.Result(0, 0, Unit);
		Term parameter = terms.Symbol(1, 0, 64, Unit);

		using (Assert.Multiple())
		{
			await Assert.That(IsPortable(RuntimeValueKind.VirtualMethodPointer, self)).IsTrue();
			await Assert.That(IsPortable(RuntimeValueKind.VirtualMethodPointer, result)).IsFalse();
			await Assert.That(IsPortable(RuntimeValueKind.VirtualMethodPointer, new InterfaceTable(self, Unit))).IsTrue();
			await Assert.That(IsPortable(RuntimeValueKind.VirtualMethodPointer, new InterfaceTable(result, Unit))).IsFalse();
			await Assert.That(IsPortable(RuntimeValueKind.InterfaceEntry, new InterfaceTable(parameter, Unit))).IsFalse();
			await Assert.That(IsPortable(RuntimeValueKind.ListedInterface, new InterfacePosition(self, parameter))).IsFalse();
			await Assert.That(IsPortable(RuntimeValueKind.LoopValue, Register.RAX)).IsFalse().Because("it is another value each time");
		}

		bool IsPortable(RuntimeValueKind kind, object subject)
		{
			return context.IsPortable(terms.Runtime(new RuntimeValue(kind, subject, 1), 64));
		}
	}

	/// <summary>
	/// The base constructor has run in the first block. If a later block still took <c>this</c> for a new object, any call that shares its
	/// address with a constructor would become that constructor.
	/// </summary>
	[Test]
	public async Task OnlyTheFirstBlockKnowsThatThisIsNew()
	{
		SampleGame game = harness.Game;
		List<(ManagedMethod Method, int Count)> calls = [];
		harness.Services = harness.Services with { Resolver = new ListingResolver(harness.Services.Resolver, calls) };
		harness.Lift("Unit", ".ctor", c =>
		{
			Label end = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.call(harness.Binary.GetAddress(game.FindMethod("Entity", ".ctor"))!.Value);
			c.cmp(__dword_ptr[rbx + 0x10], 0);
			c.je(end);
			c.mov(rcx, rbx);
			c.call(harness.Binary.GetAddress(game.FindMethod("Unit", "GetHealth"))!.Value);
			c.Label(ref end);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(calls.Where(c => c.Method.IsInstanceConstructor).Select(c => c.Count).Distinct()).IsEquivalentTo([1]);
			await Assert.That(calls.Where(c => !c.Method.IsInstanceConstructor).Select(c => c.Count).Distinct()).IsEquivalentTo([0]);
		}
	}

	/// <summary>
	/// Notes how many new objects there are at each call.
	/// </summary>
	private sealed class ListingResolver(ICalleeResolver inner, List<(ManagedMethod, int)> calls) : ICalleeResolver
	{
		public CalleeResolution Resolve(CallSite site)
		{
			CalleeResolution resolution = inner.Resolve(site);
			calls.Add((resolution.Method, site.Unconstructed.Length));
			return resolution;
		}
	}
}
