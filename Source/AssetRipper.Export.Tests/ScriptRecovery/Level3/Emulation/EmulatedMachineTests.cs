using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Runs small functions of a library that the tests make themselves.
/// </summary>
internal class EmulatedMachineTests
{
	private const long Budget = 1000;
	private const ulong Exception = 0x1234;

	private readonly TestLibrary library = new();

	/// <summary>
	/// The first four arguments are in registers and the others on the stack, behind the space for those four.
	/// </summary>
	[Test]
	public async Task FunctionsGetTheirArguments()
	{
		int function = library.AddFunction(a =>
		{
			a.lea(rax, __[rcx + rdx * 2]);
			a.sub(rax, r9);
			a.add(rax, __qword_ptr[rsp + 0x28]);
			a.ret();
		});
		EmulatedMachine machine = CreateMachine();
		ulong result = machine.Call(TestLibrary.Base + (uint)function, (100UL, false), (10UL, false), (0UL, false), (7UL, false), (1000UL, false));
		await Assert.That(result).IsEqualTo(1113UL);
	}

	/// <summary>
	/// A loop that never ends does not keep the test busy forever.
	/// </summary>
	[Test]
	public async Task EndlessLoopUsesUpTheBudget()
	{
		int function = library.AddFunction(a =>
		{
			Label start = a.CreateLabel();
			a.Label(ref start);
			a.jmp(start);
		});
		EmulatedMachine machine = CreateMachine();
		await Assert.That(() => machine.Call(TestLibrary.Base + (uint)function)).Throws<BudgetException>();
	}

	/// <summary>
	/// The registers that a caller counts on come back after an exception, and the function goes on where its handler says.
	/// </summary>
	[Test]
	public async Task HandlerCatchesAnException()
	{
		int thrower = library.AddFunction(a => a.ret());
		int function = AddFunctionWithHandler(thrower);
		EmulatedMachine machine = CreateMachine();
		machine.Replace(TestLibrary.Base + (uint)thrower, new NativeFunction("throws", _ => throw new ManagedException(Exception)));
		await Assert.That(machine.Call(TestLibrary.Base + (uint)function)).IsEqualTo(Exception + 1);
	}

	/// <summary>
	/// A function can throw in place of its code, before it has set its frame pointer. The register is still the one of the caller then.
	/// </summary>
	[Test]
	public async Task ReplacedFunctionWithAFramePointerCanThrow()
	{
		const int Rbp = 5;
		int thrower = library.AddFunction(a =>
		{
			a.sub(rsp, 0x28);
			a.lea(rbp, __[rsp + 16]);
			a.add(rsp, 0x28);
			a.ret();
		});
		library.Describe(thrower, 14, 0x28, framePointer: Rbp);
		int function = AddFunctionWithHandler(thrower);
		EmulatedMachine machine = CreateMachine();
		machine.Processor.Registers[Rbp] = 0;
		machine.Replace(TestLibrary.Base + (uint)thrower, new NativeFunction("throws", _ => throw new ManagedException(Exception)));
		await Assert.That(machine.Call(TestLibrary.Base + (uint)function)).IsEqualTo(Exception + 1);
	}

	/// <summary>
	/// Without an exception the handler does not run.
	/// </summary>
	[Test]
	public async Task HandlerDoesNothingWithoutAnException()
	{
		int thrower = library.AddFunction(a => a.ret());
		int function = AddFunctionWithHandler(thrower);
		EmulatedMachine machine = CreateMachine();
		await Assert.That(machine.Call(TestLibrary.Base + (uint)function)).IsEqualTo(5UL);
	}

	/// <summary>
	/// An exception that nobody catches leaves the machine, and the registers are as before the call.
	/// </summary>
	[Test]
	public async Task ExceptionWithoutAHandlerLeavesTheMachine()
	{
		int thrower = library.AddFunction(a => a.ret());
		int function = library.AddFunction(a =>
		{
			a.sub(rsp, 0x28);
			a.call(TestLibrary.Base + (uint)thrower);
			a.nop();
			a.add(rsp, 0x28);
			a.ret();
		});
		library.Describe(function, 16, 0x28);
		EmulatedMachine machine = CreateMachine();
		machine.Replace(TestLibrary.Base + (uint)thrower, new NativeFunction("throws", _ => throw new ManagedException(Exception)));
		ulong stack = machine.Processor.Registers[EmulatedProcessor.Rsp];
		ManagedException? thrown = null;
		try
		{
			machine.Call(TestLibrary.Base + (uint)function);
		}
		catch (ManagedException exception)
		{
			thrown = exception;
		}
		using (Assert.Multiple())
		{
			await Assert.That(thrown?.Address).IsEqualTo(Exception);
			await Assert.That(machine.Processor.Registers[EmulatedProcessor.Rsp]).IsEqualTo(stack);
		}
	}

