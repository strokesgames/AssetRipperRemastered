using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the HLSL writer pieces that do not need the compiler: literals, inline samplers, keyword pragmas,
/// constant buffer layouts and the declaration builder.
/// </summary>
internal class HlslWriterTests
{
	[Test]
	[Arguments(0x00u, "sampler_PointRepeat")]
	[Arguments(0x01u, "sampler_LinearRepeat")]
	[Arguments(0x54u, "sampler_PointClamp")]
	[Arguments(0x55u, "sampler_LinearClamp")]
	[Arguments(0x155u, "sampler_LinearClampCompare")]
	[Arguments(0x19u, "sampler_LinearMirrorU_ClampV_RepeatW")]
	public async Task InlineSamplerStateBecomesItsName(uint state, string expected)
	{
		await Assert.That(InlineSamplerNames.GetName(state)).IsEqualTo(expected);
	}

	[Test]
	public async Task UnsignedLiteralsOfFloatBitsReadAsFloats()
	{
		using (Assert.Multiple())
		{
			await Assert.That(UShaderFunctionToHlsl.FormatUIntLiteral(0x3F800000)).IsEqualTo("asuint(1.0)");
			await Assert.That(UShaderFunctionToHlsl.FormatUIntLiteral(0xFFFFFFFF)).IsEqualTo("0xFFFFFFFFu");
			await Assert.That(UShaderFunctionToHlsl.FormatUIntLiteral(3)).IsEqualTo("3u");
			await Assert.That(UShaderFunctionToHlsl.FormatIntLiteral(int.MinValue)).IsEqualTo("asint(0x80000000u)");
			await Assert.That(UsilOperand.FormatFloat(BitConverter.Int32BitsToSingle(2))).IsEqualTo("asfloat(2u)");
		}
	}

	[Test]
	public async Task OperandsAreReinterpretedAsTheTypeAnInstructionReads()
	{
		UsilOperand temp = new();
		temp.OperandType = UsilOperandType.TempRegister;
		temp.RegisterIndex = 1;
		temp.Mask = [0, 1];
		temp.Negative = true;

		using (Assert.Multiple())
		{
			await Assert.That(UShaderFunctionToHlsl.Read(temp, UsilValueKind.Float)).IsEqualTo("-tmp1.xy");
			await Assert.That(UShaderFunctionToHlsl.Read(temp, UsilValueKind.Int)).IsEqualTo("-asint(tmp1.xy)");
		}
	}

