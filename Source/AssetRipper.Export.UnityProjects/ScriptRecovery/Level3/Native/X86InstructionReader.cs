using Iced.Intel;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Decodes x86-64 code.
/// </summary>
internal sealed class X86InstructionReader : InstructionReader
{
	private readonly ByteArrayCodeReader reader;
	private readonly Decoder decoder;
	private readonly ulong start;

	public X86InstructionReader(ImmutableArray<byte> code, ulong start)
	{
		this.start = start;
		reader = new ByteArrayCodeReader(ImmutableCollectionsMarshal.AsArray(code) ?? []);
		decoder = Decoder.Create(64, reader);
	}

	/// <inheritdoc/>
	public override NativeInstruction? Read(ulong address)
	{
		reader.Position = (int)(address - start);
		decoder.IP = address;
		decoder.Decode(out Instruction instruction);
		return instruction.IsInvalid ? null : new X86Instruction(instruction);
	}
}
