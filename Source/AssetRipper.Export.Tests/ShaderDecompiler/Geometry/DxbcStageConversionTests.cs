using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using System.Buffers.Binary;
using System.Text;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Tests for the geometry, hull and domain declarations, operands and phases on hand-built tokens, so they run on every platform.
/// </summary>
internal class DxbcStageConversionTests
{
	private const uint GeometryShader50 = (2u << 16) | 0x50;
	private const uint HullShader50 = (3u << 16) | 0x50;
	private const uint DomainShader50 = (4u << 16) | 0x50;

	[Test]
	public async Task GeometryShaderDeclarationsAreDecoded()
	{
		uint[] tokens =
		[
			GeometryShader50, 0,
			Token(Opcode.dcl_inputprimitive, 1, 7),
			Token(Opcode.dcl_outputtopology, 1, 5),
			Token(Opcode.dcl_maxout, 2), 12,
			Token(Opcode.dcl_gsinstances, 2), 4,
		];

		ShdrProgram program = ShdrProgram.Parse(ToBytes(tokens));

		using (Assert.Multiple())
		{
			await Assert.That(program.ProgramType).IsEqualTo(DxbcProgramType.Geometry);
			await Assert.That(program.Instructions[0].Declaration?.InputPrimitive).IsEqualTo(Primitive.triangleadj);
			await Assert.That(program.Instructions[1].Declaration?.OutputTopology).IsEqualTo(PrimitiveTopology.trianglestrip);
			await Assert.That(program.Instructions[2].Declaration?.Count).IsEqualTo(12);
			await Assert.That(program.Instructions[3].Declaration?.Count).IsEqualTo(4);
		}
	}

