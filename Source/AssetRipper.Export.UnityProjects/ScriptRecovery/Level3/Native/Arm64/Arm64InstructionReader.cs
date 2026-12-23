using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Decodes ARM64 code.
/// </summary>
internal sealed class Arm64InstructionReader : InstructionReader
{
	private readonly ImmutableArray<byte> code;
	private readonly ulong start;

	public Arm64InstructionReader(ImmutableArray<byte> code, ulong start)
	{
		this.code = code;
		this.start = start;
	}

	/// <inheritdoc/>
	public override NativeInstruction? Read(ulong address)
	{
		int offset = (int)(address - start);
		// Instructions only start at multiples of their size.
		return address % Arm64Code.Size == 0 && offset + Arm64Code.Size <= code.Length
			? new Arm64Instruction(Arm64Code.Decode(address, BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan()[offset..])))
			: null;
	}
}
