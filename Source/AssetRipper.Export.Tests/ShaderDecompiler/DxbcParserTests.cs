using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Usil;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the DXBC parser on hand-built tokens and chunks, so they run on every platform.
/// </summary>
internal class DxbcParserTests
{
	private const uint PixelShader40 = 0x00000040;

	[Test]
	[Arguments(0x0u, 0)]
	[Arguments(0x7u, 7)]
	[Arguments(0x8u, -8)]
	[Arguments(0xFu, -1)]
	public async Task TexelOffsetsAreSignExtended(uint bits, int expected)
	{
		await Assert.That(ShdrInstruction.SignExtend4(bits)).IsEqualTo(expected);
	}

	[Test]
	public async Task ImmediateBitsArePreserved()
	{
		// mov r0.x, l(0x00800000): the smallest normal float, which used to be printed as 8388608.0.
		uint[] tokens =
		[
			PixelShader40, 7,
			MoveToken(5),
			MaskOperand(0, 0x1), 0,
			ScalarImmediate(), 0x00800000,
		];

		ShdrProgram program = ShdrProgram.Parse(ToBytes(tokens));
		ShdrOperand immediate = program.Instructions[0].Operands[1];

		await Assert.That(immediate.ImmediateBits).IsEquivalentTo(new uint[] { 0x00800000 });
	}

	[Test]
	public async Task RelativeConstantBufferIndexKeepsItsImmediatePerDimension()
	{
		// mov r0.xyzw, cb3[r1.x + 5].xyzw
		uint[] tokens =
		[
			PixelShader40, 10,
			MoveToken(8),
			MaskOperand(0, 0xF), 0,
			ConstantBufferRelativeOperand(), 3, 5,
			SelectOperand(0, 0), 1,
		];

		ShdrProgram program = ShdrProgram.Parse(ToBytes(tokens));
		ShdrOperand source = program.Instructions[0].Operands[1];

		using (Assert.Multiple())
		{
			await Assert.That(source.Type).IsEqualTo(Operand.ConstantBuffer);
			await Assert.That(source.GetIndex(0)).IsEqualTo(3);
			await Assert.That(source.GetIndex(1)).IsEqualTo(5);
			await Assert.That(source.GetRelative(1)?.Type).IsEqualTo(Operand.Temp);
			await Assert.That(source.GetRelative(1)?.GetIndex(0)).IsEqualTo(1);
		}
	}

	[Test]
	public async Task SixtyFourBitRelativeIndexIsDecoded()
	{
		// An index representation of 4 needs all three representation bits; two bits read it as 0.
		uint operand = 0x2u | (1u << 2) | (0xE4u << 4) | ((uint)Operand.Temp << 12) | (1u << 20) | (4u << 22);
		uint[] tokens =
		[
			PixelShader40, 10,
			MoveToken(8),
			MaskOperand(0, 0xF), 0,
			operand, 7, 0,
			SelectOperand(0, 0), 2,
		];

		ShdrProgram program = ShdrProgram.Parse(ToBytes(tokens));
		ShdrOperand source = program.Instructions[0].Operands[1];

		using (Assert.Multiple())
		{
			await Assert.That(source.IndexRepresentations[0]).IsEqualTo(OperandIndex.Immediate64Relative);
			await Assert.That(source.IndexValues[0]).IsEqualTo(7L);
			await Assert.That(source.GetRelative(0)?.GetIndex(0)).IsEqualTo(2);
		}
	}

	[Test]
	public async Task MinimumPrecisionSignatureIsParsed()
	{
		byte[] chunk = SignatureChunk(32, writer =>
		{
			writer.Int(0).Int(0).Int(0).Int(0).Int(3).Int(1).Bytes([0x3, 0x3, 0, 0]).Int(1);
		});

		DxbcSignature signature = DxbcSignature.Parse(chunk, "ISG1");
		DxbcSignatureElement element = signature.Elements[0];

		using (Assert.Multiple())
		{
			await Assert.That(element.SemanticName).IsEqualTo("TEXCOORD");
			await Assert.That(element.Register).IsEqualTo(1);
			await Assert.That(element.Mask).IsEqualTo((byte)0x3);
			await Assert.That(element.MinPrecision).IsEqualTo(1);
		}
	}

