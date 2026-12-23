using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Functions that repeat the code of a method.
/// </summary>
internal class CodeCopiesTests
{
	private const ulong Method = 0x180020000;
	private const ulong Copy = 0x180021000;
	private const ulong Callee = 0x180022000;
	private const ulong OtherCallee = 0x180023000;
	private const ulong Flag = 0x180030000;
	private const int FunctionSize = 0x80;

	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly SyntheticImage image = new(NativePlatform.Windows, 0x180000000);

	[Test]
	public async Task ACopyHasItsOwnFlag()
	{
		AddFunction(Method, c => Assemble(c, Flag, Callee, 5));
		AddFunction(Copy, c => Assemble(c, Flag + 1, Callee, 5));

		await Assert.That(Find().SequenceEqual([Method])).IsTrue();
	}

	[Test]
	public async Task ACopyCanCallAnotherCopy()
	{
		AddFunction(Method, c => Assemble(c, Flag, Callee, 5));
		AddFunction(Copy, c => Assemble(c, Flag, OtherCallee, 5));
		AddFunction(Callee, c => Assemble(c, Flag + 2, 0x180024000, 6));
		AddFunction(OtherCallee, c => Assemble(c, Flag + 3, 0x180024000, 6));

		await Assert.That(Find().SequenceEqual([Method])).IsTrue();
	}

	[Test]
	[Arguments("another number", Flag, Callee, 6, 0x10)]
	[Arguments("another function", Flag, OtherCallee, 5, 0x10)]
	[Arguments("another field", Flag, Callee, 5, 0x18)]
	public async Task EveryDifferenceCounts(string name, ulong flag, ulong callee, int number, int offset)
	{
		AddFunction(Method, c => Assemble(c, Flag, Callee, 5));
		AddFunction(Copy, c => Assemble(c, flag, callee, number, offset));
		AddFunction(Callee, c => Assemble(c, Flag, 0x180024000, 6));
		AddFunction(OtherCallee, c => Assemble(c, Flag, 0x180024000, 7));

		await Assert.That(Find()).IsEmpty().Because(name);
	}

	/// <summary>
	/// The code reads one variable and writes another one, where the method uses the same one twice.
	/// </summary>
	[Test]
	[Arguments(Flag + 1, Flag + 2)]
	[Arguments(Flag, Flag + 1)]
	[Arguments(Flag + 1, Flag)]
	public async Task AFlagCannotStandForTwo(ulong read, ulong written)
	{
		AddFunction(Method, c => Assemble(c, Flag, Callee, 5));
		AddFunction(Copy, c => Assemble(c, read, Callee, 5, 0x10, written));

		await Assert.That(Find()).IsEmpty();
	}

	[Test]
	public async Task AVariableOfMoreThanAByteIsTheSameOne()
	{
		AddFunction(Method, c => Return(c, Flag));
		AddFunction(Copy, c => Return(c, Flag + 8));

		await Assert.That(Find()).IsEmpty();

		static void Return(Assembler c, ulong variable)
		{
			LifterHarness.LoadGlobal(c, rax, variable);
			c.ret();
		}
	}

	private static void Assemble(Assembler c, ulong flag, ulong callee, int number, int offset = 0x10, ulong? otherFlag = null)
	{
		Label isSet = c.CreateLabel();
		c.push(rbx);
		c.sub(rsp, 0x20);
		c.mov(rbx, rcx);
		c.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, LifterHarness.Global(flag), 0));
		c.jne(isSet);
		c.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, LifterHarness.Global(otherFlag ?? flag), 1));
		c.Label(ref isSet);
		c.mov(ecx, number);
		c.call(callee);
		c.mov(__dword_ptr[rbx + offset], eax);
		c.add(rsp, 0x20);
		c.pop(rbx);
		c.ret();
	}

	private void AddFunction(ulong address, Action<Assembler> assemble)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		byte[] bytes = new byte[FunctionSize];
		bytes.AsSpan().Fill(0xCC);
		stream.ToArray().CopyTo(bytes, 0);
		image.Add(address, bytes, true);
	}

	private ImmutableArray<ulong> Find()
	{
		LifterServices services = harness.Services with { Image = image, Methods = new SingleMethod(harness.Binary) };
		return new CodeCopies(services, new FunctionTable(), EngineLimits.Default).Find(Copy);
	}

	/// <summary>
	/// The methods of the sample, of which only one is searched.
	/// </summary>
	private sealed class SingleMethod(IGameMethods methods) : IGameMethods
	{
		public ImmutableArray<ulong> Addresses => [Method];

		public ulong? GetAddress(ManagedMethod method)
		{
			return methods.GetAddress(method);
		}

		public GenericInstances? FindInstances(ManagedMethod method)
		{
			return methods.FindInstances(method);
		}

		public ImmutableArray<ManagedMethod> GetOwners(ulong address)
		{
			return methods.GetOwners(address);
		}

		public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
		{
			return methods.FindVirtualMethod(type, slot);
		}

		public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
		{
			return methods.FindInterfaceMethod(interfaceType, slot);
		}
	}

	/// <summary>
	/// Every function starts at a multiple of its largest size.
	/// </summary>
	private sealed class FunctionTable : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			ulong start = address / 0x1000 * 0x1000;
			entry = address < start + FunctionSize ? new UnwindEntry([new CodeRange(start, FunctionSize)], false) : null;
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}
}
