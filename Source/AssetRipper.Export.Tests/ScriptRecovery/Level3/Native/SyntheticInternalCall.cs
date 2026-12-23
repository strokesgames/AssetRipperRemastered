using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// An image with the function that creates the native part of a thread, and another function with a copy of it. The code is that of
/// Unity 2022.3 with link-time optimization, and so are the tables.
/// </summary>
internal sealed class SyntheticInternalCall : IUnwindTable
{
	public const ulong ImageBase = 0x180000000;
	public const ulong Function = ImageBase + 0x1000;
	public const ulong Caller = ImageBase + 0x1100;
	public const byte Variable = 0x38;

	private const ulong Cleanup = ImageBase + 0x1200;
	private const ulong CallerCleanup = ImageBase + 0x1240;
	private const ulong Allocate = ImageBase + 0x1280;
	private const ulong Construct = ImageBase + 0x1290;
	private const ulong Free = ImageBase + 0x12A0;
	private const ulong SetReference = ImageBase + 0x12B0;
	private const uint Tables = 0x4000;
	private const uint CallerTables = 0x4100;

	private readonly SyntheticImage image = new(NativePlatform.Windows, ImageBase);
	private readonly Dictionary<ulong, UnwindEntry> entries = [];

	/// <summary>
	/// Writes everything.
	/// </summary>
	/// <param name="difference">What is different in the caller, or null if it has an exact copy.</param>
	public SyntheticInternalCall(string? difference = null)
	{
		foreach (ulong address in (ulong[])[Allocate, Construct, Free, SetReference])
		{
			image.Add(address, [0xC3], true);
		}
		AddCleanup(Cleanup, 0x30, Free);
		AddCleanup(CallerCleanup, difference is "variable of the cleanup" ? (byte)0x40 : Variable, difference is "cleanup" ? SetReference : Free);

		Assembler function = new(64);
		function.push(rbx);
		function.sub(rsp, 0x20);
		function.mov(rbx, rcx);
		(Label start, Label end) = WriteCopy(function, rbx, 0x30, null);
		function.add(rsp, 0x20);
		function.pop(rbx);
		function.ret();
		AddFunction(Function, function, start, end, Tables, Cleanup);

		Assembler caller = new(64);
		Label isThere = caller.CreateLabel();
		caller.push(rdi);
		caller.sub(rsp, 0x20);
		caller.mov(rdi, rcx);
		caller.cmp(__qword_ptr[rdi + 0x10], 0);
		caller.jne(isThere);
		(start, end) = WriteCopy(caller, difference is "register" ? r11 : rdi, Variable, difference);
		caller.Label(ref isThere);
		caller.mov(rax, __qword_ptr[rdi + 0x10]);
		caller.add(rsp, 0x20);
		caller.pop(rdi);
		caller.ret();
		AddFunction(Caller, caller, start, end, CallerTables, CallerCleanup);
	}

	/// <summary>
	/// Creates a reader for the image.
	/// </summary>
	/// <param name="knowsFunction">Whether it knows the function of which there is a copy.</param>
	public MethodCodeReader CreateReader(bool knowsFunction = true)
	{
		return new MethodCodeReader(image, this, EngineLimits.Default, knowsFunction ? ReadFunction() : null);
	}

	public X86InternalCall? ReadFunction()
	{
		return X86InternalCall.Read(image, this, EngineLimits.Default, Function);
	}

	public UnwindLookup Find(ulong address, out UnwindEntry? entry)
	{
		return entries.TryGetValue(address, out entry) ? UnwindLookup.Found : UnwindLookup.Missing;
	}

	/// <summary>
	/// <c>thread = new NativeThread(); self.internalThread = thread; thread.state = Unstarted;</c>
	/// </summary>
	/// <returns>Where the state starts in which an exception frees the memory, and where it ends.</returns>
	private static (Label Start, Label End) WriteCopy(Assembler c, AssemblerRegister64 self, byte variable, string? difference)
	{
		Label start = c.CreateLabel();
		Label end = c.CreateLabel();
		if (difference is "jump into the copy")
		{
			c.jne(end);
		}
		c.mov(ecx, difference is "size" ? 0x30 : 0x28);
		c.call(Allocate);
		c.mov(__qword_ptr[rsp + variable], rax);
		c.mov(rcx, rax);
		c.Label(ref start);
		c.call(difference is "callee" ? Free : Construct);
		c.nop();
		c.Label(ref end);
		c.mov(rdx, rax);
		if (difference is "another instruction")
		{
			c.mov(__qword_ptr[self + 0x18], rax);
		}
		c.mov(rcx, self);
		c.call(SetReference);
		c.mov(rax, __qword_ptr[self + (difference is "field" ? 0x18 : 0x10)]);
		c.mov(__dword_ptr[rax + 0x38], difference is "value" ? 4 : 8);
		return (start, end);
	}

	/// <summary>
	/// A function that gets the stack pointer of another one, and frees the memory to which a variable points there.
	/// </summary>
	private void AddCleanup(ulong address, byte variable, ulong callee)
	{
		Assembler c = new(64);
		c.push(rbp);
		c.sub(rsp, 0x20);
		c.mov(rbp, rdx);
		c.mov(edx, 0x28);
		c.mov(rcx, __qword_ptr[rbp + variable]);
		c.call(callee);
		c.add(rsp, 0x20);
		c.pop(rbp);
		c.ret();
		image.Add(address, Assemble(c, address, out _), true);
	}

	private void AddFunction(ulong address, Assembler assembler, Label start, Label end, uint tables, ulong cleanup)
	{
		byte[] code = Assemble(assembler, address, out AssemblerResult result);
		int first = (int)(result.GetLabelRIP(start) - address);
		int second = (int)(result.GetLabelRIP(end) - address);
		image.Add(address, code, true);
		entries.Add(address, new UnwindEntry([new CodeRange(address, (uint)code.Length)], true, ImageBase + tables));
		// Version 1 with a handler for cleanups only and no codes, then the tables with one state that has an action, and the map with three ranges.
		image.Add(ImageBase + tables, [1 | 2 << 3, 0, 0, 0, .. BitConverter.GetBytes(0x1FF0), .. BitConverter.GetBytes(tables + 0x20)]);
		image.Add(ImageBase + tables + 0x20, [0x08, .. BitConverter.GetBytes(tables + 0x40), .. BitConverter.GetBytes(tables + 0x60)]);
		image.Add(ImageBase + tables + 0x40, [1 << 1, (1 << 2 | 3) << 1, .. BitConverter.GetBytes((uint)(cleanup - ImageBase)), 0, 0, 0, 0]);
		image.Add(ImageBase + tables + 0x60, [3 << 1, 0, 0, (byte)(first << 1), 1 << 1, (byte)((second - first) << 1), 0, 0, 0, 0, 0]);
	}

	private static byte[] Assemble(Assembler assembler, ulong address, out AssemblerResult result)
	{
		using MemoryStream stream = new();
		result = assembler.Assemble(new StreamCodeWriter(stream), address, BlockEncoderOptions.ReturnNewInstructionOffsets);
		return stream.ToArray();
	}
}
