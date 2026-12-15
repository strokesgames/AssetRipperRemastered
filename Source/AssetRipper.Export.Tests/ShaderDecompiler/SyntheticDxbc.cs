using AssetRipper.ShaderDecompiler.DirectX;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Builds DXBC containers from hand-written program tokens, for instruction forms the compiler does not produce from a
/// small HLSL source.
/// </summary>
/// <remarks>
/// The containers hold only an SHEX chunk; signatures and reflection data are empty.
/// </remarks>
internal static class SyntheticDxbc
{
	private const uint PixelShader50 = 0x00000050;

	/// <summary>
	/// The write mask of the x component.
	/// </summary>
	public const uint X = 0x1;

	/// <summary>
	/// The write mask of the x and y components.
	/// </summary>
	public const uint XY = 0x3;

	/// <summary>
	/// The write mask of the z and w components.
	/// </summary>
	public const uint ZW = 0xC;

	/// <summary>
	/// Builds a Shader Model 5 pixel program from its instructions; a <c>ret</c> is appended.
	/// </summary>
	public static DxbcContainer Pixel(params uint[][] instructions)
	{
		List<uint> tokens = [PixelShader50, 0];
		foreach (uint[] instruction in instructions)
		{
			tokens.AddRange(instruction);
		}
		tokens.Add((uint)Opcode.ret | (1u << 24));
		tokens[1] = (uint)tokens.Count;

		byte[] program = new byte[tokens.Count * 4];
		for (int i = 0; i < tokens.Count; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(program.AsSpan(i * 4), tokens[i]);
		}
		// Header: magic, checksum, version, total size, chunk count and the offset of the only chunk.
		const int ChunkOffset = 36;
		ShaderBlobBuilder builder = new();
		builder.Bytes("DXBC"u8.ToArray()).Bytes(new byte[16]).Int(1).Int(ChunkOffset + 8 + program.Length).Int(1).Int(ChunkOffset);
		builder.Bytes("SHEX"u8.ToArray()).Int(program.Length).Bytes(program);
		return DxbcContainer.Parse(builder.ToArray());
	}

	/// <summary>
	/// <c>dcl_temps count</c>.
	/// </summary>
	public static uint[] Temps(int count)
	{
		return [(uint)Opcode.dcl_temps | (2u << 24), (uint)count];
	}

	/// <summary>
	/// An immediate constant buffer with the given words.
	/// </summary>
	public static uint[] ImmediateConstantBuffer(params uint[] data)
	{
		const uint ImmediateConstantBufferClass = 3;
		return [(uint)Opcode.customdata | (ImmediateConstantBufferClass << 11), (uint)(data.Length + 2), .. data];
	}

	/// <summary>
	/// An instruction with its operands.
	/// </summary>
	public static uint[] Instruction(Opcode opcode, params uint[][] operands)
	{
		List<uint> tokens = [0];
		foreach (uint[] operand in operands)
		{
			tokens.AddRange(operand);
		}
		tokens[0] = (uint)opcode | ((uint)tokens.Count << 24);
		return [.. tokens];
	}

	/// <summary>
	/// A temporary register destination with a write mask, such as <c>r0.xy</c>.
	/// </summary>
	public static uint[] TempDestination(int register, uint mask)
	{
		return [0x2u | (mask << 4) | ((uint)Operand.Temp << 12) | (1u << 20), (uint)register];
	}

	/// <summary>
	/// One component of a temporary register as a source, such as <c>r0.x</c>.
	/// </summary>
	public static uint[] TempComponent(int register, int component)
	{
		return [Select((uint)Operand.Temp, component, 1), (uint)register];
	}

	/// <summary>
	/// A temporary register source with a swizzle, such as <c>r0.zwxy</c>.
	/// </summary>
	public static uint[] TempSwizzle(int register, int x, int y, int z, int w)
	{
		uint swizzle = (uint)(x | (y << 2) | (z << 4) | (w << 6));
		return [0x2u | (1u << 2) | (swizzle << 4) | ((uint)Operand.Temp << 12) | (1u << 20), (uint)register];
	}

	/// <summary>
	/// One component of a constant buffer element indexed by a register, such as <c>cb0[r0.x + 0].x</c>.
	/// </summary>
	public static uint[] RelativeConstantBufferComponent(int buffer, int offset, uint[] relative, int component)
	{
		// Two index dimensions: an immediate, then an immediate plus a relative register.
		const uint ImmediatePlusRelative = 3;
		uint token = Select((uint)Operand.ConstantBuffer, component, 2) | (ImmediatePlusRelative << 25);
		return [token, (uint)buffer, (uint)offset, .. relative];
	}

	private static uint Select(uint operandType, int component, uint indexDimension)
	{
		return 0x2u | (2u << 2) | ((uint)component << 4) | (operandType << 12) | (indexDimension << 20);
	}
}
