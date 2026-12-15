using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for programs with instructions the decompiler does not translate.
/// </summary>
/// <remarks>
/// An untranslated instruction stays an <c>// ERROR:</c> comment and the stage is partial. Its destination register is set
/// to zero, because a register that is read without ever being written stops the whole variant from compiling (X4000),
/// as in <c>Hidden/VoxelizeShader</c>.
/// </remarks>
internal class UnsupportedInstructionTests
{
	private const string Source = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
		float4 frag(v2f i) : SV_Target
		{
			double d = (double)i.uv.x;
			d = d * d;
			return float4((float)d * i.uv.z, i.uv.y, 0, 1);
		}
		""";

	[Test]
	public async Task UntranslatedInstructionIsReportedAndItsDestinationIsZeroed()
	{
		DxbcContainer fragment = ShaderRoundTrip.Compile(Source, "frag", "ps_5_0");
		UShaderProgram program = ShaderRoundTrip.Convert(fragment, ShaderRoundTrip.CreateParameters(fragment));

		int error = program.Instructions.FindIndex(i => i.InstructionType == UsilInstructionType.Comment && (i.DestOperand?.Comment.Contains("ERROR", StringComparison.Ordinal) ?? false));
		UsilInstruction? next = error >= 0 && error + 1 < program.Instructions.Count ? program.Instructions[error + 1] : null;

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsNotEmpty();
			await Assert.That(error).IsGreaterThanOrEqualTo(0);
			await Assert.That(next?.InstructionType).IsEqualTo(UsilInstructionType.Move);
			await Assert.That(next?.DestOperand?.OperandType).IsEqualTo(UsilOperandType.TempRegister);
			await Assert.That(next is not null && next.SrcOperands.Count == 1 && next.SrcOperands[0].IsImmediate).IsTrue();
		}
	}

	[Test]
	public async Task VariantWithAnUntranslatedInstructionStillCompiles()
	{
		// Run compiles the decompiled source and throws when it does not compile.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("// ERROR: unsupported DXBC instruction");
			await Assert.That(result.Fragment.OutputSignatureMatches).IsTrue();
		}
	}
}
