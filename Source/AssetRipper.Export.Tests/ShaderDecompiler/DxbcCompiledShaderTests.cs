using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests that compile small HLSL with d3dcompiler_47 and run the DXBC parser and converter on the result.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class DxbcCompiledShaderTests
{
	private const string Requirement = "Needs d3dcompiler_47.dll, which only exists on Windows.";

	[Test]
	public async Task MinimumPrecisionInputsProduceExtendedSignaturesThatParse()
	{
		DxbcContainer container = Compile("""
			float4 main(min16float2 uv : TEXCOORD0) : SV_Target
			{
				return float4(uv, 0, 1);
			}
			""", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(container.Chunks.Any(c => c.Name == "ISG1")).IsTrue();
			await Assert.That(container.InputSignature.Elements[0].SemanticName).IsEqualTo("TEXCOORD");
			await Assert.That(container.InputSignature.Elements[0].MinPrecision).IsNotEqualTo(0);
		}
	}

	[Test]
	public async Task SampleOffsetsAreNegativeWhenTheSourceUsesNegativeOffsets()
	{
		DxbcContainer container = Compile("""
			Texture2D t; SamplerState s;
			float4 main(float2 uv : TEXCOORD0) : SV_Target
			{
				return t.Sample(s, uv, int2(-1, 1));
			}
			""", "ps_5_0");

		ShdrInstruction sample = container.Program.Instructions.First(i => i.Opcode == Opcode.sample);

		using (Assert.Multiple())
		{
			await Assert.That(sample.OffsetU).IsEqualTo(-1);
			await Assert.That(sample.OffsetV).IsEqualTo(1);
		}
	}

	[Test]
	public async Task SmallestNormalFloatStaysAFloatLiteral()
	{
		string hlsl = ConvertToHlsl("""
			float4 main(float4 v : TEXCOORD0) : SV_Target
			{
				return rsqrt(max(dot(v.xyz, v.xyz), 1.175494351e-38));
			}
			""", "ps_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("1.1754944E-38");
			await Assert.That(hlsl).DoesNotContain("8388608");
		}
	}

	[Test]
	public async Task UnsignedDivisionKeepsQuotientAndRemainder()
	{
		UShaderProgram program = Convert("""
			float4 main(nointerpolation uint2 v : TEXCOORD0) : SV_Target
			{
				return float4(v.x / v.y, v.x % v.y, 0, 1);
			}
			""", "ps_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions.Any(i => i.InstructionType == UsilInstructionType.Divide && i.IsIntUnsigned)).IsTrue();
			await Assert.That(program.Instructions.Any(i => i.InstructionType == UsilInstructionType.Remainder)).IsTrue();
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
		}
	}

	[Test]
	public async Task BaseTwoLogarithmIsWrittenAsLog2()
	{
		string hlsl = ConvertToHlsl("""
			float4 main(float4 v : TEXCOORD0) : SV_Target
			{
				return pow(abs(v), 2.2);
			}
			""", "ps_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("log2(");
			await Assert.That(hlsl).Contains("exp2(");
		}
	}

	[Test]
	public async Task SaturateIsKeptOnMaximum()
	{
		string hlsl = ConvertToHlsl("""
			float4 main(float4 v : TEXCOORD0) : SV_Target
			{
				return saturate(max(v, v.yzwx));
			}
			""", "ps_4_0");

		await Assert.That(hlsl).Contains("saturate(max(");
	}

	[Test]
	public async Task ResourceDefinitionsListConstantBuffersAndTextures()
	{
		DxbcContainer container = Compile("""
			cbuffer UnityPerMaterial { float4 _BaseColor; float _Cutoff; };
			Texture2D _BaseMap; SamplerState sampler_BaseMap;
			float4 main(float2 uv : TEXCOORD0) : SV_Target
			{
				float4 c = _BaseMap.Sample(sampler_BaseMap, uv) * _BaseColor;
				clip(c.a - _Cutoff);
				return c;
			}
			""", "ps_5_0");

		DxbcResourceDefinitions? resources = container.ResourceDefinitions;

		using (Assert.Multiple())
		{
			await Assert.That(resources).IsNotNull();
			await Assert.That(resources!.ConstantBuffers.Single().Name).IsEqualTo("UnityPerMaterial");
			await Assert.That(resources.ConstantBuffers.Single().Variables.Select(v => v.Name)).IsEquivalentTo(new string[] { "_BaseColor", "_Cutoff" });
			await Assert.That(resources.Bindings.Any(b => b.Name == "_BaseMap")).IsTrue();
		}
	}

	[Test]
	public async Task ConstantBufferReadsAreNamedFromUnityParameters()
	{
		ShaderParameters parameters = new();
		ConstantBufferParameter color = new("_BaseColor", AssetRipper.SourceGenerated.Extensions.Enums.Shader.ShaderParamType.Float, 1, 4, false, 0, 0);
		ConstantBufferParameter cutoff = new("_Cutoff", AssetRipper.SourceGenerated.Extensions.Enums.Shader.ShaderParamType.Float, 1, 1, false, 0, 16);
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityPerMaterial", 32, false, [color, cutoff], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityPerMaterial", 0, 0));

		string hlsl = ConvertToHlsl("""
			cbuffer UnityPerMaterial { float4 _BaseColor; float _Cutoff; };
			float4 main(float4 v : TEXCOORD0) : SV_Target
			{
				return v * _BaseColor + _Cutoff;
			}
			""", "ps_4_0", parameters);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("_BaseColor");
			await Assert.That(hlsl).Contains("_Cutoff");
			await Assert.That(hlsl).DoesNotContain("cb0[");
		}
	}

	[Test]
	public async Task DynamicMatrixArrayIndexIsKept()
	{
		ShaderParameters parameters = new();
		ConstantBufferParameter bones = new("_Bones", AssetRipper.SourceGenerated.Extensions.Enums.Shader.ShaderParamType.Float, 4, 4, true, 8, 0);
		parameters.ConstantBuffers.Add(new ConstantBuffer("$Globals", 512, false, [bones], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("$Globals", 0, 0));

		string hlsl = ConvertToHlsl("""
			float4x4 _Bones[8];
			float4 main(float4 p : POSITION, uint i : BLENDINDICES) : SV_Position
			{
				return mul(_Bones[i], p);
			}
			""", "vs_4_0", parameters);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("_Bones[");
			await Assert.That(hlsl).Contains(" / 4]");
			await Assert.That(hlsl).DoesNotContain("_Bones[0]");
		}
	}

	[Test]
	public async Task RawBufferLoadsAreConverted()
	{
		UShaderProgram program = Convert("""
			ByteAddressBuffer _Data;
			float4 main(nointerpolation uint a : TEXCOORD0) : SV_Target
			{
				return asfloat(_Data.Load4(a * 16));
			}
			""", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions.Any(i => i.InstructionType == UsilInstructionType.LoadResourceRaw)).IsTrue();
			await Assert.That(program.Resources[0].Type).IsEqualTo(UsilResourceType.ByteAddressBuffer);
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
		}
	}

	[Test]
	public async Task TextureSizeQueryOfA2DTexturePassesOnlyWidthHeightAndLevels()
	{
		string hlsl = ConvertToHlsl("""
			Texture2D t;
			float4 main() : SV_Target
			{
				float w, h;
				t.GetDimensions(w, h);
				return float4(w, h, 1 / w, 1 / h);
			}
			""", "ps_4_0");

		// A 2D texture has no depth, so the query passes width, height and levels; the zeroed depth reads as 0.
		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains(".GetDimensions(0u, resinfo0.x, resinfo0.y, resinfo0.w);");
			await Assert.That(hlsl).Contains("float4 resinfo0 = 0;");
		}
	}

	[Test]
	public async Task FirstBitHighCountsFromTheMostSignificantBitLikeTheDxbcInstruction()
	{
		// firstbit_hi counts from the most significant bit and FXC follows it with a fix-up to the HLSL result. With the inputs
		// replaced by constants the compiler folds the decompiled code, which shows the values it computes.
		UShaderProgram program = Convert(FirstBitHighSource, "ps_5_0");
		// The compiler packs both inputs into one register: the unsigned bits in xy, the signed ones in zw.
		ReplaceInput(program, 0, [65536, 1, -65536, 1]);
		string hlsl = ShaderRoundTrip.WriteFragment(program, new ShaderParameters());
		float[] output = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0"));

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.FirstBitHighFromMsb)).IsEqualTo(1);
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.FirstBitHighSignedFromMsb)).IsEqualTo(1);
			await Assert.That(output).IsEquivalentTo(new float[] { 16, 0, 15, 0 }, CollectionOrdering.Matching).Because(hlsl);
		}
	}

	[Test]
	public async Task FirstBitHighOfVectorsCompiles()
	{
		string hlsl = ShaderRoundTrip.WriteFragment(Convert(FirstBitHighSource, "ps_5_0"), new ShaderParameters());

		D3DCompileResult result = D3DShaderCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0", []);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("== 0xFFFFFFFFu ? 0xFFFFFFFFu : 31u - firstbithigh(");
			await Assert.That(hlsl).Contains("== -1 ? -1 : 31 - firstbithigh(");
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
		}
	}

	[Test]
	public async Task UnsupportedInstructionsAreReportedAndMarkedAsErrors()
	{
		string hlsl = ConvertToHlsl("""
			RWByteAddressBuffer _Counter : register(u1);
			float4 main(float4 v : TEXCOORD0) : SV_Target
			{
				_Counter.InterlockedAdd(0, 1);
				return v;
			}
			""", "ps_5_0");

		await Assert.That(hlsl).Contains("// ERROR: unsupported DXBC instruction, not decompiled: atomic_iadd");
	}

	private const string FirstBitHighSource = """
		float4 main(nointerpolation uint2 bits : TEXCOORD0, nointerpolation int2 signedBits : TEXCOORD1) : SV_Target
		{
			return float4(firstbithigh(bits), firstbithigh(signedBits));
		}
		""";

	/// <summary>
	/// Replaces every read of input register <paramref name="register"/> by integer constants, one per component.
	/// </summary>
	private static void ReplaceInput(UShaderProgram program, int register, int[] values)
	{
		foreach (UsilInstruction instruction in program.Instructions)
		{
			for (int i = 0; i < instruction.SrcOperands.Count; i++)
			{
				UsilOperand source = instruction.SrcOperands[i];
				if (source.OperandType != UsilOperandType.InputRegister || source.RegisterIndex != register)
				{
					continue;
				}
				UsilOperand constant = new();
				constant.OperandType = UsilOperandType.ImmediateInt;
				constant.ImmInt = source.Mask.Select(c => values[c]).ToArray();
				constant.Mask = Enumerable.Range(0, source.Mask.Length).ToArray();
				constant.ValueKind = UsilValueKind.UInt;
				instruction.SrcOperands[i] = constant;
			}
		}
	}

	private static DxbcContainer Compile(string source, string profile)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, Requirement);
		D3DCompileResult result = D3DShaderCompiler.Compile(source, "main", profile, []);
		if (!result.Success)
		{
			throw new InvalidOperationException(result.Messages);
		}
		return DxbcContainer.Parse(result.Bytecode);
	}

	private static UShaderProgram Convert(string source, string profile, ShaderParameters? parameters = null)
	{
		DirectXProgramToUsil converter = new(Compile(source, profile));
		converter.Convert();
		UsilOptimizerApplier.Apply(converter.Shader, parameters ?? new ShaderParameters());
		return converter.Shader;
	}

	private static string ConvertToHlsl(string source, string profile, ShaderParameters? parameters = null)
	{
		HlslFunctionInterface functionInterface = new("fout main()", "fout", [], []);
		return new UShaderFunctionToHlsl(Convert(source, profile, parameters), functionInterface, 0).WriteFunction();
	}
}
