using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;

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
