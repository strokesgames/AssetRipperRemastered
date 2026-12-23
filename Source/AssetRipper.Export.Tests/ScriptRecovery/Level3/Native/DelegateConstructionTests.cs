using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Text;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The constructor of a delegate whose code is in the method that creates it.
/// </summary>
internal class DelegateConstructionTests
{
	private const int Code = 16;
	private const int InvokedCode = 24;
	private const int Target = 32;
	private const int Method = 40;
	private const int InvokedTarget = 48;
	private const int ListCode = 56;
	private const int IsVirtual = 64;
	private const int ParameterCount = 0x52;
	private const ulong Question = 0x180009000;
	private const ulong CreateException = 0x180009100;
	private const ulong Function = 0x18000A000;
	private const ulong Message = 0x180020000;
	private const ulong OtherMessage = Message + 0x80;

	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly ManagedType callback;
	private readonly ManagedMethod attack;
	private readonly ManagedMethod enlist;

	private SampleGame Game => harness.Game;

	private Term Self => harness.Terms.Argument(0, Game.Unit);

	public DelegateConstructionTests()
	{
		ModuleDefinition core = Game.GetCore();
		TypeDefinition systemDelegate = core.AddType("System", "Delegate");
		foreach (string name in (string[])["method_ptr", "invoke_impl", "m_target", "method", "method_code", "extra_arg", "method_is_virtual"])
		{
			systemDelegate.AddField(name, name == "m_target" ? core.CorLibTypeFactory.Object : name == "method_is_virtual" ? core.CorLibTypeFactory.Boolean : core.CorLibTypeFactory.IntPtr);
		}
		core.AddType("System", "MulticastDelegate", systemDelegate);
		TypeDefinition type = Game.Scripts.AddType(null, "Callback", Game.Scripts.ImportCore("MulticastDelegate"));
		type.IsSealed = true;
		type.AddMethod(".ctor", MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, Game.Scripts.CorLibTypeFactory.Void, Game.Scripts.CorLibTypeFactory.Object, Game.Scripts.CorLibTypeFactory.IntPtr);
		type.AddMethod("Invoke", MethodAttributes.Virtual | MethodAttributes.NewSlot, Game.Scripts.CorLibTypeFactory.Void);
		callback = Game.Model.GetManagedType(type);
		attack = Game.FindMethod("Unit", "Attack");
		enlist = Game.FindMethod("Unit", "Enlist");
		harness.Binary.AddClassSlot(callback);
		harness.Binary.AddMethodSlot(attack);
		harness.Binary.AddMethodSlot(enlist);
		SyntheticImage image = new(NativePlatform.Windows, harness.Binary.BaseAddress);
		image.Add(Message, [.. Encoding.ASCII.GetBytes("Delegate to an instance method cannot have null 'this'."), 0]);
		image.Add(OtherMessage, [.. Encoding.ASCII.GetBytes("Something else that is wrong and has a long description."), 0]);
		harness.Services = harness.Services with { Image = image };
	}

	/// <summary>
	/// The native compiler leaves out the test for an object that cannot be null.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AllOfTheCodeIsOneCall(bool isTested)
	{
		LiftedMethod lifted = harness.Lift(enlist, c => Create(c, new Parts() with { IsTested = isTested }));
		Effect[] effects = [.. lifted.Blocks.Single().Effects];

		using (Assert.Multiple())
		{
			await Assert.That(effects.Select(e => e.Kind).SequenceEqual([EffectKind.Allocate, EffectKind.Call])).IsTrue();
			await Assert.That(effects[1].Method).IsEqualTo(Game.FindMethod("Callback", ".ctor"));
			await Assert.That(effects[1].Arguments.SequenceEqual([effects[0].Result!, Self, harness.Terms.MethodHandle(attack)])).IsTrue();
			await Assert.That(effects[1].Evidence).IsEqualTo(CalleeEvidence.DelegateFields);
		}
	}

