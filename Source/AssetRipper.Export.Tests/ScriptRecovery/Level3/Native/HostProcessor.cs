using Iced.Intel;
using System.Runtime.InteropServices;
using static Iced.Intel.AssemblerRegisters;

// The generated marshalling code would need unsafe code, which this project does not allow.
#pragma warning disable SYSLIB1054

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Runs a few instructions on the processor of the machine, with given registers, flags and memory.
/// </summary>
/// <remarks>
/// Only instructions that a test assembles itself are ever run. <c>r15</c> holds the address of the values and <c>rsp</c> that of the
/// stack, so instructions under test must leave both alone, except for a push that a pop undoes. <c>r14</c> points to the memory.
/// </remarks>
internal sealed class HostProcessor : IDisposable
{
	/// <summary>
	/// The number of bytes that <c>r14</c> points to.
	/// </summary>
	public const int MemorySize = 64;

	/// <summary>
	/// The flags that can be set and read, by their position in the flags register.
	/// </summary>
	public const ulong CarryFlag = 1 << 0;
	public const ulong ParityFlag = 1 << 2;
	public const ulong ZeroFlag = 1 << 6;
	public const ulong SignFlag = 1 << 7;
	public const ulong OverflowFlag = 1 << 11;

	private const int GeneralOffset = 0;
	private const int VectorOffset = 0x80;
	private const int FlagsOffset = 0x180;
	private const int MemoryOffset = 0x1C0;
	private const int ValuesSize = MemoryOffset + MemorySize;
	private const int SavedVectors = 10;
	private const int SavedSize = SavedVectors * 16 + 8;
	private const int CodeSize = 0x1000;
	private const uint CommitAndReserve = 0x3000;
	private const uint Release = 0x8000;
	private const uint ReadWriteExecute = 0x40;
	private const uint ReadWrite = 0x04;
	private const ulong AlwaysSet = 0x202;

	private readonly nint code;
	private readonly nint values;
	private readonly Routine routine;

	/// <summary>
	/// Whether the machine can run the instructions: they are called like a function on 64-bit Windows.
	/// </summary>
	public static bool IsAvailable => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture is Architecture.X64;

	/// <summary>
	/// Prepares some instructions.
	/// </summary>
	public HostProcessor(Action<Assembler> assemble)
	{
		Assembler assembler = new(64);
		Assemble(assembler, assemble);
		using MemoryStream stream = new();
		code = VirtualAlloc(0, CodeSize, CommitAndReserve, ReadWriteExecute);
		assembler.Assemble(new StreamCodeWriter(stream), (ulong)code);
		byte[] bytes = stream.ToArray();
		Marshal.Copy(bytes, 0, code, bytes.Length);
		// The instructions for aligned memory need 16 bytes.
		values = VirtualAlloc(0, ValuesSize, CommitAndReserve, ReadWrite);
		routine = Marshal.GetDelegateForFunctionPointer<Routine>(code);
	}

	/// <summary>
	/// Runs the instructions once and replaces the values by those afterwards.
	/// </summary>
	public void Run(HostValues input)
	{
		input.General[14] = (ulong)(values + MemoryOffset);
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			Marshal.WriteInt64(values + GeneralOffset + i * 8, unchecked((long)input.General[i]));
			Marshal.WriteInt64(values + VectorOffset + i * 16, unchecked((long)(ulong)(input.Vectors[i] & ulong.MaxValue)));
			Marshal.WriteInt64(values + VectorOffset + i * 16 + 8, unchecked((long)(ulong)(input.Vectors[i] >> 64)));
		}
		Marshal.WriteInt64(values + FlagsOffset, unchecked((long)(input.Flags | AlwaysSet)));
		Marshal.Copy(input.Memory, 0, values + MemoryOffset, MemorySize);
		routine(values);
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			input.General[i] = unchecked((ulong)Marshal.ReadInt64(values + GeneralOffset + i * 8));
			input.Vectors[i] = unchecked((ulong)Marshal.ReadInt64(values + VectorOffset + i * 16))
				| ((UInt128)unchecked((ulong)Marshal.ReadInt64(values + VectorOffset + i * 16 + 8)) << 64);
		}
		input.Flags = unchecked((ulong)Marshal.ReadInt64(values + FlagsOffset));
		Marshal.Copy(values + MemoryOffset, input.Memory, 0, MemorySize);
	}

	public void Dispose()
	{
		VirtualFree(code, 0, Release);
		VirtualFree(values, 0, Release);
	}

	private static void Assemble(Assembler assembler, Action<Assembler> assemble)
	{
		AssemblerRegister64[] general = [rax, rcx, rdx, rbx, rsp, rbp, rsi, rdi, r8, r9, r10, r11, r12, r13, r14, r15];
		AssemblerRegisterXMM[] vectors = [xmm0, xmm1, xmm2, xmm3, xmm4, xmm5, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15];
		AssemblerRegister64[] preserved = [rbx, rbp, rsi, rdi, r12, r13, r14, r15];
		foreach (AssemblerRegister64 register in preserved)
		{
			assembler.push(register);
		}
		assembler.sub(rsp, SavedSize);
		for (int i = 0; i < SavedVectors; i++)
		{
			assembler.movups(__xmmword_ptr[rsp + i * 16], vectors[i + 6]);
		}
		assembler.mov(r15, rcx);
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			assembler.movups(vectors[i], __xmmword_ptr[r15 + VectorOffset + i * 16]);
		}
		assembler.push(__qword_ptr[r15 + FlagsOffset]);
		assembler.popfq();
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			if (general[i] != rsp && general[i] != r15)
			{
				assembler.mov(general[i], __qword_ptr[r15 + GeneralOffset + i * 8]);
			}
		}
		assemble(assembler);
		assembler.pushfq();
		assembler.pop(__qword_ptr[r15 + FlagsOffset]);
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			if (general[i] != rsp && general[i] != r15)
			{
				assembler.mov(__qword_ptr[r15 + GeneralOffset + i * 8], general[i]);
			}
			assembler.movups(__xmmword_ptr[r15 + VectorOffset + i * 16], vectors[i]);
		}
		for (int i = 0; i < SavedVectors; i++)
		{
			assembler.movups(vectors[i + 6], __xmmword_ptr[rsp + i * 16]);
		}
		assembler.add(rsp, SavedSize);
		foreach (AssemblerRegister64 register in preserved.Reverse())
		{
			assembler.pop(register);
		}
		assembler.ret();
	}

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void Routine(nint values);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protection);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool VirtualFree(nint address, nuint size, uint freeType);
}
