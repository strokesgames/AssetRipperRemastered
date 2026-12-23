using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// A small image that a test puts together: functions, texts, metadata slots, and the names of exported and imported functions.
/// </summary>
/// <remarks>
/// Every function starts at a multiple of 256, and what lies between two functions cannot be read. It also says where functions begin and
/// what happens to exceptions, which is otherwise in the unwind information.
/// </remarks>
internal sealed class HandmadeImage : INativeImage, IImageSymbols, ICatchTable, IMetadataUsages
{
	private const ulong CodeStart = 0x180001000;
	private const ulong CodeEnd = 0x180100000;
	private const ulong TextStart = 0x180100000;
	private const ulong TextEnd = 0x180200000;
	private const ulong DataStart = 0x180200000;
	private const uint FunctionSize = 0x100;

	private readonly SortedDictionary<ulong, byte[]> blocks = [];
	private readonly Dictionary<string, ulong> exports = new(StringComparer.Ordinal);
	private readonly Dictionary<ulong, string> imports = [];
	private readonly Dictionary<ulong, ulong> pointers = [];
	private readonly Dictionary<ulong, ImmutableArray<ulong>> handlers = [];
	private readonly Dictionary<ulong, MetadataUsageReference> slots = [];
	private ulong nextText = TextStart;
	private ulong nextData = DataStart;

	public NativePlatform Platform { get; }

	public ulong BaseAddress => 0x180000000;

	public CodeRange? UnwindTable => null;

	/// <summary>
	/// The first registers for integer arguments.
	/// </summary>
	public (AssemblerRegister64 First, AssemblerRegister64 Second, AssemblerRegister64 Third, AssemblerRegister64 Fourth) Arguments { get; }

	/// <summary>
	/// The functions of managed methods.
	/// </summary>
	public HashSet<ulong> Managed { get; } = [];

	/// <summary>
	/// The registers in which shared methods get their own <c>MethodInfo</c>, by the address of the method.
	/// </summary>
	public Dictionary<ulong, NativeRegister> MethodInfos { get; } = [];

	public HandmadeImage(NativePlatform platform)
	{
		Platform = platform;
		Arguments = platform is NativePlatform.Windows
			? (AssemblerRegisters.rcx, AssemblerRegisters.rdx, AssemblerRegisters.r8, AssemblerRegisters.r9)
			: (AssemblerRegisters.rdi, AssemblerRegisters.rsi, AssemblerRegisters.rdx, AssemblerRegisters.rcx);
	}

	/// <summary>
	/// The address of the function with a number, which may be added later.
	/// </summary>
	public static ulong GetFunction(int number)
	{
		return CodeStart + (ulong)number * FunctionSize;
	}

	/// <summary>
	/// Adds a function.
	/// </summary>
	/// <param name="number">Its number.</param>
	/// <param name="body">Writes its code.</param>
	/// <param name="export">The name under which it is exported, or null.</param>
	/// <returns>Its address.</returns>
	public ulong AddFunction(int number, Action<Assembler> body, string? export = null)
	{
		ulong address = GetFunction(number);
		Assembler assembler = new(64);
		body(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		if (stream.Length > FunctionSize)
		{
			throw new ArgumentException("The function is too long.", nameof(body));
		}
		blocks.Add(address, stream.ToArray());
		if (export is not null)
		{
			exports.Add(export, address);
		}
		return address;
	}

	/// <summary>
	/// Adds a function in ARM64 code.
	/// </summary>
	/// <param name="number">Its number.</param>
	/// <param name="body">Writes its code.</param>
	/// <param name="isManaged">Whether it is the function of a managed method.</param>
	/// <param name="export">The name under which it is exported, or null.</param>
	/// <returns>Its address.</returns>
	public ulong AddArm64Function(int number, Action<Arm64Assembler> body, bool isManaged = false, string? export = null)
	{
		ulong address = GetFunction(number);
		Arm64Assembler assembler = new(address);
		body(assembler);
		blocks.Add(address, assembler.ToArray());
		if (export is not null)
		{
			exports.Add(export, address);
		}
		if (isManaged)
		{
			Managed.Add(address);
		}
		return address;
	}

	/// <summary>
	/// Adds a pointer that the loader writes and that nobody can change afterwards, and returns its address.
	/// </summary>
	public ulong AddPointer(ulong target)
	{
		ulong address = AddData();
		pointers.Add(address, target);
		return address;
	}

	/// <summary>
	/// Adds a function of a managed method.
	/// </summary>
	public ulong AddManaged(int number, Action<Assembler> body)
	{
		ulong address = AddFunction(number, body);
		Managed.Add(address);
		return address;
	}

	/// <summary>
	/// Adds a text that ends with a zero, and returns its address.
	/// </summary>
	public ulong AddText(string text)
	{
		byte[] bytes = [.. Encoding.ASCII.GetBytes(text), 0];
		ulong address = nextText;
		blocks.Add(address, bytes);
		nextText += (ulong)bytes.Length;
		return address;
	}

	/// <summary>
	/// Adds a pointer to a function that the loader finds by its name, and returns the address of the pointer.
	/// </summary>
	public ulong AddImport(string name)
	{
		ulong address = AddData();
		imports.Add(address, name);
		return address;
	}

	/// <summary>
	/// Adds a metadata slot, and returns its address.
	/// </summary>
	public ulong AddSlot(MetadataUsageKind kind, uint index)
	{
		ulong address = AddData();
		slots.Add(address, new MetadataUsageReference(kind, index));
		return address;
	}

	/// <summary>
	/// Adds eight bytes that the program can change and whose content is not known, and returns their address.
	/// </summary>
	public ulong AddData()
	{
		nextData += 8;
		return nextData - 8;
	}

	/// <summary>
	/// Makes an exception in a function go on at other addresses. Null means that it is not known where.
	/// </summary>
	public void SetHandlers(ulong function, params ImmutableArray<ulong> addresses)
	{
		handlers.Add(function, addresses);
	}

	public bool TryRead(ulong address, Span<byte> destination)
	{
		foreach ((ulong start, byte[] bytes) in blocks)
		{
			if (address >= start && address + (ulong)destination.Length <= start + (ulong)bytes.Length)
			{
				bytes.AsSpan((int)(address - start), destination.Length).CopyTo(destination);
				return true;
			}
		}
		return false;
	}

	public bool IsExecutable(ulong address)
	{
		return address is >= CodeStart and < CodeEnd;
	}

	public bool IsReadOnly(ulong address, int length)
	{
		return address is >= CodeStart and < TextEnd;
	}

	public bool TryReadPointer(ulong address, out ulong target)
	{
		return pointers.TryGetValue(address, out target);
	}

	public ulong? FindExport(string name)
	{
		return exports.TryGetValue(name, out ulong address) ? address : null;
	}

	public string? FindImport(ulong address)
	{
		return imports.GetValueOrDefault(address);
	}

	/// <summary>
	/// Where the header of the metadata has the offset of the lists.
	/// </summary>
	public int? ListPosition { get; set; }

	public ImmutableArray<ulong>? FindList(uint number)
	{
		return null;
	}

	public MetadataUsageReference? Find(ulong address)
	{
		return slots.TryGetValue(address, out MetadataUsageReference usage) ? usage : null;
	}

	public bool TryGetHandlers(ulong address, out ulong function, out ImmutableArray<ulong> addresses)
	{
		function = address - (address - CodeStart) % FunctionSize;
		addresses = handlers.TryGetValue(function, out ImmutableArray<ulong> known) ? known : [];
		return !addresses.IsDefault;
	}
}
