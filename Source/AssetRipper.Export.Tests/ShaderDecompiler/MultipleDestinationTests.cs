using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for DXBC instructions with two destinations (<c>sincos</c>, <c>udiv</c>, <c>swapc</c>) whose destination is also a source.
/// </summary>
/// <remarks>
/// DXBC reads all sources before writing, but the decompiled code writes one destination per statement. With
/// <c>sincos r0.x, r1.x, r0.x</c> the cosine used to be computed from the sine (<c>tmp0.x = sin(tmp0.x); tmp1.x = cos(tmp0.x);</c>),
/// which happened hundreds of times in real games.
/// </remarks>
internal class MultipleDestinationTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; nointerpolation uint2 bits : TEXCOORD1; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0, uint id : SV_VertexID) { v2f o; o.pos = p; o.uv = uv; o.bits = uint2(id, id * 7u + 3u); return o; }
		""";

	[Test]
	public async Task SineAndCosineOfAnOverwrittenRegisterUseTheOriginalValue()
	{
		const string Source = PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				float s, c;
				sincos(i.uv.x * 3.0 + i.uv.y, s, c);
				return float4(s, c, s * c, 1.0);
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);

		using (Assert.Multiple())
		{
			await Assert.That(DestinationIsASource(Source, Opcode.sincos)).IsTrue().Because("the test needs the compiler to reuse the source register");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task QuotientAndRemainderOfAnOverwrittenRegisterUseTheOriginalValue()
	{
		const string Source = PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				uint a = i.bits.x * 13u + i.bits.y;
				uint q = a / (i.bits.y | 1u);
				uint r = a % (i.bits.y | 1u);
				return float4(q, r, q ^ r, 1.0);
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);

		using (Assert.Multiple())
		{
			await Assert.That(DestinationIsASource(Source, Opcode.udiv)).IsTrue().Because("the test needs the compiler to reuse the source register");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SwapOfTwoRegistersKeepsBothValues()
	{
		const string Source = PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				float a = i.uv.x * 2.0 + 1.0;
				float b = i.uv.y * 3.0 - 1.0;
				bool swap = i.uv.z > i.uv.w;
				float low = swap ? b : a;
				float high = swap ? a : b;
				return float4(low, high, low * high, 1.0);
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);
		DxbcContainer fragment = ShaderRoundTrip.Compile(Source, "frag", "ps_5_0");
		UShaderProgram program = ShaderRoundTrip.Convert(fragment, ShaderRoundTrip.CreateParameters(fragment));

		using (Assert.Multiple())
		{
			await Assert.That(DestinationIsASource(Source, Opcode.swapc)).IsTrue().Because("the test needs the compiler to reuse the source registers");
			await Assert.That(ReadsAnOverwrittenRegister(program)).IsFalse().Because(result.Hlsl);
			await Assert.That(result.Fragment.InterfaceMatches).IsTrue().Because(result.Hlsl);
		}
	}

	[Test]
	public async Task SwapOfTwoRegistersInPlaceKeepsBothValues()
	{
		// The second swap writes the registers it reads (swapc r0.x, r1.x, r0.y, r0.x, r1.x), so neither half can go first.
		const string Source = PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				float a = i.uv.x * 2.0 + 1.0;
				float b = i.uv.y * 3.0 - 1.0;
				bool swap = i.uv.z > i.uv.w;
				float low = swap ? b : a;
				float high = swap ? a : b;
				bool swapAgain = i.uv.w > 0.5;
				float low2 = swapAgain ? high : low;
				float high2 = swapAgain ? low : high;
				return float4(low2, high2, low2 * high2, low);
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);
		DxbcContainer fragment = ShaderRoundTrip.Compile(Source, "frag", "ps_5_0");
		UShaderProgram program = ShaderRoundTrip.Convert(fragment, ShaderRoundTrip.CreateParameters(fragment));

		using (Assert.Multiple())
		{
			await Assert.That(HalvesReadEachOther(fragment)).IsTrue().Because("the test needs a swapc whose destinations are both sources");
			await Assert.That(ReadsAnOverwrittenRegister(program)).IsFalse().Because(result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SwapWhoseHalvesReadEachOtherCopiesASourceFirst()
	{
		// swapc r0.x, r1.x, r2.x, r0.x, r1.x
		List<UsilInstruction> body = ConvertPixel(3, SyntheticDxbc.Instruction(
			Opcode.swapc,
			SyntheticDxbc.TempDestination(0, SyntheticDxbc.X),
			SyntheticDxbc.TempDestination(1, SyntheticDxbc.X),
			SyntheticDxbc.TempComponent(2, 0),
			SyntheticDxbc.TempComponent(0, 0),
			SyntheticDxbc.TempComponent(1, 0)));

		using (Assert.Multiple())
		{
			await Assert.That(body.Select(i => i.InstructionType)).IsEquivalentTo(new UsilInstructionType[] { UsilInstructionType.Move, UsilInstructionType.MoveConditional, UsilInstructionType.MoveConditional }, CollectionOrdering.Matching);
			await Assert.That(body[0].DestOperand!.RegisterIndex).IsEqualTo(3).Because("the copy goes to a register after the declared ones");
			await Assert.That(body[0].SrcOperands[0].RegisterIndex).IsEqualTo(0);
			await Assert.That(body[2].SrcOperands[1].RegisterIndex).IsEqualTo(3).Because("the second half reads the copy of r0.x");
			await Assert.That(ReadsARegisterWrittenBefore(body, 3)).IsFalse();
		}
	}

	[Test]
	public async Task SineAndCosineThatReadEachOtherCopyTheSourceFirst()
	{
		// sincos r0.xy, r0.zw, r0.zwxy: the sine reads r0.zw, which the cosine writes, and the other way round.
		List<UsilInstruction> body = ConvertPixel(1, SyntheticDxbc.Instruction(
			Opcode.sincos,
			SyntheticDxbc.TempDestination(0, SyntheticDxbc.XY),
			SyntheticDxbc.TempDestination(0, SyntheticDxbc.ZW),
			SyntheticDxbc.TempSwizzle(0, 2, 3, 0, 1)));

		using (Assert.Multiple())
		{
			await Assert.That(body.Select(i => i.InstructionType)).IsEquivalentTo(new UsilInstructionType[] { UsilInstructionType.Move, UsilInstructionType.Sine, UsilInstructionType.Cosine }, CollectionOrdering.Matching);
			await Assert.That(body[0].DestOperand!.Mask).IsEquivalentTo(new int[] { 0, 1 }, CollectionOrdering.Matching);
			await Assert.That(body[2].SrcOperands[0].RegisterIndex).IsEqualTo(1);
			await Assert.That(body[2].SrcOperands[0].Mask).IsEquivalentTo(new int[] { 0, 1 }, CollectionOrdering.Matching);
			await Assert.That(ReadsARegisterWrittenBefore(body, 1)).IsFalse();
		}
	}

	[Test]
	public async Task RemainderIndexedByTheQuotientRegisterUsesTheOriginalIndex()
	{
		// udiv r0.x, r1.x, cb0[r0.x + 0].x, r1.x: the remainder indexes with r0.x, which the quotient overwrites, and the
		// quotient divides by r1.x, which the remainder overwrites.
		List<UsilInstruction> body = ConvertPixel(2, SyntheticDxbc.Instruction(
			Opcode.udiv,
			SyntheticDxbc.TempDestination(0, SyntheticDxbc.X),
			SyntheticDxbc.TempDestination(1, SyntheticDxbc.X),
			SyntheticDxbc.RelativeConstantBufferComponent(0, 0, SyntheticDxbc.TempComponent(0, 0), 0),
			SyntheticDxbc.TempComponent(1, 0)));

		using (Assert.Multiple())
		{
			await Assert.That(body.Select(i => i.InstructionType)).IsEquivalentTo(new UsilInstructionType[] { UsilInstructionType.Move, UsilInstructionType.Divide, UsilInstructionType.Remainder }, CollectionOrdering.Matching);
			await Assert.That(body[0].SrcOperands[0].RegisterIndex).IsEqualTo(0);
			await Assert.That(body[2].SrcOperands[0].ArrayRelative?.RegisterIndex).IsEqualTo(2).Because("the remainder indexes with the copy of r0.x");
			await Assert.That(ReadsARegisterWrittenBefore(body, 2)).IsFalse();
		}
	}

	/// <summary>
	/// Converts a pixel program made of <c>dcl_temps</c> and one instruction, and returns the USIL instructions without the
	/// final return.
	/// </summary>
	private static List<UsilInstruction> ConvertPixel(int temps, uint[] instruction)
	{
		DirectXProgramToUsil converter = new(SyntheticDxbc.Pixel(SyntheticDxbc.Temps(temps), instruction));
		converter.Convert();
		return [.. converter.Shader.Instructions.Where(i => i.InstructionType != UsilInstructionType.Return)];
	}

	/// <summary>
	/// Whether an instruction reads, directly or as a relative index, a component of a declared temporary register that an
	/// earlier instruction of <paramref name="body"/> wrote. All of <paramref name="body"/> comes from one DXBC
	/// instruction, which reads every source before it writes.
	/// </summary>
	private static bool ReadsARegisterWrittenBefore(List<UsilInstruction> body, int declaredTemps)
	{
		HashSet<(int Register, int Lane)> written = [];
		foreach (UsilInstruction instruction in body)
		{
			if (instruction.SrcOperands.Any(s => ReadsAny(s, written)))
			{
				return true;
			}
			if (instruction.DestOperand is { OperandType: UsilOperandType.TempRegister } dest && dest.RegisterIndex < declaredTemps)
			{
				foreach (int lane in dest.Mask)
				{
					written.Add((dest.RegisterIndex, lane));
				}
			}
		}
		return false;
	}

	private static bool ReadsAny(UsilOperand source, HashSet<(int Register, int Lane)> written)
	{
		if (source.ArrayRelative is not null && ReadsAny(source.ArrayRelative, written))
		{
			return true;
		}
		return source.OperandType == UsilOperandType.TempRegister && source.Mask.Any(lane => written.Contains((source.RegisterIndex, lane)));
	}

	/// <summary>
	/// Whether the program has a swapc whose two destinations are each a source of the instruction.
	/// </summary>
	private static bool HalvesReadEachOther(DxbcContainer container)
	{
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			if (instruction.Opcode != Opcode.swapc || instruction.Operands[0].Type != Operand.Temp || instruction.Operands[1].Type != Operand.Temp)
			{
				continue;
			}
			ShdrOperand[] sources = [instruction.Operands[3], instruction.Operands[4]];
			if (instruction.Operands.Take(2).All(dest => sources.Any(s => s.Type == Operand.Temp && s.GetIndex(0) == dest.GetIndex(0))))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a conditional move reads a temporary register component that the conditional move just before it wrote,
	/// which is what the two halves of a swapc must not do.
	/// </summary>
	private static bool ReadsAnOverwrittenRegister(UShaderProgram program)
	{
		for (int i = 1; i < program.Instructions.Count; i++)
		{
			UsilInstruction first = program.Instructions[i - 1];
			UsilInstruction second = program.Instructions[i];
			if (first.InstructionType != UsilInstructionType.MoveConditional || second.InstructionType != UsilInstructionType.MoveConditional)
			{
				continue;
			}
			UsilOperand dest = first.DestOperand!;
			if (second.SrcOperands.Any(s => s.OperandType == UsilOperandType.TempRegister && s.RegisterIndex == dest.RegisterIndex && s.Mask.Any(dest.Mask.Contains)))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether the fragment program has an instruction of <paramref name="opcode"/> whose first destination register is also
	/// one of its sources.
	/// </summary>
	private static bool DestinationIsASource(string source, Opcode opcode)
	{
		DxbcContainer container = ShaderRoundTrip.Compile(source, "frag", "ps_5_0");
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			if (instruction.Opcode != opcode || instruction.Operands[0].Type != Operand.Temp)
			{
				continue;
			}
			int register = instruction.Operands[0].GetIndex(0);
			if (instruction.Operands.Skip(2).Any(o => o.Type == Operand.Temp && o.GetIndex(0) == register))
			{
				return true;
			}
		}
		return false;
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}
}
