using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Text;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The lookup of an engine function and the call through its pointer are a call of the method that the engine implements.
/// </summary>
internal class EngineFunctionTests
{
	private const ulong Names = 0x180020000;
	private const ulong OtherName = Names + 0x80;
	private const ulong UnknownName = Names + 0x100;
	private const ulong Pointer = 0x180021000;
	private const ulong UnknownFunction = 0x180009000;

	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly ManagedMethod setSpeed;

	private SampleGame Game => harness.Game;

	public EngineFunctionTests()
	{
		TypeDefinition motor = Game.Scripts.AddType("UnityEngine", "Motor");
		HashSet<MethodDefinition> engineMethods =
		[
			motor.AddMethod("SetSpeed", MethodAttributes.Static | MethodAttributes.Public, Game.Scripts.CorLibTypeFactory.Boolean, Game.Unit.Signature, Game.Int32.Signature),
			motor.AddMethod("Stop", MethodAttributes.Static | MethodAttributes.Public, Game.Scripts.CorLibTypeFactory.Void),
		];
		setSpeed = Game.Model.GetManagedMethod(motor.Methods[0]);
		SyntheticImage image = new(NativePlatform.Windows, harness.Binary.BaseAddress);
		AddText(Names, "UnityEngine.Motor::SetSpeed(Unit,System.Int32)");
		AddText(OtherName, "UnityEngine.Motor::Stop()");
		AddText(UnknownName, "UnityEngine.Motor::Start()");
		harness.Services = harness.Services with { Image = image, EngineCalls = new EngineCallNames(Game.Model, engineMethods.Contains) };

		void AddText(ulong address, string text)
		{
			image.Add(address, [.. Encoding.ASCII.GetBytes(text), 0]);
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TheLookupAndTheCallAreACall(bool isChecked)
	{
		LiftedMethod lifted = harness.Lift("Unit", "Attack", c => CallEngine(c, isChecked, null));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.Call);
			await Assert.That(call.Method).IsEqualTo(setSpeed);
			await Assert.That(call.Evidence).IsEqualTo(CalleeEvidence.EngineName);
			await Assert.That(call.Arguments[0]).IsSameReferenceAs(harness.Terms.Argument(1, Game.Unit));
			await Assert.That(call.Arguments[1].IsConstant && call.Arguments[1].Value == 7).IsTrue();
		}
	}

	[Test]
	public async Task ALookupMustDoNothingElse()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(c => c.mov(__dword_ptr[rbx + 0x10], 1))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
			await Assert.That(FindReason(c => c.call(UnknownFunction))).IsEqualTo(StubReason.ControlFlow).Because("it calls something else");
			await Assert.That(FindReason(c => c.add(rax, 8))).IsEqualTo(StubReason.ControlFlow).Because("it keeps another address");
			await Assert.That(FindReason(c => c.nop(), pointer: Pointer + 8)).IsEqualTo(StubReason.ControlFlow).Because("it keeps the address in another variable");
			await Assert.That(FindReason(c => c.nop(), name: UnknownName)).IsEqualTo(StubReason.UnknownNativeFunction).Because("no method has the name");
			await Assert.That(FindReason(c => c.nop(), name: Pointer)).IsEqualTo(StubReason.ControlFlow).Because("the name can change");
		}
	}

	[Test]
	public async Task AFailedLookupMustOnlyThrow()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(c => c.nop(), fail: c => c.ret())).IsEqualTo(StubReason.ControlFlow).Because("it goes on without the function");
			await Assert.That(FindReason(c => c.nop(), fail: c => Fail(c, Names, HelperRole.CheckNull))).IsEqualTo(StubReason.ControlFlow).Because("nothing is thrown");
			await Assert.That(FindReason(c => c.nop(), fail: c => Fail(c, OtherName, HelperRole.Throw))).IsEqualTo(StubReason.ControlFlow).Because("the exception is about another function");
			await Assert.That(FindReason(c => c.nop(), fail: c =>
			{
				c.mov(__dword_ptr[rbx + 0x10], 1);
				Fail(c, Names, HelperRole.Throw);
			})).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field before");
			await Assert.That(FindReason(c => c.nop(), fail: c =>
			{
				c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(Names)));
				c.call(UnknownFunction);
				c.mov(rcx, rbx);
				c.call(harness.Binary.GetHelper(HelperRole.Throw));
				c.int3();
			})).IsEqualTo(StubReason.ControlFlow).Because("it throws something else");
		}
	}

	[Test]
	public async Task ThePointerIsGoodForNothingElse()
	{
		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "Attack", c => CallEngine(c, false, c2 => c2.mov(__qword_ptr[rbx + 0x28], rax)))).IsEqualTo(StubReason.NotExpressible).Because("no field can hold it");
			await Assert.That(harness.FindReason("Unit", "Attack", c => CallEngine(c, false, c2 => LifterHarness.LoadGlobal(c2, rax, Pointer + 8)))).IsEqualTo(StubReason.UnknownNativeFunction).Because("another pointer is called");
			await Assert.That(harness.FindReason("Unit", "Attack", c => CallEngine(c, false, c2 => c2.mov(ecx, 1)))).IsNotNull().Because("the argument is no object");
		}
	}

	private StubReason? FindReason(Action<Assembler> inside, ulong name = Names, ulong pointer = Pointer, Action<Assembler>? fail = null)
	{
		return harness.FindReason("Unit", "Attack", c => CallEngine(c, fail is not null, null, inside, name, pointer, fail));
	}

	/// <summary>
	/// Calls <c>Motor.SetSpeed(target, 7)</c> as a copy of its code does.
	/// </summary>
	private void CallEngine(Assembler c, bool isChecked, Action<Assembler>? beforeCall, Action<Assembler>? inside = null, ulong name = Names, ulong pointer = Pointer, Action<Assembler>? fail = null)
	{
		Label known = c.CreateLabel();
		Label missing = c.CreateLabel();
		c.push(rbx);
		c.push(rsi);
		c.sub(rsp, 0x28);
		c.mov(rbx, rcx);
		c.mov(rsi, rdx);
		LifterHarness.LoadGlobal(c, rax, Pointer);
		c.test(rax, rax);
		c.jne(known);
		c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(name)));
		c.call(harness.Binary.GetHelper(HelperRole.ResolveInternalCall));
		if (isChecked)
		{
			c.test(rax, rax);
			c.je(missing);
		}
		inside?.Invoke(c);
		c.AddInstruction(Instruction.Create(Code.Mov_rm64_r64, LifterHarness.Global(pointer), rax));
		c.Label(ref known);
		c.mov(edx, 7);
		c.mov(rcx, rsi);
		beforeCall?.Invoke(c);
		c.call(rax);
		c.add(rsp, 0x28);
		c.pop(rsi);
		c.pop(rbx);
		c.ret();
		if (isChecked)
		{
			c.Label(ref missing);
			(fail ?? (c2 => Fail(c2, name, HelperRole.Throw)))(c);
		}
	}

	private void Fail(Assembler c, ulong name, HelperRole role)
	{
		c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(name)));
		c.call(UnknownFunction);
		c.mov(rcx, rax);
		c.xor(edx, edx);
		c.call(harness.Binary.GetHelper(role));
		c.int3();
	}
}