	[Test]
	public async Task TessellationDeclarationsAreDecoded()
	{
		uint[] tokens =
		[
			HullShader50, 0,
			Token(Opcode.dcl_input_control_point_count, 1, 32),
			Token(Opcode.dcl_tessellator_domain, 1, 3),
			Token(Opcode.dcl_tessellator_paritioning, 1, 4),
			Token(Opcode.dcl_tessellator_output_primitive, 1, 4),
			Token(Opcode.dcl_hs_max_tessfactor, 2), BitConverter.SingleToUInt32Bits(15.5f),
			Token(Opcode.dcl_hs_fork_phase_instance_count, 2), 3,
		];

		ShdrProgram program = ShdrProgram.Parse(ToBytes(tokens));

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions[0].Declaration?.Count).IsEqualTo(32);
			await Assert.That(program.Instructions[1].Declaration?.TessellatorDomain).IsEqualTo(TessDomain.domain_quad);
			await Assert.That(program.Instructions[2].Declaration?.TessellatorPartitioning).IsEqualTo(TessPartitioning.fractional_even);
			await Assert.That(program.Instructions[3].Declaration?.TessellatorOutputPrimitive).IsEqualTo(TessOutputPrimitive.triangle_ccw);
			await Assert.That(program.Instructions[4].Declaration?.MaxTessFactor).IsEqualTo(15.5f);
			await Assert.That(program.Instructions[5].Declaration?.Count).IsEqualTo(3);
		}
	}

	[Test]
	public async Task GeometryShaderVerticesAndStreamsBecomeUsil()
	{
		UShaderProgram program = Convert(CreateGeometryShader());
		UsilStageInfo? info = program.StageInfo;
		UsilOperand source = program.Instructions[0].SrcOperands[0];

		using (Assert.Multiple())
		{
			await Assert.That(program.ShaderFunctionType).IsEqualTo(UShaderFunctionType.Geometry);
			await Assert.That(info?.InputPrimitive).IsEqualTo("triangle");
			await Assert.That(info?.InputVertexCount).IsEqualTo(3);
			await Assert.That(info?.OutputStreamType).IsEqualTo("TriangleStream");
			await Assert.That(info?.MaxVertexCount).IsEqualTo(3);
			await Assert.That(info?.Streams).IsEquivalentTo(new[] { 0 });
			await Assert.That(source.OperandType).IsEqualTo(UsilOperandType.InputControlPointRegister);
			await Assert.That(source.RegisterIndex).IsEqualTo(0);
			await Assert.That(source.ArrayIndex).IsEqualTo(2);
			await Assert.That(source.ToString()).IsEqualTo("icp0[2]");
			await Assert.That(program.Instructions.Select(i => i.InstructionType)).IsEquivalentTo(new[]
			{
				UsilInstructionType.Move, UsilInstructionType.EmitVertex, UsilInstructionType.CutPrimitive, UsilInstructionType.Return,
			}, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task HullShaderIsSplitIntoPhases()
	{
		UShaderProgram program = Convert(CreateHullShader());
		UsilStageInfo? info = program.StageInfo;

		using (Assert.Multiple())
		{
			await Assert.That(program.ShaderFunctionType).IsEqualTo(UShaderFunctionType.Hull);
			await Assert.That(info?.HasControlPointPhase).IsFalse();
			await Assert.That(info?.InputControlPointCount).IsEqualTo(3);
			await Assert.That(info?.OutputControlPointCount).IsEqualTo(3);
			await Assert.That(info?.Domain).IsEqualTo("tri");
			await Assert.That(info?.Partitioning).IsEqualTo("fractional_odd");
			await Assert.That(info?.OutputTopology).IsEqualTo("triangle_cw");
			await Assert.That(info?.MaxTessFactor).IsEqualTo(64f);
			await Assert.That(info?.Phases.Count).IsEqualTo(2);
			await Assert.That(info?.Phases[0].IsJoin).IsFalse();
			await Assert.That(info?.Phases[0].InstanceCount).IsEqualTo(3);
			await Assert.That(info?.Phases[1].IsJoin).IsTrue();
			await Assert.That(info?.Phases[0].Program.Instructions[0].DestOperand?.ToString()).IsEqualTo("pc[0].x");
			await Assert.That(info?.Phases[1].Program.Instructions[0].SrcOperands[0].ToString()).IsEqualTo("pc[0].x");
		}
	}

	[Test]
	public async Task DomainShaderReadsControlPointsPatchConstantsAndTheDomainLocation()
	{
		UShaderProgram program = Convert(CreateDomainShader());

		using (Assert.Multiple())
		{
			await Assert.That(program.ShaderFunctionType).IsEqualTo(UShaderFunctionType.Domain);
			await Assert.That(program.StageInfo?.Domain).IsEqualTo("quad");
			await Assert.That(program.StageInfo?.InputControlPointCount).IsEqualTo(4);
			await Assert.That(program.Instructions[0].SrcOperands[0].ToString()).IsEqualTo("icp1[3].x");
			await Assert.That(program.Instructions[0].SrcOperands[1].ToString()).IsEqualTo("vDomain.y");
			await Assert.That(program.Instructions[0].SrcOperands[2].ToString()).IsEqualTo("pc[4].x");
		}
	}

	[Test]
	public async Task GeometryFunctionAppendsEveryEmittedVertex()
	{
		UShaderProgram program = Convert(CreateGeometryShader());
		string hlsl = Write(new HlslStageChainWriter(null, null, null, program, null));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("[maxvertexcount(3)]");
			await Assert.That(hlsl).Contains("void geom(triangle v2g i[3], inout TriangleStream<g2f> stream)");
			await Assert.That(hlsl).Contains("#define geom_icp0(i, k) float4(0.0, 0.0, 0.0, 0.0)");
			await Assert.That(hlsl).Contains("out0 = geom_icp0(i, 2);");
			await Assert.That(hlsl).Contains("stream.Append(o);");
			await Assert.That(hlsl).Contains("stream.RestartStrip();");
			await Assert.That(hlsl).Contains("return;");
		}
	}

	[Test]
	public async Task HullFunctionsCallEveryPhase()
	{
		UShaderProgram hull = Convert(CreateHullShader());
		UShaderProgram domain = Convert(CreateDomainShader());
		string hlsl = Write(new HlslStageChainWriter(null, hull, domain, null, null));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("void hull_fork0(inout float4 pc[1])");
			await Assert.That(hlsl).Contains("void hull_join0(inout float4 pc[1])");
			await Assert.That(hlsl).Contains("[unroll] for (uint f = 0u; f < 3u; f++)");
			await Assert.That(hlsl).Contains("hull_join0(pc);");
			await Assert.That(hlsl).Contains("[domain(\"tri\")]");
			await Assert.That(hlsl).Contains("[partitioning(\"fractional_odd\")]");
			await Assert.That(hlsl).Contains("[outputtopology(\"triangle_cw\")]");
			await Assert.That(hlsl).Contains("[outputcontrolpoints(3)]");
			await Assert.That(hlsl).Contains("[maxtessfactor(64.0)]");
			await Assert.That(hlsl).Contains("return ip[vOutputControlPointID];");
			await Assert.That(hlsl).Contains("[domain(\"quad\")]");
			await Assert.That(hlsl).Contains("float2 vDomain : SV_DomainLocation");
		}
	}

	[Test]
	public async Task RelativeOutputIndexOfAGeometryShaderFailsTheStage()
	{
		// mov o[r0.x + 1].x, l(1.0): the output registers are separate variables, so a computed index cannot be written.
		DxbcContainer container = CreateContainer(
		[
			GeometryShader50, 0,
			Token(Opcode.mov, 7), MaskOperand(Operand.Output, 0x1, 1) | (3u << 22), 1, SelectOperand(Operand.Temp, 0), 0, ScalarImmediate(), BitConverter.SingleToUInt32Bits(1f),
			Token(Opcode.ret, 1),
		]);

		await Assert.That(() => Convert(container)).Throws<DxbcException>().WithMessageContaining("relative output", StringComparison.Ordinal);
	}

	[Test]
	public async Task OnlyOneOfHullAndDomainIsRejected()
	{
		UShaderProgram hull = Convert(CreateHullShader());

		await Assert.That(() => new HlslStageChainWriter(null, hull, null, null, null)).Throws<InvalidOperationException>();
	}

	[Test]
	public async Task CompleteStageProgramsHaveEveryDeclaration()
	{
		using (Assert.Multiple())
		{
			await Assert.That(HlslStageChainWriter.FindMissingDeclaration(Convert(CreateGeometryShader()), UShaderFunctionType.Geometry)).IsNull();
			await Assert.That(HlslStageChainWriter.FindMissingDeclaration(Convert(CreateHullShader()), UShaderFunctionType.Hull)).IsNull();
			await Assert.That(HlslStageChainWriter.FindMissingDeclaration(Convert(CreateDomainShader()), UShaderFunctionType.Domain)).IsNull();
		}
	}

	[Test]
	public async Task MissingStageDeclarationsAreFound()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindMissing(CreateGeometryShader(), UShaderFunctionType.Geometry, i => i.InputVertexCount = 0)).IsEqualTo("The geometry program declares no input primitive.");
			await Assert.That(FindMissing(CreateGeometryShader(), UShaderFunctionType.Geometry, i => i.MaxVertexCount = 0)).IsEqualTo("The geometry program declares no maximum vertex count.");
			await Assert.That(FindMissing(CreateGeometryShader(), UShaderFunctionType.Geometry, i => i.OutputStreamType = string.Empty)).IsEqualTo("The geometry program emits vertices but declares no output topology.");
			await Assert.That(FindMissing(CreateHullShader(), UShaderFunctionType.Hull, i => i.Partitioning = string.Empty)).IsEqualTo("The hull program declares no tessellator domain, partitioning or output primitive.");
			await Assert.That(FindMissing(CreateHullShader(), UShaderFunctionType.Hull, i => i.OutputControlPointCount = 0)).IsEqualTo("The hull program declares no input or output control point count.");
			await Assert.That(FindMissing(CreateDomainShader(), UShaderFunctionType.Domain, i => i.Domain = string.Empty)).IsEqualTo("The domain program declares no tessellator domain.");
			await Assert.That(FindMissing(CreateDomainShader(), UShaderFunctionType.Domain, i => i.InputControlPointCount = 0)).IsNull().Because("a domain program that reads no control points declares 0");
		}
	}

	[Test]
	public async Task GeometryProgramThatNeverEmitsNeedsNoOutputTopology()
	{
		// dcl_inputprimitive point; dcl_maxout 1; ret: the compiler declares no output topology for a program without emits.
		UShaderProgram program = Convert(CreateContainer(
		[
			GeometryShader50, 0,
			Token(Opcode.dcl_inputprimitive, 1, 1),
			Token(Opcode.dcl_maxout, 2), 1,
			Token(Opcode.ret, 1),
		]));

		using (Assert.Multiple())
		{
			await Assert.That(program.StageInfo?.OutputStreamType).IsEqualTo(string.Empty);
			await Assert.That(HlslStageChainWriter.FindMissingDeclaration(program, UShaderFunctionType.Geometry)).IsNull();
			await Assert.That(Write(new HlslStageChainWriter(null, null, null, program, null))).Contains("void geom(point v2g i[1]");
		}
	}

	[Test]
	public async Task ProgramWithoutStageDeclarationsIsRejectedInsteadOfGuessed()
	{
		UShaderProgram geometry = new();
		geometry.ShaderFunctionType = UShaderFunctionType.Geometry;
		UShaderProgram hull = Convert(CreateHullShader());
		UShaderProgram domain = Convert(CreateDomainShader());
		domain.StageInfo = null;

		using (Assert.Multiple())
		{
			await Assert.That(() => new HlslStageChainWriter(null, null, null, geometry, null)).Throws<InvalidOperationException>()
				.WithMessage("The geometry program has no stage declarations.", StringComparison.Ordinal);
			await Assert.That(() => new HlslStageChainWriter(null, hull, domain, null, null)).Throws<InvalidOperationException>()
				.WithMessage("The domain program has no stage declarations.", StringComparison.Ordinal);
			await Assert.That(HlslStageChainWriter.FindMissingDeclaration(hull, UShaderFunctionType.Geometry)).IsEqualTo("The geometry program declares no input primitive.")
				.Because("the declarations are checked for the stage the program is written as");
		}
	}

	[Test]
	public async Task DomainProgramWithoutControlPointsGetsNoOutputPatch()
	{
		// dcl_input_control_point_count 0; dcl_tessellator_domain domain_tri; mov r0.x, vDomain.x; ret
		UShaderProgram domain = Convert(CreateContainer(
		[
			DomainShader50, 0,
			Token(Opcode.dcl_input_control_point_count, 1, 0),
			Token(Opcode.dcl_tessellator_domain, 1, 2),
			Token(Opcode.dcl_temps, 2), 1,
			Token(Opcode.mov, 4), MaskOperand(Operand.Temp, 0x1, 1), 0, SelectOperandWithoutIndex(Operand.InputDomainPoint, 0),
			Token(Opcode.ret, 1),
		]));
		string hlsl = Write(new HlslStageChainWriter(null, Convert(CreateHullShader()), domain, null, null));

		using (Assert.Multiple())
		{
			await Assert.That(domain.StageInfo?.InputControlPointCount).IsEqualTo(0);
			await Assert.That(hlsl).Contains("domain(float3 vDomain : SV_DomainLocation)");
			await Assert.That(hlsl).DoesNotContain("OutputPatch<");
		}
	}

	[Test]
	public async Task StageDeclarationsAreComparedByValue()
	{
		ShdrProgram original = ShdrProgram.Parse(ToBytes(
		[
			GeometryShader50, 0,
			Token(Opcode.dcl_inputprimitive, 1, 7),
			Token(Opcode.dcl_outputtopology, 1, 5),
			Token(Opcode.dcl_maxout, 2), 12,
			Token(Opcode.dcl_gsinstances, 2), 4,
		]));
		ShdrProgram recompiled = ShdrProgram.Parse(ToBytes(
		[
			GeometryShader50, 0,
			Token(Opcode.dcl_gsinstances, 2), 4,
			Token(Opcode.dcl_inputprimitive, 1, 7),
			Token(Opcode.dcl_outputtopology, 1, 5),
			Token(Opcode.dcl_maxout, 2), 6,
		]));
		List<string> mismatches = [];

		using (Assert.Multiple())
		{
			await Assert.That(StageDeclarationComparer.Describe(original)).IsEquivalentTo(new[]
			{
				"dcl_gsinstances 4", "dcl_inputprimitive triangleadj", "dcl_maxout 12", "dcl_outputtopology trianglestrip",
			}, CollectionOrdering.Matching);
			await Assert.That(StageDeclarationComparer.Matches(original, original, mismatches)).IsTrue();
			await Assert.That(StageDeclarationComparer.Matches(original, recompiled, mismatches)).IsFalse();
			await Assert.That(mismatches.Count).IsEqualTo(1);
			await Assert.That(mismatches[0]).Contains("dcl_maxout 12, dcl_outputtopology trianglestrip vs");
			await Assert.That(mismatches[0]).Contains("dcl_maxout 6");
		}
	}

	private static string? FindMissing(DxbcContainer container, UShaderFunctionType stage, Action<UsilStageInfo> change)
	{
		UShaderProgram program = Convert(container);
		change(program.StageInfo!);
		return HlslStageChainWriter.FindMissingDeclaration(program, stage);
	}

	private static string Write(HlslStageChainWriter writer)
	{
		StringBuilder builder = new();
		writer.Write(builder, 0);
		return builder.ToString();
	}

	private static UShaderProgram Convert(DxbcContainer container)
	{
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		return converter.Shader;
	}

	private static DxbcContainer CreateGeometryShader()
	{
		// mov o0.xyzw, v[2][0].xyzw; emit_stream m0; cut_stream m0; ret
		return CreateContainer(
		[
			GeometryShader50, 0,
			Token(Opcode.dcl_inputprimitive, 1, 3),
			Token(Opcode.dcl_stream, 3), StreamOperand(), 0,
			Token(Opcode.dcl_outputtopology, 1, 5),
			Token(Opcode.dcl_maxout, 2), 3,
			Token(Opcode.mov, 6), MaskOperand(Operand.Output, 0xF, 1), 0, SwizzleOperand(Operand.Input, 2), 2, 0,
			Token(Opcode.emit_stream, 3), StreamOperand(), 0,
			Token(Opcode.cut_stream, 3), StreamOperand(), 0,
			Token(Opcode.ret, 1),
		]);
	}

	private static DxbcContainer CreateHullShader()
	{
		// A fork phase with three instances that writes o0.x, and a join phase that reads vpc0.x into o0.x.
		return CreateContainer(
		[
			HullShader50, 0,
			Token(Opcode.hs_decls, 1),
			Token(Opcode.dcl_input_control_point_count, 1, 3),
			Token(Opcode.dcl_output_control_point_count, 1, 3),
			Token(Opcode.dcl_tessellator_domain, 1, 2),
			Token(Opcode.dcl_tessellator_paritioning, 1, 3),
			Token(Opcode.dcl_tessellator_output_primitive, 1, 3),
			Token(Opcode.dcl_hs_max_tessfactor, 2), BitConverter.SingleToUInt32Bits(64f),
			Token(Opcode.hs_fork_phase, 1),
			Token(Opcode.dcl_hs_fork_phase_instance_count, 2), 3,
			Token(Opcode.mov, 5), MaskOperand(Operand.Output, 0x1, 1), 0, ScalarImmediate(), BitConverter.SingleToUInt32Bits(1f),
			Token(Opcode.ret, 1),
			Token(Opcode.hs_join_phase, 1),
			Token(Opcode.mov, 5), MaskOperand(Operand.Output, 0x1, 1), 0, SelectOperand(Operand.InputPatchConstant, 0), 0,
			Token(Opcode.ret, 1),
		]);
	}

	private static DxbcContainer CreateDomainShader()
	{
		// mad r0.x, vicp[3][1].x, vDomain.y, vpc4.x; ret
		return CreateContainer(
		[
			DomainShader50, 0,
			Token(Opcode.dcl_input_control_point_count, 1, 4),
			Token(Opcode.dcl_tessellator_domain, 1, 3),
			Token(Opcode.dcl_temps, 2), 1,
			Token(Opcode.mad, 9), MaskOperand(Operand.Temp, 0x1, 1), 0, SelectOperand(Operand.InputControlPoint, 0, 2), 3, 1,
			SelectOperandWithoutIndex(Operand.InputDomainPoint, 1), SelectOperand(Operand.InputPatchConstant, 0), 4,
			Token(Opcode.ret, 1),
		]);
	}

	private static uint Token(Opcode opcode, uint length, uint controls = 0)
	{
		return (uint)opcode | (controls << 11) | (length << 24);
	}

	private static uint MaskOperand(Operand type, uint mask, uint dimensions)
	{
		return 0x2u | (mask << 4) | ((uint)type << 12) | (dimensions << 20);
	}

	private static uint SwizzleOperand(Operand type, uint dimensions)
	{
		return 0x2u | (1u << 2) | (0xE4u << 4) | ((uint)type << 12) | (dimensions << 20);
	}

	private static uint SelectOperand(Operand type, uint component, uint dimensions = 1)
	{
		return 0x2u | (2u << 2) | (component << 4) | ((uint)type << 12) | (dimensions << 20);
	}

	private static uint SelectOperandWithoutIndex(Operand type, uint component)
	{
		return SelectOperand(type, component, 0);
	}

	private static uint StreamOperand()
	{
		return ((uint)Operand.Stream << 12) | (1u << 20);
	}

	private static uint ScalarImmediate()
	{
		return 0x1u | ((uint)Operand.Immediate32 << 12);
	}

	private static byte[] ToBytes(uint[] tokens)
	{
		tokens[1] = (uint)tokens.Length;
		byte[] bytes = new byte[tokens.Length * 4];
		for (int i = 0; i < tokens.Length; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), tokens[i]);
		}
		return bytes;
	}

	/// <summary>
	/// A DXBC container with only a SHEX chunk; the signatures are empty.
	/// </summary>
	private static DxbcContainer CreateContainer(uint[] tokens)
	{
		byte[] program = ToBytes(tokens);
		ShaderBlobBuilder builder = new();
		builder.Int(unchecked((int)DxbcContainer.Magic));
		builder.Int(0).Int(0).Int(0).Int(0);
		builder.Int(1);
		builder.Int(32 + 4 + 8 + program.Length);
		builder.Int(1);
		builder.Int(36);
		builder.Bytes(Encoding.ASCII.GetBytes("SHEX"));
		builder.Int(program.Length);
		builder.Bytes(program);
		return DxbcContainer.Parse(builder.ToArray());
	}
}
