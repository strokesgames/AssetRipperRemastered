using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The registers of a processor and what all compiled code uses them for.
/// </summary>
internal sealed class RegisterFile
{
	private readonly ImmutableArray<string> generalNames;
	private readonly string vectorPrefix;

	/// <summary>
	/// The registers of x86-64. Those that only exist with AVX-512 are left out.
	/// </summary>
	public static RegisterFile X64 { get; } = new([.. Enumerable.Range(0, 16).Select(i => (Register.RAX + i).ToString())], "XMM", 16, Register.RSP, Register.RAX, 8);

	/// <summary>
	/// The registers of ARM64. The stack pointer has the last number, which means zero in most instructions.
	/// </summary>
	public static RegisterFile Arm64 { get; } = new([.. Enumerable.Range(0, 31).Select(i => $"X{i}"), "SP"], "V", 32, NativeRegister.General(31), NativeRegister.General(0), 0, NativeRegister.General(30), NativeRegister.General(8));

	/// <summary>
	/// The number of general registers, which have the numbers from 0.
	/// </summary>
	public int GeneralCount => generalNames.Length;

	/// <summary>
	/// The number of vector registers, which have the numbers from 0.
	/// </summary>
	public int VectorCount { get; }

	/// <summary>
	/// The register that points to the lowest byte of the stack.
	/// </summary>
	public NativeRegister StackPointer { get; }

	/// <summary>
	/// The register in which a function returns an integer or an address.
	/// </summary>
	public NativeRegister Result { get; }

	/// <summary>
	/// The register that tells a handler which of its types was thrown. It gets the address of the exception in <see cref="Result"/>.
	/// </summary>
	public NativeRegister HandlerSelector => this == X64 ? Register.RDX : NativeRegister.General(1);

	/// <summary>
	/// The register in which a function returns a floating-point number.
	/// </summary>
	public NativeRegister VectorResult => NativeRegister.Vector(0);

	/// <summary>
	/// Whether the first argument of a function comes in the register for results. A function can then return the argument, or anything
	/// that it has prepared for a call, without another instruction.
	/// </summary>
	public bool IsResultAnArgument => ReturnAddress is not null;

	/// <summary>
	/// The number of bytes that a call puts on the stack.
	/// </summary>
	public int ReturnAddressSize { get; }

	/// <summary>
	/// All registers by number, for each number the general register first.
	/// </summary>
	public ImmutableArray<NativeRegister> All { get; }

	/// <summary>
	/// The register in which a call leaves the address to return to, or null if it is on the stack.
	/// </summary>
	public NativeRegister? ReturnAddress { get; }

	/// <summary>
	/// The register with the address for a large result, or null if that is passed like an argument.
	/// </summary>
	public NativeRegister? ResultBuffer { get; }

	private RegisterFile(ImmutableArray<string> generalNames, string vectorPrefix, int vectorCount, NativeRegister stackPointer, NativeRegister result, int returnAddressSize, NativeRegister? returnAddress = null, NativeRegister? resultBuffer = null)
	{
		this.generalNames = generalNames;
		this.vectorPrefix = vectorPrefix;
		VectorCount = vectorCount;
		StackPointer = stackPointer;
		Result = result;
		ReturnAddressSize = returnAddressSize;
		ReturnAddress = returnAddress;
		ResultBuffer = resultBuffer;
		All = [.. Enumerable.Range(0, int.Max(generalNames.Length, vectorCount))
			.SelectMany(i => new[] { NativeRegister.General(i), NativeRegister.Vector(i) })
			.Where(r => r.Index < (r.IsVector ? vectorCount : generalNames.Length))];
	}

	/// <summary>
	/// The name that the manuals give a register.
	/// </summary>
	public string GetName(NativeRegister register)
	{
		return register.IsVector ? $"{vectorPrefix}{register.Index}" : generalNames[register.Index];
	}
}
