using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Text;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The lookup of a function in a native library and the call through its pointer are a call of the <c>extern</c> method that does the same.
/// </summary>
internal class LibraryCallTests
{
	private const ulong Resolver = 0x180030000;
	private const ulong Pointer = 0x180031000;
	private const ulong LibraryName = 0x180032000;
	private const ulong FunctionName = LibraryName + 0x40;
	private const int Request = 0x20;

	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly AddedFunctions functions;
	private readonly ManagedMethod shift;

	private SampleGame Game => harness.Game;

	public LibraryCallTests()
	{
		functions = new AddedFunctions(harness);
		shift = AddMethod("Shift", MethodAttributes.PInvokeImpl);
		AddCode(shift, new Lookup());
	}

	/// <summary><c>return Gearbox.Shift(health, 7);</c></summary>
	[Test]
	public async Task TheSameLookupIsACallOfTheMethod()
	{
		LiftedMethod lifted = harness.Lift("Unit", "GetHealth", c => Assemble(c, new Lookup(), isMethod: false));
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.Call);
			await Assert.That(call.Method).IsEqualTo(shift);
			await Assert.That(call.Evidence).IsEqualTo(CalleeEvidence.LibraryLookup);
			await Assert.That(call.Arguments[0].Kind).IsEqualTo(TermKind.Load);
			await Assert.That(call.Arguments[1]).IsSameReferenceAs(harness.Terms.Constant(7, 32));
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(harness.Terms.Result(0, 0, Game.Int32));
		}
	}

	[Test]
	public async Task AnyDifferenceMeansAnotherFunction()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(new Lookup())).IsNull();
			await Assert.That(FindReason(new Lookup { Library = LibraryName + 8 })).IsEqualTo(StubReason.ControlFlow).Because("it is in another library");
			await Assert.That(FindReason(new Lookup { Function = FunctionName + 8 })).IsEqualTo(StubReason.ControlFlow).Because("it has another name");
			await Assert.That(FindReason(new Lookup { FunctionLength = 4 })).IsEqualTo(StubReason.ControlFlow).Because("the name is shorter");
			await Assert.That(FindReason(new Lookup { Convention = 3 })).IsEqualTo(StubReason.ControlFlow).Because("it is called in another way");
			await Assert.That(FindReason(new Lookup { Exact = 1 })).IsEqualTo(StubReason.ControlFlow).Because("only the exact name is right");
			await Assert.That(FindReason(new Lookup { Convention = null })).IsEqualTo(StubReason.ControlFlow).Because("a part of the request is not known");
			await Assert.That(FindReason(new Lookup { Resolver = Resolver + 0x1000 })).IsEqualTo(StubReason.ControlFlow).Because("something else is called");
			await Assert.That(FindReason(new Lookup { Read = Pointer + 8 })).IsEqualTo(StubReason.ControlFlow).Because("the variable belongs to no method");
			await Assert.That(FindReason(new Lookup { Written = Pointer + 8 })).IsEqualTo(StubReason.ControlFlow).Because("the pointer is kept somewhere else");
			await Assert.That(FindReason(new Lookup { Inside = c => c.mov(__dword_ptr[rbx + 0x10], 1) })).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
			await Assert.That(FindReason(new Lookup { Before = c => LifterHarness.LoadGlobal(c, rax, Pointer + 8) })).IsEqualTo(StubReason.UnknownNativeFunction).Because("another pointer is called");
		}
	}

	/// <summary>
	/// If the runtime converts something, the call of the function alone is not a call of the method.
	/// </summary>
	[Test]
	public async Task AMethodThatDoesMoreIsNotKnown()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReasonWith(new Lookup { Before = c => c.inc(edx) })).IsNotNull().Because("an argument is changed");
			await Assert.That(FindReasonWith(new Lookup { Before = c => c.xchg(ecx, edx) })).IsNotNull().Because("the arguments change their places");
			await Assert.That(FindReasonWith(new Lookup { After = c => c.neg(eax) })).IsNotNull().Because("the result is changed");
			await Assert.That(FindReasonWith(new Lookup { After = c => c.mov(ecx, __dword_ptr[rax]) })).IsNotNull().Because("the result is an address");
			await Assert.That(FindReasonWith(new Lookup { Before = c => c.call(Resolver) })).IsNotNull().Because("it calls something else");
			await Assert.That(FindReasonWith(new Lookup())).IsNull();
		}

		StubReason? FindReasonWith(Lookup own)
		{
			AddCode(shift, own);
			return FindReason(new Lookup());
		}
	}

	[Test]
	public async Task TheVariableBelongsToOneExternMethod()
	{
		ManagedMethod other = AddMethod("Release", MethodAttributes.PInvokeImpl);
		AddCode(other, new Lookup { Read = Pointer + 8, Written = Pointer + 8, Function = FunctionName + 8 });
		StubReason? own = FindReason(new Lookup());
		AddCode(other, new Lookup());
		StubReason? shared = FindReason(new Lookup());
		ManagedMethod ordinary = AddMethod("Reverse", 0);
		AddCode(ordinary, new Lookup { Read = Pointer + 16, Written = Pointer + 16 });
		StubReason? ofOrdinary = FindReason(new Lookup { Read = Pointer + 16, Written = Pointer + 16 });

		using (Assert.Multiple())
		{
			await Assert.That(own).IsNull();
			await Assert.That(shared).IsEqualTo(StubReason.ControlFlow).Because("nothing says which method it is");
			await Assert.That(ofOrdinary).IsEqualTo(StubReason.ControlFlow).Because("only the code of an extern method is nothing but the call");
		}
	}

	/// <summary>
	/// <c>[DllImport("EOSSDK-Win64-Shipping", CallingConvention = CallingConvention.StdCall)]</c>
	/// </summary>
	[Test]
	public async Task ThatALibraryHasTheFunctionIsKnownEvenIfSomethingIsConverted()
	{
		functions.AddData(LibraryName, Encoding.Unicode.GetBytes("EOSSDK-Win64-Shipping"));
		functions.AddData(FunctionName, Encoding.UTF8.GetBytes("Shift\u0007Down"));
		ManagedMethod converting = AddMethod("Release", MethodAttributes.PInvokeImpl);
		AddCode(converting, new Lookup { Read = Pointer + 8, Written = Pointer + 8, Convention = 1, Exact = 1, Before = c => c.inc(edx) });
		ManagedMethod unreadable = AddMethod("Brake", MethodAttributes.PInvokeImpl);
		AddCode(unreadable, new Lookup { Read = Pointer + 16, Written = Pointer + 16, FunctionLength = 7 });
		ManagedMethod unknown = AddMethod("Steer", MethodAttributes.PInvokeImpl);
		AddCode(unknown, new Lookup { Read = Pointer + 24, Written = Pointer + 24, Convention = 9 });
		MethodLifter lifter = new(harness.Services, functions, EngineLimits.Default);

		int count = LibraryImports.Restore(harness.Services.Image, lifter.LibraryFunctions);
		ImplementationMap? own = shift.Definition.ImplementationMap;
		ImplementationMap? other = converting.Definition.ImplementationMap;

		using (Assert.Multiple())
		{
			await Assert.That(lifter.LibraryFunctions.Length).IsEqualTo(4);
			await Assert.That(count).IsEqualTo(2);
			await Assert.That(own?.Scope?.Name?.Value).IsEqualTo("EOSSDK-Win64-Shipping");
			await Assert.That(own?.Name?.Value).IsEqualTo("Shift");
			await Assert.That(own?.Attributes).IsEqualTo(ImplementationMapAttributes.CallConvStdcall);
			await Assert.That(other?.Scope).IsSameReferenceAs(own?.Scope).Because("both are in the same library");
			await Assert.That(other?.Attributes).IsEqualTo(ImplementationMapAttributes.CallConvCdecl | ImplementationMapAttributes.NoMangle);
			await Assert.That(unreadable.Definition.ImplementationMap).IsNull().Because("that is no name");
			await Assert.That(unknown.Definition.ImplementationMap).IsNull().Because("nothing is known about such a convention");
		}
	}

	private ManagedMethod AddMethod(string name, MethodAttributes attributes)
	{
		TypeDefinition gearbox = Game.Scripts.TopLevelTypes.FirstOrDefault(t => t.Name == "Gearbox") ?? Game.Scripts.AddType("Game", "Gearbox");
		MethodDefinition definition = gearbox.AddMethod(name, attributes | MethodAttributes.Static | MethodAttributes.Public, Game.Int32.Signature, Game.Int32.Signature, Game.Int32.Signature);
		ManagedMethod method = Game.Model.GetManagedMethod(definition);
		harness.Binary.AddMethod(method);
		return method;
	}

	private void AddCode(ManagedMethod method, Lookup lookup)
	{
		functions.Add(harness.Binary.GetAddress(method)!.Value, c => Assemble(c, lookup, isMethod: true));
	}

	private StubReason? FindReason(Lookup lookup)
	{
		return harness.FindReason("Unit", "GetHealth", c => Assemble(c, lookup, isMethod: false));
	}

	/// <summary>
	/// The code of <c>Shift</c>, or that of a method that calls it.
	/// </summary>
	private static void Assemble(Assembler c, Lookup lookup, bool isMethod)
	{
		Label known = c.CreateLabel();
		c.push(rbx);
		c.push(rsi);
		c.sub(rsp, 0x68);
		if (isMethod)
		{
			c.mov(ebx, ecx);
			c.mov(esi, edx);
		}
		else
		{
			c.mov(rbx, rcx);
		}
		LifterHarness.LoadGlobal(c, rax, lookup.Read);
		c.test(rax, rax);
		c.jne(known);
		c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rax, LifterHarness.Global(lookup.Library)));
		c.mov(__qword_ptr[rsp + Request + 8], 0x15);
		c.mov(__qword_ptr[rsp + Request], rax);
		c.lea(rcx, __[rsp + Request]);
		c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rax, LifterHarness.Global(lookup.Function)));
		c.mov(__qword_ptr[rsp + Request + 0x18], lookup.FunctionLength);
		c.mov(__qword_ptr[rsp + Request + 0x10], rax);
		if (lookup.Convention is { } convention)
		{
			c.mov(__dword_ptr[rsp + Request + 0x20], convention);
		}
		c.mov(__dword_ptr[rsp + Request + 0x24], 2);
		c.mov(__dword_ptr[rsp + Request + 0x28], 8);
		c.mov(__byte_ptr[rsp + Request + 0x2C], lookup.Exact);
		c.call(lookup.Resolver);
		lookup.Inside?.Invoke(c);
		c.AddInstruction(Instruction.Create(Code.Mov_rm64_r64, LifterHarness.Global(lookup.Written), rax));
		c.Label(ref known);
		if (isMethod)
		{
			c.mov(edx, esi);
			c.mov(ecx, ebx);
		}
		else
		{
			c.mov(edx, 7);
			c.mov(ecx, __dword_ptr[rbx + 0x10]);
		}
		lookup.Before?.Invoke(c);
		c.call(rax);
		lookup.After?.Invoke(c);
		c.add(rsp, 0x68);
		c.pop(rsi);
		c.pop(rbx);
		c.ret();
	}

	/// <summary>
	/// A lookup and the call behind it.
	/// </summary>
	private sealed record Lookup
	{
		public ulong Library { get; init; } = LibraryName;
		public ulong Function { get; init; } = FunctionName;
		public int FunctionLength { get; init; } = 5;
		public int? Convention { get; init; } = 2;
		public int Exact { get; init; }
		public ulong Resolver { get; init; } = LibraryCallTests.Resolver;
		public ulong Read { get; init; } = Pointer;
		public ulong Written { get; init; } = Pointer;
		public Action<Assembler>? Inside { get; init; }
		public Action<Assembler>? Before { get; init; }
		public Action<Assembler>? After { get; init; }
	}
}
