using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// What the shared parts of the lifter ask an instruction of x86-64.
/// </summary>
internal class X86InstructionTests
{
	private const ulong Address = 0x180001000;

	[Test]
	public async Task ReaderGivesNothingForBytesThatAreNoInstruction()
	{
		ImmutableArray<byte> code = [0x06, 0xC3];
		InstructionReader reader = InstructionReader.Create(NativeProcessor.X64, code, Address);

		using (Assert.Multiple())
		{
			await Assert.That(reader.Read(Address)).IsNull();
			await Assert.That(reader.Read(Address + 1)?.IsPlainReturn).IsTrue();
			await Assert.That(reader.Read(Address + 1)?.NextIP).IsEqualTo(Address + 2);
		}
	}

	[Test]
	public async Task OnlyMovesOfWholeRegistersAreCopies()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Assemble(c => c.mov(rbx, rax)).TryGetCopy(out _, out _)).IsTrue();
			await Assert.That(Assemble(c => c.mov(ebx, eax)).TryGetCopy(out _, out _)).IsFalse();
			await Assert.That(Assemble(c => c.mov(rbx, __[rax])).TryGetCopy(out _, out _)).IsFalse();
			await Assert.That(Assemble(c => c.lea(rbx, __[rax])).TryGetCopy(out _, out _)).IsFalse();
		}
	}

	[Test]
	public async Task WritingAPartOfARegisterChangesIt()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Assemble(c => c.mov(bl, 1)).Writes(Register.RBX)).IsTrue();
			await Assert.That(Assemble(c => c.mov(bl, 1)).Writes(Register.RAX)).IsFalse();
			await Assert.That(Assemble(c => c.movss(xmm3, __dword_ptr[rax])).Writes(Register.XMM3)).IsTrue();
			await Assert.That(Assemble(c => c.movss(xmm3, __dword_ptr[rax])).Writes(Register.RBX)).IsFalse();
			await Assert.That(Assemble(c => c.push(rax)).Writes(Register.RSP)).IsTrue();
			await Assert.That(Assemble(c => c.cmove(rax, rbx)).ChosenRegister).IsEqualTo(Register.RAX);
			await Assert.That(Assemble(c => c.cmove(eax, ebx)).ChosenRegister).IsNull();
		}
	}

	[Test]
	public async Task InstructionsKnowWhatTheyDoToMemory()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Assemble(c => c.mov(__qword_ptr[rax], rbx)).MayStore).IsTrue();
			await Assert.That(Assemble(c => c.mov(__qword_ptr[rax], rbx)).HasEffect).IsTrue();
			await Assert.That(Assemble(c => c.mov(__qword_ptr[rsp + 8], rbx)).HasEffect).IsFalse().Because("it is the stack");
			await Assert.That(Assemble(c => c.cmp(__qword_ptr[rax], rbx)).MayStore).IsFalse();
			await Assert.That(Assemble(c => c.mov(rbx, __qword_ptr[rax])).IsMove).IsFalse();
			await Assert.That(Assemble(c => c.mov(rbx, rax)).IsMove).IsTrue();
			await Assert.That(Assemble(c => c.idiv(ecx)).HasEffect).IsTrue();
			await Assert.That(Assemble(c => c.idiv(ecx)).IsDivision).IsTrue();
			await Assert.That(Assemble(c => c.@lock.or(__dword_ptr[rsp], 0)).IsAtomic).IsTrue();
		}
	}

	private static NativeInstruction Assemble(Action<Assembler> write)
	{
		Assembler assembler = new(64);
		write(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), Address);
		return InstructionReader.Create(NativeProcessor.X64, [.. stream.ToArray()], Address).Read(Address)!;
	}
}
