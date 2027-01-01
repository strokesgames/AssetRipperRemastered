using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Calls of interface methods, for which the generated code searches the table of the object.
/// </summary>
internal class InterfaceLookupTests
{
	private const int Slot = 2;
	private const ulong SlowPath = 0x180008000;
	private const ulong Function = 0x180009000;
	private const int FunctionSize = 0x100;

	private readonly LifterHarness windows = new(NativePlatform.Windows);
	private readonly LifterHarness android = new(NativePlatform.SystemV);
	private readonly ManagedMethod walk;

	private Term Self => windows.Terms.Argument(0, windows.Game.Unit);

	public InterfaceLookupTests()
	{
		walk = AddInterface(windows);
		AddInterface(android);
	}

	/// <summary>
	/// The shape that Clang gives the search in every caller.
	/// </summary>
	[Test]
	public async Task ASearchInTheCallerIsAVirtualCall()
	{
		LiftedMethod lifted = android.Lift("Unit", "Enlist", c => CallInline(c, new Search()));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.VirtualCall);
			await Assert.That(call.Method!.ToString()).IsEqualTo(walk.ToString());
			await Assert.That(call.Arguments.Single()).IsSameReferenceAs(android.Terms.Argument(0, android.Game.Unit));
		}
	}

	/// <summary>
	/// The number of the first method has a sign since Unity 2020, and is never negative.
	/// </summary>
	[Test]
	public async Task TheStartOfAnInterfaceCanBeWidenedWithoutASign()
	{
		LiftedMethod lifted = android.Lift("Unit", "Enlist", c => CallInline(c, new Search() { IsUnsigned = true }));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Single().Method!.ToString()).IsEqualTo(walk.ToString());
			await Assert.That(android.FindReason("Unit", "Enlist", c => CallInline(c, new Search() { IsUnsigned = true, Table = 312 + 16 }))).IsNotNull().Because("the entry is another one");
		}
	}

	/// <summary>
	/// The entry must be the one of the interface that the element has, for the same object and the same method on both ways.
	/// </summary>
	[Test]
	public async Task EveryPartOfTheSearchIsChecked()
	{
		(string Name, Search Search)[] mistakes =
		[
			("the runtime looks for another method", new Search() { SlowSlot = Slot + 1 }),
			("the runtime looks in another object", new Search() { UsesOtherObject = true }),
			("the entry is another one", new Search() { Table = 312 + 16 }),
			("the entries have another size", new Search() { EntryShift = 3 }),
			("the entry starts at another place", new Search() { Table = 312 + 8 }),
			("the element was not compared", new Search() { SkipsComparison = true }),
			("the element is the wrong one", new Search() { IsInverted = true }),
			("the start comes from the next element", new Search() { StartOffset = 24 }),
			("something is stored", new Search() { Stores = true }),
			("the other function is a method", new Search() { SlowPath = android.Binary.GetAddress(android.Game.FindMethod("Unit", "GetHealth"))!.Value }),
		];

		using (Assert.Multiple())
		{
			foreach ((string name, Search search) in mistakes)
			{
				await Assert.That(android.FindReason("Unit", "Enlist", c => CallInline(c, search))).IsNotNull().Because(name);
			}
		}
	}

	/// <summary>
	/// MSVC makes a function of the search and the call. It has two copies of the call, or one behind both ways.
	/// </summary>
	[Test]
	[Arguments(true, true)]
	[Arguments(true, false)]
	[Arguments(false, true)]
	[Arguments(false, false)]
	public async Task AFunctionThatSearchesAndCallsIsEntered(bool hasTwoCalls, bool isTailCall)
	{
		AddFunction(c => SearchAndCall(c, hasTwoCalls, 0x138));
		LiftedMethod lifted = windows.Lift("Unit", "Enlist", c => CallFunction(c, isTailCall));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.VirtualCall);
			await Assert.That(call.Method).IsEqualTo(walk);
			await Assert.That(call.Arguments.Single()).IsSameReferenceAs(Self);
		}
	}

	[Test]
	public async Task AFunctionThatDoesMoreIsRefused()
	{
		using (Assert.Multiple())
		{
			AddFunction(c => SearchAndCall(c, true, 0x148));
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallFunction(c, false))).IsEqualTo(StubReason.VirtualCall).Because("the two ways end at different methods");
			AddFunction(c =>
			{
				c.mov(__dword_ptr[r8 + 0x10], 0);
				SearchAndCall(c, true, 0x138);
			});
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallFunction(c, false))).IsEqualTo(StubReason.VirtualCall).Because("it stores something");
			AddFunction(c =>
			{
				c.mov(rax, __qword_ptr[r8]);
				c.jmp(__qword_ptr[rax + 0x80]);
			});
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallFunction(c, false))).IsEqualTo(StubReason.TypeTest).Because("the pointer is not from the table");
			AddFunction(c => c.ret());
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallFunction(c, false))).IsEqualTo(StubReason.UnknownNativeFunction).Because("it calls nothing");
		}
	}

	/// <summary>
	/// A <c>foreach</c> loop in shared code ends like this: the enumerator is a structure, and its <c>Dispose</c> is called through an object
	/// on the stack that has a copy of it.
	/// </summary>
	[Test]
	public async Task AStructureOnTheStackIsCalledByItsAddress()
	{
		ManagedMethod own = AddStructure();
		LiftedMethod lifted = windows.Lift("Unit", "Enlist", c => CallOnStack(c));
		Effect call = lifted.Blocks[0].Effects.Single(e => e.Kind is EffectKind.Call);

		using (Assert.Multiple())
		{
			await Assert.That(call.Method).IsEqualTo(own);
			await Assert.That(call.Arguments.Single().Kind).IsEqualTo(TermKind.VariableAddress);
			await Assert.That(lifted.Variables.Single().Type).IsEqualTo(windows.Game.Point);
			await Assert.That(lifted.Blocks[0].Effects.Any(e => e.Kind is EffectKind.VirtualCall or EffectKind.Box)).IsFalse();
		}
	}

	[Test]
	public async Task AStructureOnTheStackIsOnlyCalledIfEverythingFits()
	{
		AddStructure();

		using (Assert.Multiple())
		{
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallOnStack(c))).IsNull();
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallOnStack(c, monitor: 0))).IsNotNull().Because("the lock is not the one of such an object");
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallOnStack(c, slowSlot: Slot + 1))).IsNotNull().Because("the runtime looks for another method");
			await Assert.That(windows.FindReason("Unit", "Enlist", c => CallOnStack(c, receiver: 0x58))).IsNotNull().Because("the method gets something else");
		}
	}

	/// <summary>
	/// If the structure has two methods for the same name, nobody can say from the names which one is behind the table.
	/// </summary>
	[Test]
	public async Task AStructureWithTwoMethodsIsRefused()
	{
		AddStructure();
		windows.Game.Point.Definition!.AddMethod("IWalker.Walk", MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot, windows.Game.Scripts.CorLibTypeFactory.Void);

		await Assert.That(windows.FindReason("Unit", "Enlist", c => CallOnStack(c))).IsEqualTo(StubReason.VirtualCall);
	}

	[Test]
	public async Task AStructureWithoutTheInterfaceIsRefused()
	{
		AddStructure();
		windows.Game.Point.Definition!.Interfaces.Clear();

		await Assert.That(windows.FindReason("Unit", "Enlist", c => CallOnStack(c))).IsEqualTo(StubReason.VirtualCall);
	}

	/// <summary>
	/// Lets the structure <c>Point</c> implement the interface, and returns its method.
	/// </summary>
	private ManagedMethod AddStructure()
	{
		TypeDefinition type = windows.Game.Point.Definition!;
		type.AddMethod("Walk", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot, windows.Game.Scripts.CorLibTypeFactory.Void);
		type.Interfaces.Add(new InterfaceImplementation(walk.Owner.Definition!));
		return windows.Game.FindMethod("Point", "Walk");
	}

	/// <summary>
	/// Calls the method on a structure in an object on the stack, with the search in the caller as MSVC writes it.
	/// </summary>
	private void CallOnStack(Assembler c, int monitor = -1, int slowSlot = Slot, int receiver = 0x40)
	{
		ManagedType type = windows.Game.Point;
		Label loop = c.CreateLabel();
		Label found = c.CreateLabel();
		Label missing = c.CreateLabel();
		Label end = c.CreateLabel();
		c.push(rbx);
		c.sub(rsp, 0x60);
		windows.LoadMetadata(c, [walk.Owner, type]);
		LifterHarness.LoadGlobal(c, rbx, windows.Binary.GetSlot(type));
		c.mov(__qword_ptr[rsp + 0x40], rbx);
		c.mov(__qword_ptr[rsp + 0x48], monitor);
		c.xor(ecx, ecx);
		c.mov(__qword_ptr[rsp + 0x50], rcx);
		LifterHarness.LoadGlobal(c, r10, windows.Binary.GetSlot(walk.Owner));
		c.movzx(r9d, __word_ptr[rbx + 0x12e]);
		c.cmp(cx, r9w);
		c.jae(missing);
		c.mov(r8, __qword_ptr[rbx + 0xb0]);
		c.Label(ref loop);
		c.movzx(edx, cx);
		c.mov(eax, edx);
		c.add(rax, rax);
		c.cmp(__qword_ptr[r8 + (rax * 8)], r10);
		c.je(found);
		c.inc(cx);
		c.cmp(cx, r9w);
		c.jb(loop);
		c.Label(ref missing);
		c.mov(r8d, slowSlot);
		c.mov(rdx, r10);
		c.lea(rcx, __[rsp + 0x40]);
		c.call(SlowPath);
		c.Label(ref end);
		c.mov(rdx, __qword_ptr[rax + 8]);
		c.lea(rcx, __[rsp + receiver]);
		c.call(__qword_ptr[rax]);
		c.add(rsp, 0x60);
		c.pop(rbx);
		c.ret();
		c.Label(ref found);
		c.add(rdx, rdx);
		c.mov(eax, __dword_ptr[r8 + (rdx * 8) + 8]);
		c.shl(rax, 4);
		c.add(rax, 0x138 + (Slot * 16));
		c.add(rax, rbx);
		c.jmp(end);
	}

	/// <summary>
	/// Adds an interface that the class <c>Unit</c> implements.
	/// </summary>
	private static ManagedMethod AddInterface(LifterHarness harness)
	{
		TypeDefinition type = harness.Game.Scripts.AddInterface("IWalker");
		type.AddMethod("Walk", MethodAttributes.Abstract | MethodAttributes.Virtual | MethodAttributes.NewSlot, harness.Game.Scripts.CorLibTypeFactory.Void);
		harness.Game.Unit.Definition!.Interfaces.Add(new InterfaceImplementation(type));
		ManagedMethod method = harness.Game.FindMethod("IWalker", "Walk");
		harness.Binary.AddInterfaceMethod(method, Slot);
		return method;
	}

	private void AddFunction(Action<Assembler> assemble)
	{
		windows.SetImageCode(Function, c =>
		{
			assemble(c);
			for (int i = 0; i < FunctionSize; i++)
			{
				c.int3();
			}
		});
		windows.UnwindTable = new FunctionTable();
	}

	/// <summary>
	/// Calls the method on <c>this</c> as Clang does.
	/// </summary>
	private void CallInline(Assembler c, Search search)
	{
		ManagedType type = android.Game.FindType("IWalker");
		Label loop = c.CreateLabel();
		Label found = c.CreateLabel();
		Label missing = c.CreateLabel();
		Label end = c.CreateLabel();
		c.push(r14);
		c.push(rbx);
		c.push(rax);
		c.mov(r14, rdi);
		android.LoadMetadata(c, [type]);
		LifterHarness.LoadGlobal(c, rsi, android.Binary.GetSlot(type));
		c.mov(rax, __qword_ptr[r14]);
		c.movzx(ecx, __word_ptr[rax + 0x12e]);
		c.test(rcx, rcx);
		c.je(missing);
		c.mov(rdx, __qword_ptr[rax + 0xb0]);
		c.shl(rcx, 4);
		c.xor(ebx, ebx);
		c.Label(ref loop);
		if (search.Stores)
		{
			c.mov(__dword_ptr[r14 + 0x10], 0);
		}
		c.cmp(__qword_ptr[rdx + rbx], rsi);
		if (search.SkipsComparison)
		{
			c.jmp(found);
		}
		else if (search.IsInverted)
		{
			c.jne(found);
		}
		else
		{
			c.je(found);
		}
		c.add(rbx, 0x10);
		c.cmp(rcx, rbx);
		c.jne(loop);
		c.Label(ref missing);
		c.mov(edx, search.SlowSlot);
		c.mov(rdi, r14);
		if (search.UsesOtherObject)
		{
			c.mov(rdi, __qword_ptr[r14 + 0x28]);
		}
		c.call(search.SlowPath);
		c.jmp(end);
		c.Label(ref found);
		if (search.IsUnsigned)
		{
			c.mov(ecx, __dword_ptr[rdx + rbx + search.StartOffset]);
		}
		else
		{
			c.movsxd(rcx, __dword_ptr[rdx + rbx + search.StartOffset]);
		}
		c.shl(rcx, search.EntryShift);
		c.add(rax, rcx);
		c.add(rax, search.Table + (Slot * 16));
		c.Label(ref end);
		c.mov(rcx, __qword_ptr[rax]);
		c.mov(rsi, __qword_ptr[rax + 8]);
		c.mov(rdi, r14);
		c.call(rcx);
		c.add(rsp, 8);
		c.pop(rbx);
		c.pop(r14);
		c.ret();
	}

	/// <summary>
	/// The function that MSVC makes: <c>Invoke(slot, interface, object)</c>.
	/// </summary>
	private static void SearchAndCall(Assembler c, bool hasTwoCalls, int table)
	{
		Label loop = c.CreateLabel();
		Label found = c.CreateLabel();
		Label missing = c.CreateLabel();
		Label end = c.CreateLabel();
		c.push(rbx);
		c.sub(rsp, 0x20);
		c.mov(rbx, r8);
		c.xor(eax, eax);
		c.movzx(r8d, cx);
		c.mov(r11, __qword_ptr[rbx]);
		c.movzx(r9d, __word_ptr[r11 + 0x12e]);
		c.cmp(ax, r9w);
		c.jae(missing);
		c.mov(r10, __qword_ptr[r11 + 0xb0]);
		c.Label(ref loop);
		c.movzx(ecx, ax);
		c.add(rcx, rcx);
		c.cmp(__qword_ptr[r10 + (rcx * 8)], rdx);
		c.je(found);
		c.inc(ax);
		c.cmp(ax, r9w);
		c.jb(loop);
		c.Label(ref missing);
		c.mov(rcx, rbx);
		c.call(SlowPath);
		c.Label(ref end);
		c.mov(rcx, rbx);
		c.mov(r8, __qword_ptr[rax]);
		c.mov(rdx, __qword_ptr[rax + 8]);
		c.add(rsp, 0x20);
		c.pop(rbx);
		c.jmp(r8);
		c.Label(ref found);
		c.movzx(edx, ax);
		c.add(rdx, rdx);
		c.mov(eax, __dword_ptr[r10 + (rdx * 8) + 8]);
		c.add(eax, r8d);
		c.cdqe();
		c.shl(rax, 4);
		c.add(rax, table);
		c.add(rax, r11);
		if (!hasTwoCalls)
		{
			c.jmp(end);
			return;
		}
		c.mov(rcx, rbx);
		c.mov(r8, __qword_ptr[rax]);
		c.mov(rdx, __qword_ptr[rax + 8]);
		c.add(rsp, 0x20);
		c.pop(rbx);
		c.jmp(r8);
	}

	/// <summary>
	/// Calls the function for <c>this</c>.
	/// </summary>
	private void CallFunction(Assembler c, bool isTailCall)
	{
		c.push(rbx);
		c.sub(rsp, 0x20);
		c.mov(rbx, rcx);
		windows.LoadMetadata(c, [walk.Owner]);
		LifterHarness.LoadGlobal(c, rdx, windows.Binary.GetSlot(walk.Owner));
		c.mov(r8, rbx);
		c.mov(ecx, Slot);
		if (!isTailCall)
		{
			c.call(Function);
		}
		c.add(rsp, 0x20);
		c.pop(rbx);
		if (isTailCall)
		{
			c.jmp(Function);
		}
		else
		{
			c.ret();
		}
	}

	/// <summary>
	/// What can be wrong in a search.
	/// </summary>
	private sealed record Search
	{
		public int SlowSlot { get; init; } = Slot;
		public ulong SlowPath { get; init; } = InterfaceLookupTests.SlowPath;
		public int Table { get; init; } = 312;
		public byte EntryShift { get; init; } = 4;
		public int StartOffset { get; init; } = 8;
		public bool IsUnsigned { get; init; }
		public bool UsesOtherObject { get; init; }
		public bool SkipsComparison { get; init; }
		public bool IsInverted { get; init; }
		public bool Stores { get; init; }
	}

	/// <summary>
	/// The unwind information of the function.
	/// </summary>
	private sealed class FunctionTable : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = address >= Function && address < Function + FunctionSize ? new UnwindEntry([new CodeRange(Function, FunctionSize)], false) : null;
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}
}
