using Iced.Intel;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Runs single instructions on the processor of this computer, to compare them with the emulated one.
/// </summary>
/// <remarks>
/// The tests assemble every instruction themselves. No code of a game ever runs here.
/// </remarks>
internal sealed class RealProcessor : IDisposable
{
	private const int PageSize = 0x1000;
	private const int TotalSize = PageSize * 3;
	private const int FlagsOffset = 0x80;
	private const int VectorsOffset = 0x90;
	private const int StackOffset = 0x200;
	private const int InterruptFlag = 0x202;
	private const ulong Start = 0x30000000;

	private readonly IntPtr memory;

	/// <summary>
	/// The address of a page that instructions can use.
	/// </summary>
	public static ulong DataAddress => Start + PageSize;

	/// <summary>
	/// The size of that page.
	/// </summary>
	public static int DataSize => PageSize;

	/// <summary>
	/// Whether this computer can run the instructions.
	/// </summary>
	public static bool IsSupported => RuntimeInformation.ProcessArchitecture is Architecture.X64 && VectorInstructions.IsSupported && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());

	/// <summary>
	/// The page that instructions can use. It changes while they run.
	/// </summary>
	public byte[] Data { get; } = new byte[PageSize];

	/// <summary>
	/// Takes memory for the instructions and what they work with.
	/// </summary>
	public RealProcessor()
	{
		memory = OperatingSystem.IsWindows() ? VirtualAlloc((IntPtr)Start, TotalSize, 0x3000, 0x40) : MapMemory((IntPtr)Start, TotalSize, 7, 0x100022, -1, 0);
		if (memory != (IntPtr)Start)
		{
			Dispose();
			throw new InvalidOperationException("The memory at the wanted address is not free.");
		}
	}

	/// <summary>
	/// Runs one instruction.
	/// </summary>
	/// <param name="instruction">The instruction.</param>
	/// <param name="registers">The registers for whole numbers, except the one for the stack. They change.</param>
	/// <param name="vectors">The registers with 16 bytes. They change.</param>
	/// <param name="flags">The flags. They change.</param>
	public void Run(in Instruction instruction, ulong[] registers, Vector128<byte>[] vectors, ref ProcessorFlags flags)
	{
		AssemblerRegister64[] all = [rax, rcx, rdx, rbx, rsp, rbp, rsi, rdi, r8, r9, r10, r11, r12, r13, r14, r15];
		AssemblerRegisterXMM[] wide = [xmm0, xmm1, xmm2, xmm3, xmm4, xmm5, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15];
		AssemblerRegister64[] kept = [rbx, rbp, rsi, rdi, r12, r13, r14, r15];
		const int Space = 0xA8;
		Assembler code = new(64);
		foreach (AssemblerRegister64 register in kept)
		{
			code.push(register);
		}
		code.sub(rsp, Space);
		for (int i = 6; i < wide.Length; i++)
		{
			code.movups(__xmmword_ptr[rsp + (i - 6) * 16], wide[i]);
		}
		code.mov(__qword_ptr[Start + StackOffset], rsp);
		for (int i = 0; i < wide.Length; i++)
		{
			code.movups(wide[i], __xmmword_ptr[Start + VectorsOffset + (ulong)i * 16]);
		}
		code.push(__qword_ptr[Start + FlagsOffset]);
		code.popfq();
		for (int i = 0; i < all.Length; i++)
		{
			if (all[i] != rsp)
			{
				code.mov(all[i], __qword_ptr[Start + (ulong)i * 8]);
			}
		}
		code.AddInstruction(instruction);
		for (int i = 0; i < all.Length; i++)
		{
			if (all[i] != rsp)
			{
				code.mov(__qword_ptr[Start + (ulong)i * 8], all[i]);
			}
		}
		code.mov(rsp, __qword_ptr[Start + StackOffset]);
		code.pushfq();
		code.pop(__qword_ptr[Start + FlagsOffset]);
		for (int i = 0; i < wide.Length; i++)
		{
			code.movups(__xmmword_ptr[Start + VectorsOffset + (ulong)i * 16], wide[i]);
		}
		for (int i = 6; i < wide.Length; i++)
		{
			code.movups(wide[i], __xmmword_ptr[rsp + (i - 6) * 16]);
		}
		code.add(rsp, Space);
		foreach (AssemblerRegister64 register in kept.Reverse())
		{
			code.pop(register);
		}
		code.cld();
		code.ret();
		using MemoryStream stream = new();
		code.Assemble(new StreamCodeWriter(stream), Start + PageSize * 2);
		Marshal.Copy(stream.ToArray(), 0, memory + PageSize * 2, (int)stream.Length);

		byte[] state = new byte[StackOffset];
		MemoryMarshal.AsBytes(registers.AsSpan()).CopyTo(state);
		MemoryMarshal.AsBytes(vectors.AsSpan()).CopyTo(state.AsSpan(VectorsOffset));
		BitConverter.TryWriteBytes(state.AsSpan(FlagsOffset), InterruptFlag | (ulong)flags);
		Marshal.Copy(state, 0, memory, state.Length);
		Marshal.Copy(Data, 0, memory + PageSize, PageSize);
		Marshal.GetDelegateForFunctionPointer<Snippet>(memory + PageSize * 2).Invoke();
		Marshal.Copy(memory + PageSize, Data, 0, PageSize);
		Marshal.Copy(memory, state, 0, state.Length);
		MemoryMarshal.Cast<byte, ulong>(state.AsSpan(0, FlagsOffset)).CopyTo(registers);
		MemoryMarshal.Cast<byte, Vector128<byte>>(state.AsSpan(VectorsOffset, vectors.Length * Vector128<byte>.Count)).CopyTo(vectors);
		flags = (ProcessorFlags)BitConverter.ToInt32(state, FlagsOffset) & ProcessorFlags.All;
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		if (OperatingSystem.IsWindows())
		{
			VirtualFree(memory, 0, 0x8000);
		}
		else
		{
			_ = UnmapMemory(memory, TotalSize);
		}
	}

	private delegate void Snippet();

	[DllImport("kernel32")]
	private static extern IntPtr VirtualAlloc(IntPtr address, nint size, int kind, int protection);

	[DllImport("kernel32")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool VirtualFree(IntPtr address, nint size, int kind);

	[DllImport("libc", EntryPoint = "mmap")]
	private static extern IntPtr MapMemory(IntPtr address, nint size, int protection, int flags, int file, nint offset);

	[DllImport("libc", EntryPoint = "munmap")]
	private static extern int UnmapMemory(IntPtr address, nint size);
}