	[Test]
	public async Task TheMethodGoesOnBehindTheCode()
	{
		LiftedMethod lifted = harness.Lift(enlist, c => Create(c, new Parts() with
		{
			More = c =>
			{
				c.mov(__qword_ptr[rsi + 0x28], rsi);
				c.lea(rcx, __[rsi + 0x28]);
				c.mov(rdx, rsi);
				c.call(harness.Binary.GetHelper(HelperRole.WriteBarrier));
			},
		}));

		await Assert.That(lifted.Blocks.Single().Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Allocate, EffectKind.Call, EffectKind.Store])).IsTrue();
	}

	[Test]
	public async Task TheFieldsMustBelongTogether()
	{
		using (Assert.Multiple())
		{
			await Refuse("the code of another method", new Parts() with { First = c => LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot(enlist)) });
			await Refuse("the wrong pointer of the method", new Parts() with { Pointer = 0 });
			await Refuse("another object to call", new Parts() with { Closed = c => c.mov(__qword_ptr[rbx + InvokedTarget], 0) });
			await Refuse("another function to call", new Parts() with { Closed = c => c.mov(__qword_ptr[rbx + InvokedCode], rdi) });
			await Refuse("no function for a list", new Parts() with { Last = c => c.xor(eax, eax) });
			await Refuse("another method on one way", new Parts() with { Closed = c =>
			{
				LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot(enlist));
				c.mov(__qword_ptr[rbx + Method], rax);
			} });
			await Refuse("another object on one way", new Parts() with { Closed = c =>
			{
				c.mov(__qword_ptr[rbx + Target], 0);
				c.mov(__qword_ptr[rbx + InvokedTarget], 0);
			} });
		}
	}

	/// <summary>
	/// Nothing but the constructor may happen between its first and its last store.
	/// </summary>
	[Test]
	public async Task EverythingElseIsRefused()
	{
		using (Assert.Multiple())
		{
			await Refuse("a store to another object", new Parts() with { Closed = c => c.mov(__qword_ptr[rsi + 0x28], rsi) });
			await Refuse("a store to a field that the constructor leaves alone", new Parts() with { Closed = c => c.mov(__byte_ptr[rbx + IsVirtual], 1) });
			await Refuse("a call of a method", new Parts() with { Closed = c => c.call(harness.Binary.GetAddress(enlist)!.Value) });
			await Refuse("a question about another method", new Parts() with { Closed = c =>
			{
				LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(enlist));
				c.call(Question);
			} });
			await Refuse("a barrier for another place", new Parts() with { Closed = c =>
			{
				c.lea(rcx, __[rsi + 0x28]);
				c.call(harness.Binary.GetHelper(HelperRole.WriteBarrier));
			} });
			await Refuse("a return in the middle", new Parts() with { Closed = c => c.ret() });
			await Refuse("a loop", new Parts() with { Closed = c =>
			{
				Label again = c.CreateLabel();
				c.Label(ref again);
				c.mov(rcx, rdi);
				c.call(Question);
				c.test(al, al);
				c.jne(again);
			} });
		}
	}

	[Test]
	public async Task OnlyTheExceptionOfTheConstructorBelongsToIt()
	{
		using (Assert.Multiple())
		{
			await Refuse("another message", new Parts() with { IsTested = true, Message = OtherMessage });
			await Refuse("an exception for another reason", new Parts() with { IsTested = true, Test = c => c.cmp(__byte_ptr[rdi + ParameterCount + 1], 0) });
			await Refuse("an exception if there is an object", new Parts() with { IsTested = true, IsReversed = true });
		}
	}

	[Test]
	public async Task HalfOfTheCodeIsNoCall()
	{
		await Assert.That(harness.FindReason(enlist, c =>
		{
			Start(c);
			c.mov(rax, __qword_ptr[rdi + 8]);
			c.mov(__qword_ptr[rbx + Code], rax);
			End(c);
		})).IsNotNull();
	}

	private async Task Refuse(string name, Parts parts)
	{
		await Assert.That(harness.FindReason(enlist, c => Create(c, parts))).IsEqualTo(StubReason.ControlFlow).Because(name);
	}

	private void Start(Assembler c)
	{
		c.push(rbx);
		c.push(rsi);
		c.push(rdi);
		c.sub(rsp, 0x20);
		c.mov(rsi, rcx);
		harness.LoadMetadata(c, [callback, attack, enlist]);
		LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(callback));
		c.call(harness.Binary.GetHelper(HelperRole.AllocateObject));
		LifterHarness.LoadGlobal(c, rdi, harness.Binary.GetSlot(attack));
		c.mov(rbx, rax);
	}

	private static void End(Assembler c)
	{
		c.add(rsp, 0x20);
		c.pop(rdi);
		c.pop(rsi);
		c.pop(rbx);
		c.ret();
	}

	/// <summary>
	/// What the native compiler makes of <c>new Callback(Attack)</c>.
	/// </summary>
	private void Create(Assembler c, Parts parts)
	{
		Label isInstance = c.CreateLabel();
		Label isClosed = c.CreateLabel();
		Label isDirect = c.CreateLabel();
		Label isFail = c.CreateLabel();
		Label done = c.CreateLabel();
		Start(c);
		c.mov(rax, rdi);
		parts.First?.Invoke(c);
		c.mov(rax, __qword_ptr[rax + parts.Pointer]);
		c.mov(rdx, rsi);
		c.mov(__qword_ptr[rbx + Code], rax);
		c.lea(rcx, __[rbx + Target]);
		c.mov(__qword_ptr[rbx + Method], rdi);
		c.mov(__qword_ptr[rbx + Target], rsi);
		c.call(harness.Binary.GetHelper(HelperRole.WriteBarrier));
		c.mov(__qword_ptr[rbx + InvokedTarget], rbx);
		c.mov(rcx, rdi);
		c.call(Question);
		c.test(al, al);
		c.je(isInstance);
		c.cmp(__byte_ptr[rdi + ParameterCount], 0);
		c.jne(isClosed);
		Choose(c, Function);
		c.jmp(done);
		c.Label(ref isInstance);
		c.cmp(__byte_ptr[rdi + ParameterCount], 0);
		c.je(isDirect);
		c.cmp(__byte_ptr[rbx + IsVirtual], 0);
		c.je(isClosed);
		c.mov(rcx, rdi);
		c.call(Question);
		LoadAddress(c, rcx, Function + 0x10);
		LoadAddress(c, rdx, Function + 0x20);
		c.test(al, al);
		c.cmove(rcx, rdx);
		c.mov(__qword_ptr[rbx + InvokedCode], rcx);
		c.jmp(done);
		c.Label(ref isDirect);
		if (parts.IsTested)
		{
			if (parts.Test is null)
			{
				c.test(rsi, rsi);
			}
			else
			{
				parts.Test(c);
			}
			if (parts.IsReversed)
			{
				c.jne(isFail);
			}
			else
			{
				c.je(isFail);
			}
		}
		else
		{
			c.nop();
		}
		c.Label(ref isClosed);
		c.mov(rax, __qword_ptr[rbx + Target]);
		c.mov(__qword_ptr[rbx + InvokedTarget], rax);
		c.mov(rax, __qword_ptr[rbx + Code]);
		c.mov(__qword_ptr[rbx + InvokedCode], rax);
		parts.Closed?.Invoke(c);
		c.Label(ref done);
		LoadAddress(c, rax, Function + 0x30);
		parts.Last?.Invoke(c);
		c.mov(__qword_ptr[rbx + ListCode], rax);
		parts.More?.Invoke(c);
		End(c);
		c.Label(ref isFail);
		c.xor(ecx, ecx);
		LoadAddress(c, rdx, parts.Message);
		c.call(CreateException);
		c.xor(edx, edx);
		c.mov(rcx, rax);
		c.call(harness.Binary.GetHelper(HelperRole.Throw));
		c.int3();
	}

	private static void Choose(Assembler c, ulong function)
	{
		LoadAddress(c, rax, function);
		c.mov(__qword_ptr[rbx + InvokedCode], rax);
	}

	private static void LoadAddress(Assembler c, AssemblerRegister64 register, ulong address)
	{
		c.AddInstruction(Instruction.Create(Iced.Intel.Code.Lea_r64_m, register, LifterHarness.Global(address)));
	}

	/// <summary>
	/// The parts of the code that a test can change.
	/// </summary>
	private sealed record Parts
	{
		/// <summary>Loads the method whose code is stored.</summary>
		public Action<Assembler>? First { get; init; }

		/// <summary>Where the method has the address of its code.</summary>
		public int Pointer { get; init; } = 8;

		/// <summary>More code on the way for a method that is called directly.</summary>
		public Action<Assembler>? Closed { get; init; }

		/// <summary>Changes the last value that is stored.</summary>
		public Action<Assembler>? Last { get; init; }

		/// <summary>Code of the method behind the constructor.</summary>
		public Action<Assembler>? More { get; init; }

		/// <summary>Whether there is an exception for an object that is null.</summary>
		public bool IsTested { get; init; }

		/// <summary>Another test than that of the object.</summary>
		public Action<Assembler>? Test { get; init; }

		/// <summary>Whether the exception is thrown for an object that is not null.</summary>
		public bool IsReversed { get; init; }

		/// <summary>The address of the message.</summary>
		public ulong Message { get; init; } = DelegateConstructionTests.Message;
	}
}