	[Test]
	public async Task IntegerResultsAreKeptInUnsignedRegisters()
	{
		// and tmp0.x, tmp1.x, 1 makes tmp0.x an integer component; storing small integers in a float variable would let the
		// compiler flush them as denormals.
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.And, Temp(0, 0), Temp(1, 0), new UsilOperand(1)));
		program.Instructions.Add(Instruction(UsilInstructionType.UIntToFloat, Temp(2, 0), Temp(0, 0)));

		string hlsl = WriteFunction(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("uint4 itmp0;");
			await Assert.That(hlsl).Contains("itmp0.x = itmp1.x & 1u;");
			await Assert.That(hlsl).Contains("tmp2.x = float(itmp0.x);");
		}
	}

	[Test]
	public async Task NegatedMoveIntoAnIntegerRegisterIsAFloatOperation()
	{
		// mov_sat tmp0.x, -tmp2.x negates and clamps a float even when tmp0.x also holds integers elsewhere.
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.And, Temp(0, 0), Temp(1, 0), new UsilOperand(1)));
		UsilOperand negated = Temp(2, 0);
		negated.Negative = true;
		UsilInstruction move = Instruction(UsilInstructionType.Move, Temp(0, 0), negated);
		move.Saturate = true;
		program.Instructions.Add(move);

		string hlsl = WriteFunction(program);

		// The second write starts a new value, which is a float.
		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp0.x = saturate(-tmp2.x);");
			await Assert.That(hlsl).DoesNotContain("itmp2");
		}
	}

	[Test]
	public async Task RegisterReusedForAFloatKeepsTheFloatInTheFloatVariable()
	{
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.And, Temp(0, 0), Temp(1, 0), new UsilOperand(1)));
		program.Instructions.Add(Instruction(UsilInstructionType.UIntToFloat, Temp(2, 0), Temp(0, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Multiply, Temp(0, 0), Temp(2, 0), Temp(2, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Move, Temp(3, 0), Temp(0, 0)));

		string hlsl = WriteFunction(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("itmp0.x = itmp1.x & 1u;");
			await Assert.That(hlsl).Contains("tmp0.x = tmp2.x * tmp2.x;");
			await Assert.That(hlsl).Contains("tmp3.x = tmp0.x;");
		}
	}

	[Test]
	public async Task LoopCounterKeepsOneStorageAcrossTheBackEdge()
	{
		// tmp0.x = 0; while (true) { if (tmp1.x) break; tmp0.x = tmp0.x + 1; } tmp2.x = float(tmp0.x)
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.Move, Temp(0, 0), new UsilOperand(0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Loop, null));
		program.Instructions.Add(Instruction(UsilInstructionType.IfTrue, null, Temp(1, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Break, null));
		program.Instructions.Add(Instruction(UsilInstructionType.EndIf, null));
		UsilInstruction increment = Instruction(UsilInstructionType.Add, Temp(0, 0), Temp(0, 0), new UsilOperand(1));
		increment.IsIntVariant = true;
		program.Instructions.Add(increment);
		program.Instructions.Add(Instruction(UsilInstructionType.EndLoop, null));
		program.Instructions.Add(Instruction(UsilInstructionType.UIntToFloat, Temp(2, 0), Temp(0, 0)));

		string hlsl = WriteFunction(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("itmp0.x = 0u;");
			await Assert.That(hlsl).Contains("itmp0.x = asuint(asint(itmp0.x) + 1);");
			await Assert.That(hlsl).Contains("tmp2.x = float(itmp0.x);");
		}
	}

	[Test]
	public async Task RepeatedImmediateLanesBecomeAScalarWhereAllowed()
	{
		UsilOperand immediate = new();
		immediate.OperandType = UsilOperandType.ImmediateFloat;
		immediate.ImmFloat = [2.2f, 2.2f, 2.2f];
		immediate.Mask = [0, 1, 2];

		using (Assert.Multiple())
		{
			await Assert.That(UShaderFunctionToHlsl.Read(immediate, UsilValueKind.Float, true)).IsEqualTo("2.2");
			await Assert.That(UShaderFunctionToHlsl.Read(immediate, UsilValueKind.Float)).IsEqualTo("float3(2.2, 2.2, 2.2)");
		}
	}

	[Test]
	public async Task KeywordLinesGroupExclusiveKeywordsAndAddTheEmptyOption()
	{
		List<ShaderKeywordSet> sets =
		[
			ShaderKeywordSet.Empty,
			new(["FOG_LINEAR"]),
			new(["FOG_EXP"]),
			new(["FOG_LINEAR", "_NORMALMAP"]),
			new(["INSTANCING_ON"]),
		];
		string[] order = ["FOG_LINEAR", "FOG_EXP", "INSTANCING_ON", "_NORMALMAP"];

		List<string> lines = KeywordPragmaBuilder.Build(sets, k => Array.IndexOf(order, k), k => k == "_NORMALMAP");

		await Assert.That(lines).IsEquivalentTo(new string[]
		{
			"#pragma multi_compile_instancing",
			"#pragma multi_compile __ FOG_LINEAR FOG_EXP",
			"#pragma shader_feature_local __ _NORMALMAP",
		});
	}

	[Test]
	public async Task KeywordsThatAlwaysAppearGetNoEmptyOption()
	{
		List<ShaderKeywordSet> sets = [new(["A"]), new(["B"])];

		List<string> lines = KeywordPragmaBuilder.Build(sets, k => k == "A" ? 0 : 1, _ => false);

		await Assert.That(lines).IsEquivalentTo(new string[] { "#pragma multi_compile A B" });
	}

	[Test]
	public async Task LayoutPadsGapsSoMembersKeepTheirOffsets()
	{
		ConstantBufferLayout layout = new();
		layout.Add(new ConstantBuffer("UnityPerMaterial", 96, false,
		[
			new ConstantBufferParameter("_BaseColor", ShaderParamType.Float, 1, 4, false, 0, 16),
			new ConstantBufferParameter("_Cutoff", ShaderParamType.Float, 1, 1, false, 0, 40),
			new ConstantBufferParameter("_Offsets", ShaderParamType.Float, 1, 1, false, 2, 48),
		], []), true);

		List<string> lines = layout.WriteMembers("_pad", true);

		await Assert.That(lines).IsEquivalentTo(new string[]
		{
			"float4 _pad0;",
			"float4 _BaseColor;",
			"float2 _pad32;",
			"float _Cutoff;",
			"float _pad44;",
			"float _Offsets[2];",
			"float3 _pad68;",
			"float4 _pad80;",
		});
	}

	[Test]
	public async Task NamedBufferWithTwoSizesIsAConflict()
	{
		ConstantBufferLayout layout = new();
		layout.Add(new ConstantBuffer("LightShadows", 528, false, [new ConstantBufferParameter("_A", ShaderParamType.Float, 1, 4, false, 0, 0)], []), true);
		layout.Add(new ConstantBuffer("LightShadows", 1024, false, [new ConstantBufferParameter("_A", ShaderParamType.Float, 1, 4, false, 0, 0)], []), true);

		await Assert.That(layout.HasConflict).IsTrue();
	}

	[Test]
	public async Task SharedDeclarationsAreWrittenOnceAndConflictingOnesPerVariant()
	{
		HlslDeclarationBuilder.Stage first = CreateStage(16, "_Color", 0);
		HlslDeclarationBuilder.Stage second = CreateStage(16, "_Color", 32);

		HlslDeclarationBuilder builder = new([[first], [second]]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).Contains("Texture2D _MainTex;");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("cbuffer UnityPerMaterial");
			await Assert.That(builder.VariantDeclarations[0]).Contains("\tfloat4 _Color;");
			await Assert.That(builder.VariantDeclarations[1]).Contains("\tfloat4 _UnityPerMaterialPadding0[2];");
		}
	}

	[Test]
	public async Task GlobalsWithAnotherSizeAreDeclaredPerVariant()
	{
		// A variant that declares more globals has a larger $Globals; each variant keeps its own size.
		HlslDeclarationBuilder.Stage small = CreateGlobalsStage(32);
		HlslDeclarationBuilder.Stage large = CreateGlobalsStage(64);

		HlslDeclarationBuilder builder = new([[small], [large]]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("_Color");
			await Assert.That(builder.VariantDeclarations[0]).IsEqualTo("float4 _GlobalsPadding0;\nfloat4 _Color;\n");
			await Assert.That(builder.VariantDeclarations[1]).IsEqualTo("float4 _GlobalsPadding0;\nfloat4 _Color;\nfloat4 _GlobalsPadding32[2];\n");
		}
	}

	[Test]
	public async Task TexturesInDifferentOrdersGetExplicitRegisters()
	{
		HlslDeclarationBuilder.Stage first = CreateTextureStage(("_A", 0), ("_B", 1));
		HlslDeclarationBuilder.Stage second = CreateTextureStage(("_B", 0), ("_A", 1));

		HlslDeclarationBuilder builder = new([[first], [second]]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.VariantDeclarations[0]).Contains("Texture2D _A : register(t0);");
			await Assert.That(builder.VariantDeclarations[1]).Contains("Texture2D _A : register(t1);");
		}
	}

	[Test]
	public async Task TexturesInTheSameOrderNeedNoRegisters()
	{
		HlslDeclarationBuilder.Stage first = CreateTextureStage(("_A", 0), ("_B", 1));
		HlslDeclarationBuilder.Stage second = CreateTextureStage(("_B", 0));

		HlslDeclarationBuilder builder = new([[first], [second]]);
		builder.Build(0);

		await Assert.That(builder.GlobalDeclarations).IsEqualTo("Texture2D _A;\nTexture2D _B;\n");
	}

	private static UsilOperand Temp(int register, int lane)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.TempRegister;
		operand.RegisterIndex = register;
		operand.Mask = [lane];
		return operand;
	}

	private static UsilInstruction Instruction(UsilInstructionType type, UsilOperand? dest, params UsilOperand[] sources)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		instruction.DestOperand = dest;
		instruction.SrcOperands.AddRange(sources);
		return instruction;
	}

	private static string WriteFunction(UShaderProgram program)
	{
		new UsilRegisterStorageAnalyzer().Run(program, new ShaderParameters());
		HlslFunctionInterface functionInterface = new("fout main()", "fout", [], []);
		return new UShaderFunctionToHlsl(program, functionInterface, 0).WriteFunction();
	}

	private static HlslDeclarationBuilder.Stage CreateStage(int size, string member, int offset)
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityPerMaterial", Math.Max(size, offset + 16), false, [new ConstantBufferParameter(member, ShaderParamType.Float, 1, 4, false, 0, offset)], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityPerMaterial", 0, 0));
		parameters.Textures.Add(new TextureParameter("_MainTex", 0, -1, false, 2));
		UShaderProgram program = new();
		program.Resources[0] = new UsilResource(0, UsilResourceType.Texture2D, "float4", UsilValueKind.Float, 0, 0, false);
		return new HlslDeclarationBuilder.Stage(program, parameters);
	}

	private static HlslDeclarationBuilder.Stage CreateGlobalsStage(int size)
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("$Globals", size, false, [new ConstantBufferParameter("_Color", ShaderParamType.Float, 1, 4, false, 0, 16)], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("$Globals", 0, 0));
		return new HlslDeclarationBuilder.Stage(new UShaderProgram(), parameters);
	}

	private static HlslDeclarationBuilder.Stage CreateTextureStage(params (string Name, int Register)[] textures)
	{
		ShaderParameters parameters = new();
		UShaderProgram program = new();
		foreach ((string name, int register) in textures)
		{
			parameters.Textures.Add(new TextureParameter(name, register, -1, false, 2));
			program.Resources[register] = new UsilResource(register, UsilResourceType.Texture2D, "float4", UsilValueKind.Float, 0, 0, false);
		}
		return new HlslDeclarationBuilder.Stage(program, parameters);
	}
}
