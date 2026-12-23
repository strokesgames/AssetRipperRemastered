using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Calls through a virtual table and calls of delegates.
/// </summary>
internal class IndirectCallTests
{
	private const int Table = 312;
	private const int Entry = Table + (SampleBinary.TickSlot * 16);
	private const int InvokeCode = 24;
	private const int DelegateMethod = 40;
	private const int DelegateTarget = 48;
	private const int FirstField = 16;
	private const ulong UnknownFunction = 0x180009000;
	private const ulong InterfaceFunction = 0x180009100;

	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly ManagedType callback;

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	private Term Self => Terms.Argument(0, Game.Unit);

	public IndirectCallTests()
	{
		ModuleDefinition core = Game.GetCore();
		TypeDefinition systemDelegate = core.AddType("System", "Delegate");
		foreach (string name in (string[])["method_ptr", "invoke_impl", "m_target", "method", "method_code"])
		{
			systemDelegate.AddField(name, name == "m_target" ? core.CorLibTypeFactory.Object : core.CorLibTypeFactory.IntPtr);
		}
		core.AddType("System", "MulticastDelegate", systemDelegate);
		TypeDefinition type = Game.Scripts.AddType(null, "Callback", Game.Scripts.ImportCore("MulticastDelegate"));
		type.IsSealed = true;
		type.AddMethod("Invoke", MethodAttributes.Virtual | MethodAttributes.NewSlot, Game.Scripts.CorLibTypeFactory.Void, Game.Scripts.CorLibTypeFactory.Int32);
		callback = Game.Model.GetManagedType(type);
		TypeDefinition button = Game.Scripts.AddType(null, "Button");
		button.AddField("clicked", type.ToTypeSignature());
		button.AddField("released", type.ToTypeSignature());
		button.AddMethod("Click", 0, Game.Scripts.CorLibTypeFactory.Void);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnEntryOfTheTableIsAVirtualCall(bool isTailCall)
	{
		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c => CallTick(c, isTailCall, c => c.mov(rdx, __qword_ptr[rax + Entry + 8])));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.VirtualCall);
			await Assert.That(call.Method).IsEqualTo(Game.FindMethod("Unit", "Tick"));
			await Assert.That(call.Arguments.Single()).IsSameReferenceAs(Self);
			await Assert.That(call.Evidence).IsEqualTo(CalleeEvidence.VirtualSlot);
		}
	}

	[Test]
	public async Task AnEntryThatNothingCanOverrideIsADirectCall()
	{
		Game.Unit.Definition!.IsSealed = true;
		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c => CallTick(c, false, c => c.mov(rdx, __qword_ptr[rax + Entry + 8])));

		await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Call).Because("callvirt means that in IL, too");
	}

	[Test]
	public async Task ThePartsOfAVirtualCallMustBelongTogether()
	{
		using (Assert.Multiple())
		{
			await Refuse("the MethodInfo of another entry", c => c.mov(rdx, __qword_ptr[rax + Entry + 24]));
			await Refuse("the code instead of the MethodInfo", c => c.mov(rdx, __qword_ptr[rax + Entry]));
			await Refuse("no MethodInfo", c => c.xor(edx, edx));
			await Refuse("another object", c =>
			{
				c.mov(rdx, __qword_ptr[rax + Entry + 8]);
				c.mov(rcx, __qword_ptr[rcx + 0x28]);
			});
			await Refuse("the MethodInfo from the table of another object", c =>
			{
				c.mov(rdx, __qword_ptr[rcx + 0x28]);
				c.mov(rdx, __qword_ptr[rdx]);
				c.mov(rdx, __qword_ptr[rdx + Entry + 8]);
			});
			await Assert.That(harness.FindReason("Unit", "Enlist", c =>
			{
				c.mov(rax, __qword_ptr[rcx]);
				c.mov(rdx, __qword_ptr[rax + Table + 8]);
				c.jmp(__qword_ptr[rax + Table]);
			})).IsEqualTo(StubReason.VirtualCall).Because("nothing is known about the first entry");
			await Assert.That(harness.FindReason("Unit", "Enlist", c =>
			{
				c.mov(rax, __qword_ptr[rcx]);
				c.mov(rax, __qword_ptr[rax + 0x80]);
				c.ret();
			})).IsEqualTo(StubReason.TypeTest).Because("this is before the table");
		}

		async Task Refuse(string name, Action<Assembler> setArguments)
		{
			await Assert.That(harness.FindReason("Unit", "Enlist", c => CallTick(c, false, setArguments))).IsEqualTo(StubReason.VirtualCall).Because(name);
		}
	}

	/// <summary>
	/// The table has the generic method, and the runtime finds the instance for the arguments.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AnInstanceOfAGenericMethodIsAVirtualCall(bool isInterface)
	{
		ManagedMethod exchange = AddGenericMethod(isInterface);
		LiftedMethod lifted = harness.Lift("Unit", "Enlist", c => CallExchange(c, exchange, isInterface, c => { }, c => { }));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.VirtualCall);
			await Assert.That(call.Method).IsSameReferenceAs(exchange);
			await Assert.That(call.Arguments.SequenceEqual([Self, Terms.Int32(3)])).IsTrue();
			await Assert.That(call.Evidence).IsEqualTo(CalleeEvidence.VirtualSlot);
		}
	}

	[Test]
	public async Task ThePartsOfAGenericCallMustBelongTogether()
	{
		ManagedMethod exchange = AddGenericMethod(false);
		ManagedMethod other = Game.Model.GetManagedMethod(Game.Unit, exchange.Definition, [Game.Unit]);
		harness.Binary.AddMethodSlot(other);

		using (Assert.Multiple())
		{
			await Refuse(StubReason.VirtualCall, "another object", c => { }, c => c.mov(rcx, __qword_ptr[rcx + 0x28]));
			await Refuse(StubReason.VirtualCall, "the MethodInfo that the source names", c => { }, c => c.mov(r8, rdi));
			await Refuse(StubReason.VirtualCall, "no MethodInfo", c => { }, c => c.xor(r8d, r8d));
			await Refuse(StubReason.UnknownNativeFunction, "the entry of another method", c => c.mov(rcx, __qword_ptr[rax + Entry + 24]), c => { });
			await Refuse(StubReason.UnknownNativeFunction, "the two arguments in the other order", c => c.xchg(rcx, rdx), c => { });
			await Refuse(StubReason.UnknownNativeFunction, "the code instead of the MethodInfo", c => c.mov(rcx, __qword_ptr[rax + Entry]), c => { });
			await Assert.That(harness.FindReason("Unit", "Enlist", c => CallExchange(c, exchange, false, c => c.mov(rdx, __qword_ptr[rdx]), c => { }))).IsNotNull().Because("it is no method");
		}

		async Task Refuse(StubReason reason, string name, Action<Assembler> beforeSearch, Action<Assembler> beforeCall)
		{
			await Assert.That(harness.FindReason("Unit", "Enlist", c => CallExchange(c, exchange, false, beforeSearch, beforeCall))).IsEqualTo(reason).Because(name);
		}
	}

	private ManagedMethod AddGenericMethod(bool isInterface)
	{
		TypeDefinition owner = isInterface ? Game.Scripts.AddInterface("IExchange") : Game.Unit.Definition!;
		MethodDefinition definition = owner.AddMethod("Exchange", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, Game.Scripts.CorLibTypeFactory.Void, Game.Scripts.CorLibTypeFactory.Int32);
		definition.GenericParameters.Add(new AsmResolver.DotNet.GenericParameter("T"));
		definition.Signature!.GenericParameterCount = 1;
		definition.Signature.IsGeneric = true;
		ManagedMethod method = Game.Model.GetManagedMethod(Game.Model.GetManagedType(owner), definition, [Game.Int32]);
		harness.Binary.AddMethodSlot(method);
		harness.Binary.GenericSlots.Add(method, isInterface ? 0 : SampleBinary.TickSlot);
		return method;
	}

	/// <summary>
	/// Code that calls an instance of a generic method with the object and 3.
	/// </summary>
	/// <param name="c">Where to write.</param>
	/// <param name="method">The instance.</param>
	/// <param name="isInterface">Whether the entry of the table has been found before, as for an interface.</param>
	/// <param name="beforeSearch">Changes what the function of the runtime gets.</param>
	/// <param name="beforeCall">Changes what the method gets.</param>
	private void CallExchange(Assembler c, ManagedMethod method, bool isInterface, Action<Assembler> beforeSearch, Action<Assembler> beforeCall)
	{
		c.push(rbx);
		c.push(rdi);
		c.sub(rsp, 0x28);
		c.mov(rbx, rcx);
		harness.LoadMetadata(c, [method]);
		LifterHarness.LoadGlobal(c, rdi, harness.Binary.GetSlot(method));
		if (isInterface)
		{
			WriteInterfaceSearch(c);
		}
		else
		{
			c.mov(rax, __qword_ptr[rbx]);
			c.movzx(ecx, __word_ptr[rdi + 80]);
			c.add(rcx, (Table + 8) / 16);
			c.add(rcx, rcx);
			c.mov(rcx, __qword_ptr[rax + (rcx * 8)]);
		}
		c.mov(rdx, rdi);
		beforeSearch(c);
		c.call(UnknownFunction);
		c.mov(rcx, rbx);
		c.mov(edx, 3);
		c.mov(r8, rax);
		beforeCall(c);
		c.call(__qword_ptr[rax + 8]);
		c.add(rsp, 0x28);
		c.pop(rdi);
		c.pop(rbx);
		c.ret();
	}

	/// <summary>
	/// The search for the interface of the method in the list of the object, which leaves the <c>MethodInfo</c> of the entry.
	/// </summary>
	private void WriteInterfaceSearch(Assembler c)
	{
		Label next = c.CreateLabel();
		Label missing = c.CreateLabel();
		Label isFound = c.CreateLabel();
		Label done = c.CreateLabel();
		c.mov(r10, __qword_ptr[rbx]);
		c.movzx(r11d, __word_ptr[rdi + 80]);
		c.mov(rdx, __qword_ptr[rdi + 32]);
		c.movzx(r8d, __word_ptr[r10 + 0x12E]);
		c.xor(ecx, ecx);
		c.test(r8w, r8w);
		c.je(missing);
		c.mov(r9, __qword_ptr[r10 + 176]);
		c.Label(ref next);
		c.movzx(eax, cx);
		c.add(rax, rax);
		c.cmp(__qword_ptr[r9 + (rax * 8)], rdx);
		c.je(isFound);
		c.inc(cx);
		c.cmp(cx, r8w);
		c.jb(next);
		c.Label(ref missing);
		c.movzx(r8d, r11w);
		c.mov(rcx, rbx);
		c.call(InterfaceFunction);
		c.jmp(done);
		c.Label(ref isFound);
		c.movzx(edx, cx);
		c.add(rdx, rdx);
		c.mov(eax, __dword_ptr[r9 + (rdx * 8) + 8]);
		c.add(eax, r11d);
		c.cdqe();
		c.shl(rax, 4);
		c.add(rax, Table);
		c.add(rax, r10);
		c.Label(ref done);
		c.mov(rcx, __qword_ptr[rax + 8]);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheCodeOfADelegateIsItsInvokeMethod(bool isTailCall)
	{
		LiftedMethod lifted = harness.Lift("Button", "Click", c => CallClicked(c, isTailCall, c => { }));
		Term clicked = new EffectRecorder(Terms, 0, [], []).Load(Terms.FieldAddress(Terms.Argument(0, Game.FindType("Button")), Game.FindField("Button", "clicked")), callback);
		Effect[] effects = [.. lifted.Blocks[0].Effects];

		using (Assert.Multiple())
		{
			await Assert.That(effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Call])).IsTrue();
			await Assert.That(effects[1].Method).IsEqualTo(Game.FindMethod("Callback", "Invoke"));
			await Assert.That(effects[1].Arguments.SequenceEqual([clicked, Terms.Int32(5)])).IsTrue();
			await Assert.That(effects[1].Evidence).IsEqualTo(CalleeEvidence.DelegateFields);
		}
	}

	[Test]
	public async Task ThePartsOfADelegateMustBelongTogether()
	{
		using (Assert.Multiple())
		{
			await Refuse(StubReason.VirtualCall, "the target of another delegate", c =>
			{
				c.mov(rcx, __qword_ptr[rbx + FirstField + 8]);
				c.mov(rcx, __qword_ptr[rcx + DelegateTarget]);
			});
			await Refuse(StubReason.VirtualCall, "the method of another delegate", c =>
			{
				c.mov(r8, __qword_ptr[rbx + FirstField + 8]);
				c.mov(r8, __qword_ptr[r8 + DelegateMethod]);
			});
			await Refuse(StubReason.VirtualCall, "another field", c => c.mov(r8, __qword_ptr[rax + DelegateTarget]));
			await Refuse(StubReason.VirtualCall, "a store in between", c => c.mov(__qword_ptr[rax + DelegateTarget], rdx));
			await Refuse(StubReason.NoMatchingCallee, "an argument that is not set", c => c.mov(edx, r10d));
		}

		async Task Refuse(StubReason reason, string name, Action<Assembler> change)
		{
			await Assert.That(harness.FindReason("Button", "Click", c => CallClicked(c, false, change))).IsEqualTo(reason).Because(name);
		}
	}

	/// <summary>
	/// Calls the virtual method <c>Tick</c> of <c>this</c>.
	/// </summary>
	private static void CallTick(Assembler c, bool isTailCall, Action<Assembler> setArguments)
	{
		if (!isTailCall)
		{
			c.sub(rsp, 0x28);
		}
		c.mov(rax, __qword_ptr[rcx]);
		setArguments(c);
		if (isTailCall)
		{
			c.jmp(__qword_ptr[rax + Entry]);
			return;
		}
		c.call(__qword_ptr[rax + Entry]);
		c.add(rsp, 0x28);
		c.ret();
	}

	/// <summary>
	/// Calls the delegate in the field <c>clicked</c> of <c>this</c> with the number 5.
	/// </summary>
	private void CallClicked(Assembler c, bool isTailCall, Action<Assembler> change)
	{
		c.push(rbx);
		c.sub(rsp, 0x20);
		c.mov(rbx, rcx);
		c.mov(rcx, __qword_ptr[rbx + FirstField]);
		c.call(harness.Binary.GetHelper(HelperRole.CheckNull));
		c.mov(rax, __qword_ptr[rbx + FirstField]);
		c.mov(edx, 5);
		c.mov(r8, __qword_ptr[rax + DelegateMethod]);
		c.mov(rcx, __qword_ptr[rax + DelegateTarget]);
		change(c);
		if (isTailCall)
		{
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.jmp(__qword_ptr[rax + InvokeCode]);
			return;
		}
		c.call(__qword_ptr[rax + InvokeCode]);
		c.add(rsp, 0x20);
		c.pop(rbx);
		c.ret();
	}
}
