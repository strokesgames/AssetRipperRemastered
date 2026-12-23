using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;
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

	private LifterHarness harness = new(NativePlatform.Windows);
	private SyntheticImage image = new(NativePlatform.Windows, 0x180000000);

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

	[Test]
	public async Task ACopyForArm64HasItsOwnFlag()
	{
		harness = new(NativePlatform.Arm64);
		image = new(NativePlatform.Arm64, 0x180000000);
		AddArm64Function(Method, c => Assemble(c, Flag, Flag, Callee, 5));
		AddArm64Function(Copy, c => Assemble(c, Flag + 0x2001, Flag + 0x2001, OtherCallee, 5));
		AddArm64Function(Callee, c => Assemble(c, Flag + 2, Flag + 2, 0x180024000, 6));
		AddArm64Function(OtherCallee, c => Assemble(c, Flag + 3, Flag + 3, 0x180024000, 6));

		await Assert.That(Find().SequenceEqual([Method])).IsTrue();
	}

	[Test]
	[Arguments("another number", Flag, Flag, Callee, 6)]
	[Arguments("another function", Flag, Flag, OtherCallee, 5)]
	[Arguments("one variable for two", Flag + 1, Flag + 2, Callee, 5)]
	[Arguments("two pages for one variable", Flag, Flag + 0x1000, Callee, 5)]
	public async Task EveryDifferenceCountsOnArm64(string name, ulong flag, ulong otherFlag, ulong callee, int number)
	{
		harness = new(NativePlatform.Arm64);
		image = new(NativePlatform.Arm64, 0x180000000);
		AddArm64Function(Method, c => Assemble(c, Flag, Flag, Callee, 5));
		AddArm64Function(Copy, c => Assemble(c, flag, otherFlag, callee, number));
		AddArm64Function(Callee, c => Assemble(c, Flag, Flag, 0x180024000, 6));
		AddArm64Function(OtherCallee, c => Assemble(c, Flag, Flag, 0x180024000, 7));

		await Assert.That(Find()).IsEmpty().Because(name);
	}

	/// <summary>
	/// Two functions may only have different addresses in a register if they use them for a variable of one byte.
	/// </summary>
	[Test]
	public async Task AnAddressOnArm64MayOnlyDifferForAFlag()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Ldrb(0, 8).Ret())).IsTrue();
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Ldr(0, 8).Ret())).IsFalse().Because("it reads more than a byte");
			await Assert.That(IsCopy((c, v) => c.Page(0, v).Ret())).IsFalse().Because("it returns the address");
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Add(0, 8, 0).Ret())).IsFalse().Because("it calculates with the address");
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Mov(0, 8).Ret())).IsFalse().Because("it copies the address");
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Str(8, 0).Ret())).IsFalse().Because("it stores the address");
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Strb(8, 8).Ret())).IsFalse().Because("it stores a part of the address");
			await Assert.That(IsCopy((c, v) => c.Page(0, v).B(0x180024000))).IsFalse().Because("it passes the address on");
			await Assert.That(IsCopy((c, v) => c.Page(8, v).Cbz(1, "end").MovImmediate(8, 0).Label("end").Mov(0, 8).Ret())).IsFalse().Because("one way still has the address");
			await Assert.That(IsCopy((c, v) => c.Page(8, v).MovImmediate(8, 0).Mov(0, 8).Ret())).IsTrue().Because("the address is gone");
			await Assert.That(IsCopy((c, v) => c.Enter().Page(19, v).Ldrb(0, 19).Leave().Mov(0, 19).Ret())).IsTrue().Because("the register has its old value again");
			await Assert.That(IsCopy((c, v) => c.Enter().Page(9, v).Bl(0x180024000).Mov(0, 9).Leave().Ret())).IsFalse().Because("nobody knows what is in x9 after a call");
		}

		bool IsCopy(Action<Arm64Assembler, ulong> assemble)
		{
			harness = new(NativePlatform.Arm64);
			image = new(NativePlatform.Arm64, 0x180000000);
			AddArm64Function(Method, c => assemble(c, Flag));
			AddArm64Function(Copy, c => assemble(c, Flag + 0x2000));
			return Find().SequenceEqual([Method]);
		}
	}

	private static void Assemble(Arm64Assembler c, ulong flag, ulong otherFlag, ulong callee, int number)
	{
		c.Enter().Mov(19, 0).Page(8, flag).Ldrb(8, 8, (int)(flag & 0xFFF)).TestBit(8, 0, true, "set")
			.MovImmediate(8, 1).Page(9, otherFlag).Strb(8, 9, (int)(otherFlag & 0xFFF))
			.Label("set").MovImmediate(0, number).Bl(callee).StrW(0, 19, 16).Leave().Ret();
	}

	private void AddArm64Function(ulong address, Action<Arm64Assembler> assemble)
	{
		Arm64Assembler assembler = new(address);
		assemble(assembler);
		byte[] bytes = new byte[FunctionSize];
		assembler.ToArray().CopyTo(bytes, 0);
		image.Add(address, bytes, true);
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