	[Test]
	public async Task GeometryStreamSignatureIsParsed()
	{
		byte[] chunk = SignatureChunk(28, writer =>
		{
			writer.Int(2).Int(0).Int(0).Int(0).Int(3).Int(0).Bytes([0xF, 0, 0, 0]);
		});

		DxbcSignature signature = DxbcSignature.Parse(chunk, "OSG5");

		using (Assert.Multiple())
		{
			await Assert.That(signature.Elements[0].Stream).IsEqualTo(2);
			await Assert.That(signature.Elements[0].SemanticName).IsEqualTo("TEXCOORD");
		}
	}

	[Test]
	public async Task ContainerWithOnlyDxilIsRejectedWithAReason()
	{
		ShaderBlobBuilder builder = new();
		builder.Bytes(Encoding.ASCII.GetBytes("DXBC")).Bytes(new byte[16]).Int(1).Int(44).Int(1).Int(36);
		builder.Bytes(Encoding.ASCII.GetBytes("DXIL")).Int(0);

		await Assert.That(() => DxbcContainer.Parse(builder.ToArray())).Throws<DxbcException>().WithMessageContaining("DXIL", StringComparison.Ordinal);
	}

	[Test]
	public async Task SourceSwizzleMapsLaneByLane()
	{
		// sample r1.y, ..., t0.xwyz: lane y of the destination receives component w.
		int[] mask = DirectXProgramToUsil.MapMask([1], [0, 3, 1, 2]);

		await Assert.That(mask).IsEquivalentTo(new int[] { 3 });
	}

	[Test]
	public async Task ReplicatedComponentIsKeptForEveryLane()
	{
		int[] mask = DirectXProgramToUsil.MapMask([0, 1, 2], [2]);

		await Assert.That(mask).IsEquivalentTo(new int[] { 2 });
	}

	[Test]
	[Arguments(0x3F800000u, false)]
	[Arguments(0x00000000u, false)]
	[Arguments(0x00000003u, true)]
	[Arguments(0xFFFFFFFFu, true)]
	public async Task TypelessImmediatesAreClassifiedByBitPattern(uint bits, bool expected)
	{
		// Only moves guess; typed float instructions always take float literals.
		await Assert.That(DirectXProgramToUsil.LooksLikeInteger(bits)).IsEqualTo(expected);
	}

	[Test]
	[Arguments(1f, "1.0")]
	[Arguments(0.5f, "0.5")]
	[Arguments(5.9604645E-08f, "5.9604645E-08")]
	[Arguments(float.PositiveInfinity, "asfloat(0x7F800000u)")]
	public async Task FloatLiteralsRoundTrip(float value, string expected)
	{
		await Assert.That(UsilOperand.FormatFloat(value)).IsEqualTo(expected);
	}

	private static uint MoveToken(uint length)
	{
		return (uint)Opcode.mov | (length << 24);
	}

	private static uint MaskOperand(uint operandType, uint mask)
	{
		return 0x2u | (mask << 4) | (operandType << 12) | (1u << 20);
	}

	private static uint SelectOperand(uint operandType, uint component)
	{
		return 0x2u | (2u << 2) | (component << 4) | (operandType << 12) | (1u << 20);
	}

	private static uint ScalarImmediate()
	{
		return 0x1u | ((uint)Operand.Immediate32 << 12);
	}

	private static uint ConstantBufferRelativeOperand()
	{
		// Four components, swizzle xyzw, two index dimensions: an immediate, then an immediate plus a relative register.
		return 0x2u | (1u << 2) | (0xE4u << 4) | ((uint)Operand.ConstantBuffer << 12) | (2u << 20) | (0u << 22) | (3u << 25);
	}

	private static byte[] ToBytes(uint[] tokens)
	{
		byte[] bytes = new byte[tokens.Length * 4];
		for (int i = 0; i < tokens.Length; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), tokens[i]);
		}
		return bytes;
	}

	private static byte[] SignatureChunk(int elementSize, Action<ShaderBlobBuilder> writeElement)
	{
		ShaderBlobBuilder element = new();
		writeElement(element);
		byte[] elementBytes = element.ToArray();
		int nameOffset = 8 + elementSize;
		// The name offset is the first field after the optional stream.
		int nameField = elementSize == 24 ? 0 : 4;
		BinaryPrimitives.WriteInt32LittleEndian(elementBytes.AsSpan(nameField), nameOffset);
		return new ShaderBlobBuilder().Int(1).Int(8).Bytes(elementBytes).Bytes(Encoding.ASCII.GetBytes("TEXCOORD\0")).Align().ToArray();
	}
}