	/// <summary>
	/// Code that leads to a place without code ends the run and does not go on somehow.
	/// </summary>
	[Test]
	public async Task JumpToNowhereEndsTheRun()
	{
		int function = library.AddFunction(a =>
		{
			a.xor(eax, eax);
			a.jmp(rax);
		});
		EmulatedMachine machine = CreateMachine();
		await Assert.That(() => machine.Call(TestLibrary.Base + (uint)function)).Throws<NotPossibleException>();
	}

	/// <summary>
	/// Functions of the C library save the rules for rounding, ask for the usual ones and put the old ones back.
	/// </summary>
	[Test]
	public async Task UsualRulesForRoundingAreFine()
	{
		int function = AddFunctionWithRounding(0x1F80);
		EmulatedMachine machine = CreateMachine();
		await Assert.That(machine.Call(TestLibrary.Base + (uint)function)).IsEqualTo(0x1F80UL);
	}

	/// <summary>
	/// With other rules every calculation could have another result, so the run ends.
	/// </summary>
	[Test]
	public async Task OtherRulesForRoundingEndTheRun()
	{
		int function = AddFunctionWithRounding(0x7F80);
		EmulatedMachine machine = CreateMachine();
		await Assert.That(() => machine.Call(TestLibrary.Base + (uint)function)).Throws<NotPossibleException>();
	}

	private int AddFunctionWithRounding(int rules)
	{
		return library.AddFunction(a =>
		{
			a.stmxcsr(__dword_ptr[rsp + 8]);
			a.mov(eax, __dword_ptr[rsp + 8]);
			a.or(eax, rules);
			a.mov(__dword_ptr[rsp + 16], eax);
			a.ldmxcsr(__dword_ptr[rsp + 16]);
			a.ldmxcsr(__dword_ptr[rsp + 8]);
			a.ret();
		});
	}

	private EmulatedMachine CreateMachine()
	{
		Skip.Unless(VectorInstructions.IsSupported, "Needs an x86-64 processor.");
		EmulatedMachine machine = new(library.Create());
		machine.Budget = Budget;
		return machine;
	}

	/// <summary>
	/// Adds a function that calls another one in a <c>try</c> block. The <c>catch</c> block keeps the exception object, and the function returns it plus one.
	/// Without an exception it returns 5.
	/// </summary>
	private int AddFunctionWithHandler(int called)
	{
		const int Space = 0x38;
		const int ObjectOffset = 0x28;
		const int ResultOffset = 0x20;
		int function = library.AddFunction(a =>
		{
			Label next = a.CreateLabel();
			Label end = a.CreateLabel();
			a.sub(rsp, Space);
			a.call(TestLibrary.Base + (uint)called);
			a.nop();
			a.mov(eax, 5);
			a.jmp(end);
			a.Label(ref next);
			a.mov(rax, __qword_ptr[rsp + ResultOffset]);
			a.inc(rax);
			a.Label(ref end);
			a.add(rsp, Space);
			a.ret();
		});
		// sub: 4 bytes, call: 5, nop: 1, mov: 5, jmp: 2
		const int CallOffset = 4;
		const int NopOffset = 9;
		const int NextOffset = 17;
		int block = library.AddFunction(a =>
		{
			a.mov(rax, __qword_ptr[rdx + ObjectOffset]);
			a.mov(rax, __qword_ptr[rax]);
			a.mov(__qword_ptr[rdx + ResultOffset], rax);
			a.mov(rax, TestLibrary.Base + (uint)(function + NextOffset));
			a.ret();
		});
		int handler = library.AddFunction(a => a.int3());
		int cleanups = library.AddNumbers(-1, 0, -1, 0);
		// The block catches everything and gets the address of the object.
		int catches = library.AddNumbers(8, 0, ObjectOffset, block, Space);
		int blocks = library.AddNumbers(0, 0, 1, 1, catches);
		int states = library.AddNumbers(function, -1, function + CallOffset, 0, function + NopOffset + 1, -1, block, 1);
		int table = library.AddNumbers(0x19930522, 2, cleanups, 1, blocks, 4, states, 0, 0, 1);
		library.Describe(function, 40, Space, handler, table);
		return function;
	}
}
