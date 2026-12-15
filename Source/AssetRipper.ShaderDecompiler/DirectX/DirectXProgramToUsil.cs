using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// Converts the tokenized program of a DXBC container to USIL.
/// </summary>
/// <remarks>
/// <para>
/// Immediates keep their exact bits. Whether a lane is written as a float or an integer depends on the instruction:
/// float ALU instructions take float literals, integer and bitwise instructions take integer literals, and only the
/// typeless moves fall back to guessing from the bit pattern.
/// </para>
/// <para>
/// Instructions that have no USIL equivalent are kept as comments and listed in <see cref="UShaderProgram.UnsupportedInstructions"/>.
/// </para>
/// </remarks>
/// <param name="container">The parsed DXBC container.</param>
internal sealed partial class DirectXProgramToUsil(DxbcContainer container)
{

	/// <summary>
	/// The converted program.
	/// </summary>
	public UShaderProgram Shader { get; } = new();

	private List<UsilInstruction> Instructions => Shader.Instructions;

	/// <summary>
	/// The type the immediate constant buffer is declared with, see <see cref="AddImmediateConstantBuffer"/>.
	/// </summary>
	private UsilValueKind immediateConstantBufferKind = UsilValueKind.UInt;

	/// <summary>
	/// The bits of -0.0, which are also the sign mask of integer code.
	/// </summary>
	private const uint NegativeZeroBits = 0x80000000;

	/// <summary>
	/// How the immediates of an operand are typed.
	/// </summary>
	private enum ImmediateKind
	{
		Float,
		Int,
		Typeless,
	}

	/// <summary>
	/// Converts the program, its inputs and its outputs.
	/// </summary>
	public void Convert()
	{
		Shader.ShaderFunctionType = container.Program.ProgramType switch
		{
			DxbcProgramType.Vertex => UShaderFunctionType.Vertex,
			DxbcProgramType.Pixel => UShaderFunctionType.Fragment,
			DxbcProgramType.Compute => UShaderFunctionType.Compute,
			DxbcProgramType.Geometry => UShaderFunctionType.Geometry,
			DxbcProgramType.Hull => UShaderFunctionType.Hull,
			DxbcProgramType.Domain => UShaderFunctionType.Domain,
			_ => UShaderFunctionType.Unknown,
		};
		if (Shader.ShaderFunctionType == UShaderFunctionType.Hull)
		{
			ConvertHull();
			return;
		}
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			ConvertInstruction(instruction);
		}
		ConvertSignature(container.InputSignature, false);
		ConvertSignature(container.OutputSignature, true);
		ResolveMemoryAccesses();
		ConvertStageSignatures();
	}

	private void ConvertSignature(DxbcSignature signature, bool isOutput)
	{
		foreach (DxbcSignatureElement element in signature.Elements)
		{
			(isOutput ? Shader.Outputs : Shader.Inputs).Add(CreateInputOutput(element, isOutput));
		}
	}

	/// <summary>
	/// Creates the USIL input or output of a signature element.
	/// </summary>
	private static UsilInputOutput CreateInputOutput(DxbcSignatureElement element, bool isOutput)
	{
		return new UsilInputOutput(
			HlslNamingUtils.GetFormatName(element),
			isOutput ? HlslNamingUtils.GetOutputName(element) : HlslNamingUtils.GetInputName(element),
			HlslNamingUtils.GetSemantic(element),
			element.Register,
			element.Mask,
			isOutput,
			element.ComponentType switch
			{
				1 => UsilValueKind.UInt,
				2 => UsilValueKind.Int,
				_ => UsilValueKind.Float,
			},
			element.SemanticName,
			element.SemanticIndex,
			element.SystemValue);
	}

	private void ConvertInstruction(ShdrInstruction inst)
	{
		switch (inst.Opcode)
		{
			case Opcode.mov:
				Simple(inst, UsilInstructionType.Move, ImmediateKind.Typeless);
				break;
			case Opcode.movc:
				MoveConditional(inst);
				break;
			case Opcode.swapc:
				SwapConditional(inst);
				break;
			case Opcode.add:
				Simple(inst, UsilInstructionType.Add, ImmediateKind.Float);
				break;
			case Opcode.iadd:
				Simple(inst, UsilInstructionType.Add, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.mul:
				Simple(inst, UsilInstructionType.Multiply, ImmediateKind.Float);
				break;
			case Opcode.imul:
			case Opcode.umul:
				WideMultiply(inst);
				break;
			case Opcode.div:
				Simple(inst, UsilInstructionType.Divide, ImmediateKind.Float);
				break;
			case Opcode.udiv:
				UnsignedDivide(inst);
				break;
			case Opcode.mad:
				Simple(inst, UsilInstructionType.MultiplyAdd, ImmediateKind.Float);
				break;
			case Opcode.imad:
				Simple(inst, UsilInstructionType.MultiplyAdd, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.umad:
				Simple(inst, UsilInstructionType.MultiplyAdd, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.and:
				Simple(inst, UsilInstructionType.And, ImmediateKind.Int);
				break;
			case Opcode.or:
				Simple(inst, UsilInstructionType.Or, ImmediateKind.Int);
				break;
			case Opcode.xor:
				Simple(inst, UsilInstructionType.Xor, ImmediateKind.Int);
				break;
			case Opcode.not:
				Simple(inst, UsilInstructionType.Not, ImmediateKind.Int);
				break;
			case Opcode.ftoi:
				Simple(inst, UsilInstructionType.FloatToInt, ImmediateKind.Float);
				break;
			case Opcode.ftou:
				Simple(inst, UsilInstructionType.FloatToUInt, ImmediateKind.Float);
				break;
			case Opcode.itof:
				Simple(inst, UsilInstructionType.IntToFloat, ImmediateKind.Int);
				break;
			case Opcode.utof:
				Simple(inst, UsilInstructionType.UIntToFloat, ImmediateKind.Int);
				break;
			case Opcode.min:
				Simple(inst, UsilInstructionType.Minimum, ImmediateKind.Float);
				break;
			case Opcode.imin:
				Simple(inst, UsilInstructionType.Minimum, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.umin:
				Simple(inst, UsilInstructionType.Minimum, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.max:
				Simple(inst, UsilInstructionType.Maximum, ImmediateKind.Float);
				break;
			case Opcode.imax:
				Simple(inst, UsilInstructionType.Maximum, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.umax:
				Simple(inst, UsilInstructionType.Maximum, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.sqrt:
				Simple(inst, UsilInstructionType.SquareRoot, ImmediateKind.Float);
				break;
			case Opcode.rsq:
				Simple(inst, UsilInstructionType.SquareRootReciprocal, ImmediateKind.Float);
				break;
			case Opcode.log:
				Simple(inst, UsilInstructionType.Logarithm2, ImmediateKind.Float);
				break;
			case Opcode.exp:
				Simple(inst, UsilInstructionType.Exponent2, ImmediateKind.Float);
				break;
			case Opcode.rcp:
				Simple(inst, UsilInstructionType.Reciprocal, ImmediateKind.Float);
				break;
			case Opcode.frc:
				Simple(inst, UsilInstructionType.Fractional, ImmediateKind.Float);
				break;
			case Opcode.ineg:
				IntegerNegate(inst);
				break;
			case Opcode.round_ni:
				Simple(inst, UsilInstructionType.Floor, ImmediateKind.Float);
				break;
			case Opcode.round_pi:
				Simple(inst, UsilInstructionType.Ceiling, ImmediateKind.Float);
				break;
			case Opcode.round_ne:
				Simple(inst, UsilInstructionType.Round, ImmediateKind.Float);
				break;
			case Opcode.round_z:
				Simple(inst, UsilInstructionType.Truncate, ImmediateKind.Float);
				break;
			case Opcode.sincos:
				SinCos(inst);
				break;
			case Opcode.ishl:
				Simple(inst, UsilInstructionType.ShiftLeft, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.ishr:
				Simple(inst, UsilInstructionType.ShiftRight, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.ushr:
				Simple(inst, UsilInstructionType.ShiftRight, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.bfi:
				Simple(inst, UsilInstructionType.BitFieldInsert, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.ubfe:
				Simple(inst, UsilInstructionType.BitFieldExtractUnsigned, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.ibfe:
				Simple(inst, UsilInstructionType.BitFieldExtractSigned, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.bfrev:
				Simple(inst, UsilInstructionType.BitReverse, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.countbits:
				Simple(inst, UsilInstructionType.CountBits, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.firstbit_lo:
				Simple(inst, UsilInstructionType.FirstBitLow, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.firstbit_hi:
				// DXBC counts from the most significant bit, HLSL's firstbithigh from the least significant one.
				Simple(inst, UsilInstructionType.FirstBitHighFromMsb, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.firstbit_shi:
				Simple(inst, UsilInstructionType.FirstBitHighSignedFromMsb, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.f16tof32:
				Simple(inst, UsilInstructionType.HalfToFloat, ImmediateKind.Int);
				break;
			case Opcode.f32tof16:
				Simple(inst, UsilInstructionType.FloatToHalf, ImmediateKind.Float);
				break;
			case Opcode.dp2:
				DotProduct(inst, UsilInstructionType.DotProduct2, 2);
				break;
			case Opcode.dp3:
				DotProduct(inst, UsilInstructionType.DotProduct3, 3);
				break;
			case Opcode.dp4:
				DotProduct(inst, UsilInstructionType.DotProduct4, 4);
				break;
			case Opcode.eq:
				Simple(inst, UsilInstructionType.Equal, ImmediateKind.Float);
				break;
			case Opcode.ieq:
				Simple(inst, UsilInstructionType.Equal, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.ne:
				Simple(inst, UsilInstructionType.NotEqual, ImmediateKind.Float);
				break;
			case Opcode.ine:
				Simple(inst, UsilInstructionType.NotEqual, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.lt:
				Simple(inst, UsilInstructionType.LessThan, ImmediateKind.Float);
				break;
			case Opcode.ilt:
				Simple(inst, UsilInstructionType.LessThan, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.ult:
				Simple(inst, UsilInstructionType.LessThan, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.ge:
				Simple(inst, UsilInstructionType.GreaterThanOrEqual, ImmediateKind.Float);
				break;
			case Opcode.ige:
				Simple(inst, UsilInstructionType.GreaterThanOrEqual, ImmediateKind.Int, isInt: true);
				break;
			case Opcode.uge:
				Simple(inst, UsilInstructionType.GreaterThanOrEqual, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.deriv_rtx:
				Simple(inst, UsilInstructionType.DerivativeRenderTargetX, ImmediateKind.Float);
				break;
			case Opcode.deriv_rty:
				Simple(inst, UsilInstructionType.DerivativeRenderTargetY, ImmediateKind.Float);
				break;
			case Opcode.deriv_rtx_coarse:
				Simple(inst, UsilInstructionType.DerivativeRenderTargetXCoarse, ImmediateKind.Float);
				break;
			case Opcode.deriv_rty_coarse:
				Simple(inst, UsilInstructionType.DerivativeRenderTargetYCoarse, ImmediateKind.Float);
				break;
			case Opcode.deriv_rtx_fine:
				Simple(inst, UsilInstructionType.DerivativeRenderTargetXFine, ImmediateKind.Float);
				break;
			case Opcode.deriv_rty_fine:
				Simple(inst, UsilInstructionType.DerivativeRenderTargetYFine, ImmediateKind.Float);
				break;
			case Opcode.sample:
				Sample(inst, UsilInstructionType.Sample, extraFloatOperands: 0, samplerType: true);
				break;
			case Opcode.sample_b:
				Sample(inst, UsilInstructionType.SampleLODBias, extraFloatOperands: 1, samplerType: true);
				break;
			case Opcode.sample_l:
				Sample(inst, UsilInstructionType.SampleLOD, extraFloatOperands: 1, samplerType: true);
				break;
			case Opcode.sample_c:
				Sample(inst, UsilInstructionType.SampleComparison, extraFloatOperands: 1, samplerType: true);
				break;
			case Opcode.sample_c_lz:
				Sample(inst, UsilInstructionType.SampleComparisonLODZero, extraFloatOperands: 1, samplerType: true);
				break;
			case Opcode.sample_d:
				Sample(inst, UsilInstructionType.SampleDerivative, extraFloatOperands: 2, samplerType: false);
				break;
			case Opcode.gather4:
				Sample(inst, UsilInstructionType.Gather, extraFloatOperands: 0, samplerType: false);
				AddGatherChannel(inst);
				break;
			case Opcode.gather4_c:
				Sample(inst, UsilInstructionType.GatherComparison, extraFloatOperands: 1, samplerType: false);
				AddGatherChannel(inst);
				break;
			case Opcode.lod:
				Sample(inst, UsilInstructionType.LevelOfDetail, extraFloatOperands: 0, samplerType: false);
				break;
			case Opcode.ld:
			case Opcode.ldms:
				Load(inst);
				break;
			case Opcode.ld_structured:
				LoadStructured(inst);
				break;
			case Opcode.ld_raw:
				LoadRaw(inst);
				break;
			case Opcode.ld_uav_typed:
				LoadUavTyped(inst);
				break;
			case Opcode.store_uav_typed:
				StoreUavTyped(inst);
				break;
			case Opcode.discard:
				ConditionalBlock(inst, UsilInstructionType.Discard);
				break;
			case Opcode.resinfo:
				ResourceInfo(inst);
				break;
			case Opcode.sampleinfo:
				SampleInfo(inst);
				break;
			case Opcode.samplepos:
				SamplePosition(inst);
				break;
			case Opcode.eval_centroid:
				EvaluateAttribute(inst, UsilInstructionType.EvaluateAttributeCentroid);
				break;
			case Opcode.eval_sample_index:
				EvaluateAttribute(inst, UsilInstructionType.EvaluateAttributeAtSample);
				break;
			case Opcode.eval_snapped:
				EvaluateAttribute(inst, UsilInstructionType.EvaluateAttributeSnapped);
				break;
			case Opcode.@if:
				{
					UsilInstruction condition = Condition(inst);
					condition.IsBranch = true;
					Instructions.Add(condition);
				}
				break;
			case Opcode.@else:
				AddControl(UsilInstructionType.Else);
				break;
			case Opcode.endif:
				AddControl(UsilInstructionType.EndIf);
				break;
			case Opcode.loop:
				AddControl(UsilInstructionType.Loop);
				break;
			case Opcode.endloop:
				AddControl(UsilInstructionType.EndLoop);
				break;
			case Opcode.@break:
				AddControl(UsilInstructionType.Break);
				break;
			case Opcode.breakc:
				ConditionalBlock(inst, UsilInstructionType.Break);
				break;
			case Opcode.@continue:
				AddControl(UsilInstructionType.Continue);
				break;
			case Opcode.continuec:
				ConditionalBlock(inst, UsilInstructionType.Continue);
				break;
			case Opcode.ret:
				AddControl(UsilInstructionType.Return);
				break;
			case Opcode.retc:
				ConditionalBlock(inst, UsilInstructionType.Return);
				break;
			case Opcode.@switch:
				{
					UsilInstruction usilInst = new();
					usilInst.InstructionType = UsilInstructionType.Switch;
					usilInst.SrcOperands = [Fill(inst.Operands[0], inst.Operands[0].Swizzle, ImmediateKind.Int)];
					Instructions.Add(usilInst);
				}
				break;
			case Opcode.@case:
				{
					UsilInstruction usilInst = new();
					usilInst.InstructionType = UsilInstructionType.Case;
					usilInst.SrcOperands = [Fill(inst.Operands[0], inst.Operands[0].Swizzle, ImmediateKind.Int)];
					Instructions.Add(usilInst);
				}
				break;
			case Opcode.@default:
				AddControl(UsilInstructionType.Default);
				break;
			case Opcode.endswitch:
				AddControl(UsilInstructionType.EndSwitch);
				break;
			case Opcode.emit:
			case Opcode.emit_stream:
				StreamInstruction(inst, UsilInstructionType.EmitVertex);
				break;
			case Opcode.cut:
			case Opcode.cut_stream:
				StreamInstruction(inst, UsilInstructionType.CutPrimitive);
				break;
			case Opcode.emit_then_cut:
			case Opcode.emit_then_cut_stream:
				StreamInstruction(inst, UsilInstructionType.EmitVertexThenCut);
				break;
			case Opcode.dcl_inputprimitive:
			case Opcode.dcl_outputtopology:
			case Opcode.dcl_maxout:
			case Opcode.dcl_gsinstances:
			case Opcode.dcl_stream:
			case Opcode.dcl_input_control_point_count:
			case Opcode.dcl_output_control_point_count:
			case Opcode.dcl_tessellator_domain:
			case Opcode.dcl_tessellator_paritioning:
			case Opcode.dcl_tessellator_output_primitive:
			case Opcode.dcl_hs_max_tessfactor:
				DeclareStage(inst);
				break;
			case Opcode.nop:
				break;
			case Opcode.dcl_temps:
				for (int i = 0; i < inst.Declaration!.TempCount; i++)
				{
					Shader.Locals.Add(new UsilLocal("float4", UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister) + i, UsilLocalType.Vector4));
				}
				break;
			case Opcode.dcl_indexableTemp:
				{
					UsilLocal local = new("float4", UsilOperand.GetTypeShortForm(UsilOperandType.IndexableTempRegister) + inst.Declaration!.IndexableTempRegister, UsilLocalType.Vector4, true);
					local.ArrayLength = inst.Declaration.IndexableTempCount;
					Shader.Locals.Add(local);
				}
				break;
			case Opcode.dcl_resource:
			case Opcode.dcl_resource_raw:
			case Opcode.dcl_resource_structured:
			case Opcode.dcl_uav_typed:
			case Opcode.dcl_uav_raw:
			case Opcode.dcl_uav_structured:
				DeclareResource(inst);
				break;
			case Opcode.dcl_sampler:
				if (inst.Declaration!.Operand is { } sampler)
				{
					Shader.Samplers[sampler.GetIndex(0)] = inst.Declaration.SamplerMode == SamplerMode.Comparison;
				}
				break;
			case Opcode.dcl_constantbuffer:
				if (inst.Declaration!.Operand is { } constantBuffer)
				{
					Shader.ConstantBufferSizes[constantBuffer.GetIndex(0)] = constantBuffer.GetIndex(1);
				}
				break;
			case Opcode.dcl_input_ps:
			case Opcode.dcl_input_ps_siv:
			case Opcode.dcl_input_ps_sgv:
				if (inst.Declaration!.Operand is { Type: Operand.Input } input && GetInterpolationModifier(inst.Declaration.Interpolation) is { Length: > 0 } modifier)
				{
					Shader.InputInterpolation[input.GetIndex(0)] = modifier;
				}
				break;
			case Opcode.customdata:
				if (inst.Declaration!.IsImmediateConstantBuffer)
				{
					AddImmediateConstantBuffer(inst.Declaration.CustomData);
				}
				break;
			case Opcode.dcl_globalFlags:
				Shader.ForceEarlyDepthStencil = (inst.Declaration!.GlobalFlags & ForceEarlyDepthStencilFlag) != 0;
				break;
			default:
				if (!ConvertMemoryInstruction(inst) && !inst.IsDeclaration)
				{
					Unsupported(inst);
				}
				break;
		}
	}

	private void DeclareResource(ShdrInstruction inst)
	{
		ShdrDeclaration declaration = inst.Declaration!;
		if (declaration.Operand is not { } operand)
		{
			return;
		}
		int register = operand.GetIndex(0);
		bool writable = inst.Opcode is Opcode.dcl_uav_typed or Opcode.dcl_uav_raw or Opcode.dcl_uav_structured;
		UsilResourceType type = inst.Opcode switch
		{
			Opcode.dcl_resource_raw or Opcode.dcl_uav_raw => UsilResourceType.ByteAddressBuffer,
			Opcode.dcl_resource_structured or Opcode.dcl_uav_structured => UsilResourceType.StructuredBuffer,
			_ => declaration.ResourceDimension switch
			{
				ResourceDimension.buffer => UsilResourceType.Buffer,
				ResourceDimension.texture1d => UsilResourceType.Texture1D,
				ResourceDimension.texture1darray => UsilResourceType.Texture1DArray,
				ResourceDimension.texture2darray => UsilResourceType.Texture2DArray,
				ResourceDimension.texture2dms => UsilResourceType.Texture2DMS,
				ResourceDimension.texture2dmsarray => UsilResourceType.Texture2DMSArray,
				ResourceDimension.texture3d => UsilResourceType.Texture3D,
				ResourceDimension.texturecube => UsilResourceType.TextureCube,
				ResourceDimension.texturecubearray => UsilResourceType.TextureCubeArray,
				_ => UsilResourceType.Texture2D,
			},
		};
		ResourceReturnType returnType = declaration.ReturnTypes.Length > 0 ? declaration.ReturnTypes[0] : ResourceReturnType.Float;
		UavFlags flags = writable ? GetUavFlags(inst) : default;
		(string elementType, UsilValueKind elementKind) = returnType switch
		{
			ResourceReturnType.UInt => ("uint4", UsilValueKind.UInt),
			ResourceReturnType.SInt => ("int4", UsilValueKind.Int),
			ResourceReturnType.UNorm => ("unorm float4", UsilValueKind.Float),
			ResourceReturnType.SNorm => ("snorm float4", UsilValueKind.Float),
			_ => ("float4", UsilValueKind.Float),
		};
		if (type is UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer)
		{
			(elementType, elementKind) = ("uint", UsilValueKind.UInt);
		}
		UsilResource resource = new UsilResource(register, type, elementType, elementKind, declaration.SampleCount, declaration.Stride, writable) with
		{
			GloballyCoherent = flags.GloballyCoherent,
			RasterizerOrdered = flags.RasterizerOrdered,
			HasCounter = flags.HasCounter,
		};
		(writable ? Shader.Uavs : Shader.Resources)[register] = resource;
	}

	private static string GetInterpolationModifier(InterpolationMode mode)
	{
		return mode switch
		{
			InterpolationMode.constant => "nointerpolation",
			InterpolationMode.linear_centroi => "centroid",
			InterpolationMode.linear_noperspective => "noperspective",
			InterpolationMode.linear_noperspective_centroid => "noperspective centroid",
			InterpolationMode.linear_sample => "sample",
			InterpolationMode.linear_noperspective_sample => "noperspective sample",
			_ => string.Empty,
		};
	}

	private void AddGatherChannel(ShdrInstruction inst)
	{
		// The sampler operand's selected component picks the channel that is gathered.
		ShdrOperand sampler = inst.Operands[3];
		int channel = sampler.Swizzle.Length > 0 ? sampler.Swizzle[0] & 3 : 0;
		Instructions[^1].SrcOperands.Add(new UsilOperand(channel));
	}

	private void SampleInfo(ShdrInstruction inst)
	{
		// sampleinfo dest, resource (or rasterizer); bit 11 selects an unsigned integer result instead of a float.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand source = inst.Operands[1];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.SampleCountInfo;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		usilInst.SrcOperands.Add(source.Type == Operand.Resource ? Fill(source, MapMask(dest.Swizzle, source.Swizzle), ImmediateKind.Int) : NullOperand());
		usilInst.IsIntUnsigned = (inst.Controls & 1) != 0;
		Instructions.Add(usilInst);
	}

	private void SamplePosition(ShdrInstruction inst)
	{
		// samplepos dest, resource (or rasterizer), sample index: the source swizzle selects from (x, y, 0, 0) per destination lane.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand source = inst.Operands[1];
		ShdrOperand index = inst.Operands[2];
		int[] mask = MapMask(dest.Swizzle, source.Swizzle);
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.SamplePosition;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		UsilOperand position = source.Type == Operand.Resource ? Fill(source, mask, ImmediateKind.Int) : NullOperand();
		position.Mask = mask;
		usilInst.SrcOperands.Add(position);
		usilInst.SrcOperands.Add(Fill(index, TakeLanes(index.Swizzle, 1), ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	private void EvaluateAttribute(ShdrInstruction inst, UsilInstructionType type)
	{
		// eval_* dest, input[, sample index or offset]: the input's swizzle maps onto the destination lanes; the offset is an int2.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand input = inst.Operands[1];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		usilInst.SrcOperands.Add(Fill(input, MapMask(dest.Swizzle, input.Swizzle), ImmediateKind.Float));
		if (inst.Operands.Count > 2)
		{
			ShdrOperand argument = inst.Operands[2];
			int lanes = type == UsilInstructionType.EvaluateAttributeSnapped ? 2 : 1;
			usilInst.SrcOperands.Add(Fill(argument, TakeLanes(argument.Swizzle, lanes), ImmediateKind.Int));
		}
		Instructions.Add(usilInst);
	}

	private void Unsupported(ShdrInstruction inst)
	{
		string text = inst.ToString();
		Shader.UnsupportedInstructions.Add(text);
		UsilInstruction comment = new();
		comment.InstructionType = UsilInstructionType.Comment;
		UsilOperand commentOperand = new();
		commentOperand.OperandType = UsilOperandType.Comment;
		commentOperand.Comment = $" ERROR: unsupported DXBC instruction, not decompiled: {text}";
		comment.DestOperand = commentOperand;
		Instructions.Add(comment);
		ZeroUnsupportedDestination(inst);
	}

	/// <summary>
	/// Sets the temporary register that an untranslated instruction writes to zero.
	/// </summary>
	/// <remarks>
	/// Without a value, later reads of the register use an uninitialized variable, which the compiler rejects (X4000), so one
	/// untranslated instruction would stop the whole variant from compiling. The comment before it and the partial status of
	/// the stage still report the instruction.
	/// </remarks>
	private void ZeroUnsupportedDestination(ShdrInstruction inst)
	{
		if (inst.Operands.Count == 0 || inst.Operands[0].Type != Operand.Temp || inst.Operands[0].Swizzle.Length == 0)
		{
			return;
		}
		ShdrOperand dest = inst.Operands[0];
		UsilInstruction zero = new();
		zero.InstructionType = UsilInstructionType.Move;
		zero.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		zero.SrcOperands.Add(new UsilOperand(0));
		Instructions.Add(zero);
	}

	private void Simple(ShdrInstruction inst, UsilInstructionType type, ImmediateKind kind, bool isInt = false, bool isUnsigned = false)
	{
		ShdrOperand dest = inst.Operands[0];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, kind);
		for (int i = 1; i < inst.Operands.Count; i++)
		{
			ShdrOperand source = inst.Operands[i];
			usilInst.SrcOperands.Add(Fill(source, MapMask(dest.Swizzle, source.Swizzle), kind));
		}
		usilInst.Saturate = inst.Saturate;
		usilInst.IsIntVariant = isInt;
		usilInst.IsIntUnsigned = isUnsigned;
		Instructions.Add(usilInst);
	}

	private void MoveConditional(ShdrInstruction inst)
	{
		ShdrOperand dest = inst.Operands[0];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.MoveConditional;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		usilInst.SrcOperands.Add(Fill(inst.Operands[1], MapMask(dest.Swizzle, inst.Operands[1].Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(inst.Operands[2], MapMask(dest.Swizzle, inst.Operands[2].Swizzle), ImmediateKind.Typeless));
		usilInst.SrcOperands.Add(Fill(inst.Operands[3], MapMask(dest.Swizzle, inst.Operands[3].Swizzle), ImmediateKind.Typeless));
		usilInst.Saturate = inst.Saturate;
		Instructions.Add(usilInst);
	}

	private void SwapConditional(ShdrInstruction inst)
	{
		// swapc dest0, dest1, cond, src0, src1: dest0 = cond ? src1 : src0, dest1 = cond ? src0 : src1.
		List<UsilInstruction> parts = new(2);
		for (int destIndex = 0; destIndex < 2; destIndex++)
		{
			ShdrOperand dest = inst.Operands[destIndex];
			if (dest.Type == Operand.Null)
			{
				continue;
			}
			ShdrOperand first = inst.Operands[destIndex == 0 ? 4 : 3];
			ShdrOperand second = inst.Operands[destIndex == 0 ? 3 : 4];
			UsilInstruction usilInst = new();
			usilInst.InstructionType = UsilInstructionType.MoveConditional;
			usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
			usilInst.SrcOperands.Add(Fill(inst.Operands[2], MapMask(dest.Swizzle, inst.Operands[2].Swizzle), ImmediateKind.Int));
			usilInst.SrcOperands.Add(Fill(first, MapMask(dest.Swizzle, first.Swizzle), ImmediateKind.Typeless));
			usilInst.SrcOperands.Add(Fill(second, MapMask(dest.Swizzle, second.Swizzle), ImmediateKind.Typeless));
			parts.Add(usilInst);
		}
		AddParts(parts);
	}

	private void WideMultiply(ShdrInstruction inst)
	{
		// imul/umul destHigh, destLow, src0, src1: only the low 32 bits are representable.
		ShdrOperand destHigh = inst.Operands[0];
		ShdrOperand destLow = inst.Operands[1];
		if (destHigh.Type != Operand.Null)
		{
			Shader.UnsupportedInstructions.Add($"{inst} (high result)");
		}
		if (destLow.Type == Operand.Null)
		{
			return;
		}
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.Multiply;
		usilInst.DestOperand = Fill(destLow, destLow.Swizzle, ImmediateKind.Int);
		usilInst.SrcOperands.Add(Fill(inst.Operands[2], MapMask(destLow.Swizzle, inst.Operands[2].Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(inst.Operands[3], MapMask(destLow.Swizzle, inst.Operands[3].Swizzle), ImmediateKind.Int));
		usilInst.IsIntVariant = true;
		usilInst.IsIntUnsigned = inst.Opcode == Opcode.umul;
		Instructions.Add(usilInst);
	}

	private void UnsignedDivide(ShdrInstruction inst)
	{
		// udiv destQuotient, destRemainder, src0, src1.
		List<UsilInstruction> parts = new(2);
		for (int destIndex = 0; destIndex < 2; destIndex++)
		{
			ShdrOperand dest = inst.Operands[destIndex];
			if (dest.Type == Operand.Null)
			{
				continue;
			}
			UsilInstruction usilInst = new();
			usilInst.InstructionType = destIndex == 0 ? UsilInstructionType.Divide : UsilInstructionType.Remainder;
			usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Int);
			usilInst.SrcOperands.Add(Fill(inst.Operands[2], MapMask(dest.Swizzle, inst.Operands[2].Swizzle), ImmediateKind.Int));
			usilInst.SrcOperands.Add(Fill(inst.Operands[3], MapMask(dest.Swizzle, inst.Operands[3].Swizzle), ImmediateKind.Int));
			usilInst.IsIntVariant = true;
			usilInst.IsIntUnsigned = true;
			parts.Add(usilInst);
		}
		AddParts(parts);
	}

	private void IntegerNegate(ShdrInstruction inst)
	{
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand source = inst.Operands[1];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.Multiply;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Int);
		usilInst.SrcOperands.Add(Fill(source, MapMask(dest.Swizzle, source.Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(new UsilOperand(-1));
		usilInst.IsIntVariant = true;
		Instructions.Add(usilInst);
	}

	private void SinCos(ShdrInstruction inst)
	{
		ShdrOperand source = inst.Operands[2];
		List<UsilInstruction> parts = new(2);
		for (int destIndex = 0; destIndex < 2; destIndex++)
		{
			ShdrOperand dest = inst.Operands[destIndex];
			if (dest.Type == Operand.Null)
			{
				continue;
			}
			UsilInstruction usilInst = new();
			usilInst.InstructionType = destIndex == 0 ? UsilInstructionType.Sine : UsilInstructionType.Cosine;
			usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
			usilInst.SrcOperands.Add(Fill(source, MapMask(dest.Swizzle, source.Swizzle), ImmediateKind.Float));
			usilInst.Saturate = inst.Saturate;
			parts.Add(usilInst);
		}
		AddParts(parts);
	}

	/// <summary>
	/// Adds the parts of an instruction with two destinations (sincos, swapc, udiv) so that the second part does not read a
	/// register component the first part already overwrote.
	/// </summary>
	/// <remarks>
	/// DXBC reads every source before it writes either destination, and the compiler often reuses a source register as a
	/// destination (<c>sincos r0.x, r1.x, r0.x</c>). The parts are swapped when that avoids the overlap; when both parts read
	/// what the other writes, as in a swap, the sources of the second part are copied to a new register first.
	/// </remarks>
	private void AddParts(List<UsilInstruction> parts)
	{
		if (parts.Count == 2 && Overwrites(parts[0], parts[1]))
		{
			if (!Overwrites(parts[1], parts[0]))
			{
				parts.Reverse();
			}
			else
			{
				CopyOverwrittenSources(parts[1], parts[0].DestOperand!);
			}
		}
		Instructions.AddRange(parts);
	}

	/// <summary>
	/// Whether <paramref name="first"/> writes a temporary register component that <paramref name="second"/> reads.
	/// </summary>
	private static bool Overwrites(UsilInstruction first, UsilInstruction second)
	{
		UsilOperand? dest = first.DestOperand;
		if (dest is null || dest.OperandType != UsilOperandType.TempRegister)
		{
			return false;
		}
		return second.SrcOperands.Any(source => Reads(source, dest));
	}

	private static bool Reads(UsilOperand source, UsilOperand dest)
	{
		if (source.ArrayRelative is not null && Reads(source.ArrayRelative, dest))
		{
			return true;
		}
		return source.OperandType == UsilOperandType.TempRegister && source.RegisterIndex == dest.RegisterIndex && source.Mask.Any(dest.Mask.Contains);
	}

	/// <summary>
	/// Copies the components of the sources of <paramref name="part"/> that <paramref name="dest"/> overwrites to a new
	/// temporary register, and makes the part read the copy.
	/// </summary>
	private void CopyOverwrittenSources(UsilInstruction part, UsilOperand dest)
	{
		foreach (UsilOperand source in part.SrcOperands)
		{
			CopyIfOverwritten(source, dest);
		}
	}

	/// <summary>
	/// Copies <paramref name="source"/> to a new temporary register when it is a temporary register that
	/// <paramref name="dest"/> overwrites, and makes it read the copy.
	/// </summary>
	/// <remarks>
	/// The relative index of a source, as in <c>cb0[r0.x + 2]</c>, is checked too: the part must index with the value the
	/// register had before the other part wrote it.
	/// </remarks>
	private void CopyIfOverwritten(UsilOperand source, UsilOperand dest)
	{
		if (source.ArrayRelative is not null)
		{
			CopyIfOverwritten(source.ArrayRelative, dest);
		}
		if (source.OperandType != UsilOperandType.TempRegister || !Reads(source, dest))
		{
			return;
		}
		int scratch = Shader.Locals.Count(l => !l.IsArray && l.Name.StartsWith(UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister), StringComparison.Ordinal));
		Shader.Locals.Add(new UsilLocal("float4", UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister) + scratch, UsilLocalType.Vector4));
		int[] lanes = [.. source.Mask.Distinct().Order()];
		UsilInstruction copy = new();
		copy.InstructionType = UsilInstructionType.Move;
		copy.DestOperand = new UsilOperand(source);
		copy.DestOperand.RegisterIndex = scratch;
		copy.DestOperand.Mask = lanes;
		copy.DestOperand.Negative = false;
		copy.DestOperand.AbsoluteValue = false;
		UsilOperand original = new(source);
		original.Mask = lanes;
		original.Negative = false;
		original.AbsoluteValue = false;
		copy.SrcOperands.Add(original);
		Instructions.Add(copy);
		source.RegisterIndex = scratch;
	}

	private void DotProduct(ShdrInstruction inst, UsilInstructionType type, int size)
	{
		ShdrOperand dest = inst.Operands[0];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		usilInst.SrcOperands.Add(Fill(inst.Operands[1], TakeLanes(inst.Operands[1].Swizzle, size), ImmediateKind.Float));
		usilInst.SrcOperands.Add(Fill(inst.Operands[2], TakeLanes(inst.Operands[2].Swizzle, size), ImmediateKind.Float));
		usilInst.Saturate = inst.Saturate;
		Instructions.Add(usilInst);
	}

	private void Sample(ShdrInstruction inst, UsilInstructionType type, int extraFloatOperands, bool samplerType)
	{
		// sample* dest, address, resource, sampler[, extra...]
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand address = inst.Operands[1];
		ShdrOperand resource = inst.Operands[2];
		ShdrOperand sampler = inst.Operands[3];
		Shader.Resources.TryGetValue(resource.GetIndex(0), out UsilResource? declared);
		int coordinates = declared?.SampleCoordinateCount ?? 2;
		int gradientLanes = declared?.OffsetCount ?? 2;

		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		usilInst.SrcOperands.Add(Fill(address, MapMask(FirstLanes(coordinates), address.Swizzle), ImmediateKind.Float));
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Float));
		usilInst.SrcOperands.Add(Fill(sampler, UsilConstants.XyzwMask, ImmediateKind.Float));
		for (int i = 0; i < extraFloatOperands; i++)
		{
			// Gradients have one component per texture dimension; bias, level and reference are scalars.
			ShdrOperand extra = inst.Operands[4 + i];
			usilInst.SrcOperands.Add(Fill(extra, TakeLanes(extra.Swizzle, type == UsilInstructionType.SampleDerivative ? gradientLanes : 1), ImmediateKind.Float));
		}
		if (samplerType)
		{
			usilInst.SrcOperands.Add(new UsilOperand(0));
		}
		if (inst.HasOffset)
		{
			usilInst.TexelOffset = [inst.OffsetU, inst.OffsetV, inst.OffsetW];
		}
		usilInst.Saturate = inst.Saturate;
		Instructions.Add(usilInst);
	}

	private void Load(ShdrInstruction inst)
	{
		// ld dest, address, resource; ldms dest, address, resource, sampleIndex
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand address = inst.Operands[1];
		ShdrOperand resource = inst.Operands[2];
		int coordinates = Shader.Resources.TryGetValue(resource.GetIndex(0), out UsilResource? declared) ? declared.LoadCoordinateCount : 3;

		UsilInstruction usilInst = new();
		usilInst.InstructionType = inst.Opcode == Opcode.ld ? UsilInstructionType.LoadResource : UsilInstructionType.LoadResourceMultisampled;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		usilInst.SrcOperands.Add(Fill(address, MapMask(FirstLanes(coordinates), address.Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Int));
		if (inst.Operands.Count > 3)
		{
			usilInst.SrcOperands.Add(Fill(inst.Operands[3], inst.Operands[3].Swizzle, ImmediateKind.Int));
		}
		if (inst.HasOffset)
		{
			usilInst.TexelOffset = [inst.OffsetU, inst.OffsetV, inst.OffsetW];
		}
		Instructions.Add(usilInst);
	}

	private void LoadStructured(ShdrInstruction inst)
	{
		// ld_structured dest, index, byteOffset, resource: the resource swizzle picks the dword of each destination lane.
		ShdrOperand resource = inst.Operands[3];
		if (!IsMemoryOperand(resource))
		{
			Unsupported(inst);
			return;
		}
		ShdrOperand dest = inst.Operands[0];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.LoadResourceStructured;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		usilInst.SrcOperands.Add(Fill(inst.Operands[1], inst.Operands[1].Swizzle, ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(inst.Operands[2], inst.Operands[2].Swizzle, ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	private void LoadRaw(ShdrInstruction inst)
	{
		// ld_raw dest, byteOffset, resource: reads consecutive dwords starting at the byte offset, then applies the resource swizzle.
		ShdrOperand resource = inst.Operands[2];
		if (!IsMemoryOperand(resource))
		{
			Unsupported(inst);
			return;
		}
		ShdrOperand dest = inst.Operands[0];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.LoadResourceRaw;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		usilInst.SrcOperands.Add(Fill(inst.Operands[1], inst.Operands[1].Swizzle, ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	private void LoadUavTyped(ShdrInstruction inst)
	{
		// ld_uav_typed dest, address, view: the view's swizzle moves the loaded components into the destination lanes.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand address = inst.Operands[1];
		ShdrOperand view = inst.Operands[2];
		Shader.Uavs.TryGetValue(view.GetIndex(0), out UsilResource? declared);
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.LoadUavTyped;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		usilInst.SrcOperands.Add(Fill(address, MapMask(FirstLanes(GetViewCoordinateCount(declared)), address.Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(view, MapMask(dest.Swizzle, view.Swizzle), ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	private void StoreUavTyped(ShdrInstruction inst)
	{
		// store_uav_typed view.xyzw, address, value: typed stores always write every component.
		ShdrOperand view = inst.Operands[0];
		ShdrOperand address = inst.Operands[1];
		ShdrOperand value = inst.Operands[2];
		Shader.Uavs.TryGetValue(view.GetIndex(0), out UsilResource? declared);
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.StoreUavTyped;
		usilInst.SrcOperands.Add(Fill(view, UsilConstants.XyzwMask, ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(address, MapMask(FirstLanes(GetViewCoordinateCount(declared)), address.Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(value, MapMask(UsilConstants.XyzwMask, value.Swizzle), ImmediateKind.Typeless));
		Instructions.Add(usilInst);
	}

	/// <summary>
	/// The number of address components of an unordered access view: one per dimension plus the array slice, no mip level.
	/// </summary>
	private static int GetViewCoordinateCount(UsilResource? view)
	{
		if (view is null)
		{
			return 2;
		}
		return view.IsBuffer ? 1 : view.SampleCoordinateCount;
	}

	private void ResourceInfo(ShdrInstruction inst)
	{
		// resinfo dest, mipLevel, resource: (width, height, depth or elements, levels) swizzled by the resource operand.
		// The return type control selects float sizes, reciprocal float sizes or unsigned integers.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand mipLevel = inst.Operands[1];
		ShdrOperand resource = inst.Operands[2];

		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.ResourceDimensionInfo;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(mipLevel, mipLevel.Swizzle, ImmediateKind.Int));
		usilInst.SrcOperands.Add(new UsilOperand(inst.ResInfoReturnType));
		Instructions.Add(usilInst);
	}

	private UsilInstruction Condition(ShdrInstruction inst)
	{
		ShdrOperand condition = inst.Operands[0];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = inst.TestNonZero ? UsilInstructionType.IfTrue : UsilInstructionType.IfFalse;
		usilInst.SrcOperands.Add(Fill(condition, condition.Swizzle, ImmediateKind.Int));
		return usilInst;
	}

	private void ConditionalBlock(ShdrInstruction inst, UsilInstructionType type)
	{
		UsilInstruction condition = Condition(inst);
		condition.IsConditionalJump = type is UsilInstructionType.Break or UsilInstructionType.Continue;
		Instructions.Add(condition);
		AddControl(type);
		AddControl(UsilInstructionType.EndIf);
	}

	private void AddControl(UsilInstructionType type)
	{
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		Instructions.Add(usilInst);
	}

	private void AddImmediateConstantBuffer(uint[] data)
	{
		// The data is kept as raw bits; reads reinterpret them as the instruction needs. Data that holds only floats is
		// declared as floats: the compiler turns dynamic reads of an integer array that are reinterpreted as floats into
		// comparisons and arithmetic (ult, udiv, movc) instead of keeping the table. A negative zero keeps the table as
		// integers: the compiler stores -0.0 in a float initializer as +0.0, which would drop the sign bit of masks such as
		// 0x80000000, and it never writes -0.0 itself into a table that was declared as floats.
		immediateConstantBufferKind = data.Any(bits => bits == NegativeZeroBits || LooksLikeInteger(bits)) ? UsilValueKind.UInt : UsilValueKind.Float;
		UsilLocal local = new(immediateConstantBufferKind == UsilValueKind.Float ? "float4" : "uint4", "icb", UsilLocalType.Vector4, true);
		for (int i = 0; i + 3 < data.Length; i += 4)
		{
			UsilOperand vector = new();
			vector.OperandType = UsilOperandType.ImmediateInt;
			vector.ImmInt = [unchecked((int)data[i]), unchecked((int)data[i + 1]), unchecked((int)data[i + 2]), unchecked((int)data[i + 3])];
			vector.Mask = UsilConstants.XyzwMask;
			vector.ValueKind = immediateConstantBufferKind;
			local.DefaultValues.Add(vector);
		}
		local.ArrayLength = local.DefaultValues.Count;
		Shader.Locals.Add(local);
	}

	private static UsilOperand NullOperand()
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.Null;
		return operand;
	}

	private UsilOperand Fill(ShdrOperand source, int[] mask, ImmediateKind kind)
	{
		UsilOperand result = new();
		result.Mask = mask;
		result.Negative = source.Negate;
		result.AbsoluteValue = source.Absolute;

		switch (source.Type)
		{
			case Operand.Null:
				result.OperandType = UsilOperandType.Null;
				break;
			case Operand.ConstantBuffer:
				result.OperandType = UsilOperandType.ConstantBuffer;
				result.RegisterIndex = source.GetIndex(0);
				result.ArrayIndex = source.GetIndex(1);
				if (source.GetRelative(1) is { } constantBufferRelative)
				{
					result.ArrayRelative = Fill(constantBufferRelative, constantBufferRelative.Swizzle, ImmediateKind.Int);
				}
				break;
			case Operand.IndexableTemp:
				result.OperandType = UsilOperandType.IndexableTempRegister;
				result.RegisterIndex = source.GetIndex(0);
				result.ArrayIndex = source.GetIndex(1);
				if (source.GetRelative(1) is { } tempRelative)
				{
					result.ArrayRelative = Fill(tempRelative, tempRelative.Swizzle, ImmediateKind.Int);
				}
				break;
			case Operand.ImmediateConstantBuffer:
				result.OperandType = UsilOperandType.ImmediateConstantBuffer;
				result.ValueKind = immediateConstantBufferKind;
				result.ArrayIndex = source.GetIndex(0);
				if (source.GetRelative(0) is { } immediateRelative)
				{
					result.ArrayRelative = Fill(immediateRelative, immediateRelative.Swizzle, ImmediateKind.Int);
				}
				break;
			case Operand.Input when source.IndexDimension > 1:
				// Geometry shader vertices and hull shader control points: v[vertex][register].
				FillControlPoint(result, source, UsilOperandType.InputControlPointRegister);
				break;
			case Operand.Input:
				result.OperandType = UsilOperandType.InputRegister;
				result.RegisterIndex = source.GetIndex(0);
				break;
			case Operand.Output when outputsArePatchConstants:
				FillPatchConstant(result, source);
				break;
			case Operand.Output when source.GetRelative(0) is not null && IsGeometryOrTessellationStage:
				throw new DxbcException("A relative output register index is not supported.");
			case Operand.Output:
				result.OperandType = UsilOperandType.OutputRegister;
				result.RegisterIndex = source.GetIndex(0);
				break;
			case Operand.InputControlPoint:
				FillControlPoint(result, source, UsilOperandType.InputControlPointRegister);
				break;
			case Operand.OutputControlPoint:
				FillControlPoint(result, source, UsilOperandType.OutputControlPointRegister);
				break;
			case Operand.InputPatchConstant:
				FillPatchConstant(result, source);
				break;
			case Operand.InputJoinInstanceID:
				result.OperandType = UsilOperandType.InputJoinInstanceID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.Temp:
				result.OperandType = UsilOperandType.TempRegister;
				result.RegisterIndex = source.GetIndex(0);
				break;
			case Operand.Resource:
				result.OperandType = UsilOperandType.ResourceRegister;
				result.RegisterIndex = source.GetIndex(0);
				break;
			case Operand.Sampler:
				result.OperandType = UsilOperandType.SamplerRegister;
				result.RegisterIndex = source.GetIndex(0);
				break;
			case Operand.UnorderedAccessView:
				result.OperandType = UsilOperandType.UavRegister;
				result.RegisterIndex = source.GetIndex(0);
				break;
			case Operand.InputCoverageMask:
				result.OperandType = UsilOperandType.InputCoverageMask;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputThreadGroupID:
				result.OperandType = UsilOperandType.InputThreadGroupID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputThreadID:
				result.OperandType = UsilOperandType.InputThreadID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputThreadIDInGroup:
				result.OperandType = UsilOperandType.InputThreadIDInGroup;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputThreadIDInGroupFlattened:
				result.OperandType = UsilOperandType.InputThreadIDInGroupFlattened;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.ThreadGroupSharedMemory:
				result.OperandType = UsilOperandType.ThreadGroupMemory;
				result.RegisterIndex = source.GetIndex(0);
				result.MetadataName = UsilThreadGroupMemory.GetName(result.RegisterIndex);
				result.MetadataNameAssigned = true;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputPrimitiveID:
				result.OperandType = UsilOperandType.InputPrimitiveID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputForkInstanceID:
				result.OperandType = UsilOperandType.InputForkInstanceID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputGSInstanceID:
				result.OperandType = UsilOperandType.InputGSInstanceID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.InputDomainPoint:
				result.OperandType = UsilOperandType.InputDomainPoint;
				break;
			case Operand.OutputControlPointID:
				result.OperandType = UsilOperandType.OutputControlPointID;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.OutputDepth:
				result.OperandType = UsilOperandType.OutputDepth;
				break;
			case Operand.OutputCoverageMask:
				result.OperandType = UsilOperandType.OutputCoverageMask;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.OutputDepthGreaterEqual:
				result.OperandType = UsilOperandType.OutputDepthGreaterEqual;
				break;
			case Operand.OutputDepthLessEqual:
				result.OperandType = UsilOperandType.OutputDepthLessEqual;
				break;
			case Operand.StencilRef:
				result.OperandType = UsilOperandType.StencilRef;
				result.ValueKind = UsilValueKind.UInt;
				break;
			case Operand.Immediate32:
				FillImmediate(result, source, mask, kind);
				break;
			default:
				throw new DxbcException($"Operand type {source.Type} is not supported.");
		}
		return result;
	}

	private static void FillImmediate(UsilOperand result, ShdrOperand source, int[] mask, ImmediateKind kind)
	{
		uint[] bits = source.ImmediateBits;
		uint[] lanes;
		if (bits.Length == 1)
		{
			lanes = [bits[0]];
		}
		else if (mask.Length > 0)
		{
			lanes = new uint[mask.Length];
			for (int i = 0; i < mask.Length; i++)
			{
				lanes[i] = bits[mask[i] & 3];
			}
		}
		else
		{
			lanes = [.. bits];
		}

		bool asInt = kind switch
		{
			ImmediateKind.Int => true,
			ImmediateKind.Float => false,
			_ => lanes.Any(LooksLikeInteger),
		};

		if (asInt)
		{
			result.OperandType = UsilOperandType.ImmediateInt;
			result.ImmInt = lanes.Select(b => unchecked((int)b)).ToArray();
			result.ValueKind = UsilValueKind.Int;
		}
		else
		{
			result.OperandType = UsilOperandType.ImmediateFloat;
			result.ImmFloat = lanes.Select(b => BitConverter.Int32BitsToSingle(unchecked((int)b))).ToArray();
			result.ValueKind = UsilValueKind.Float;
		}
		result.Mask = lanes.Length == 1 ? [0] : Enumerable.Range(0, lanes.Length).ToArray();
	}

	/// <summary>
	/// Guesses whether the bits of a typeless immediate are an integer rather than a float.
	/// </summary>
	/// <remarks>
	/// Small integers are denormal floats, and masks such as 0xFFFFFFFF are NaNs; ordinary float constants have a moderate exponent.
	/// </remarks>
	internal static bool LooksLikeInteger(uint bits)
	{
		if (bits == 0 || bits == 0x80000000)
		{
			return false;
		}
		int exponent = (int)((bits >> 23) & 0xFF);
		return exponent == 0 || exponent == 0xFF || Math.Abs(exponent - 127) > 64;
	}

	/// <summary>
	/// Maps a source swizzle onto the lanes the destination writes.
	/// </summary>
	/// <param name="destMask">The destination's written components.</param>
	/// <param name="srcMask">The source swizzle: four entries, one entry for a replicated component, or none.</param>
	internal static int[] MapMask(int[] destMask, int[] srcMask)
	{
		if (srcMask.Length == 0)
		{
			return destMask;
		}
		if (destMask.Length == 0 || srcMask.Length != 4)
		{
			return srcMask;
		}
		int[] mask = new int[destMask.Length];
		for (int i = 0; i < mask.Length; i++)
		{
			mask[i] = srcMask[destMask[i] & 3];
		}
		return mask;
	}

	private static int[] TakeLanes(int[] swizzle, int count)
	{
		// Immediates have no swizzle; their first lanes are the ones used.
		if (swizzle.Length == 0)
		{
			return FirstLanes(count);
		}
		return swizzle.Length > count ? swizzle[..count] : swizzle;
	}

	private static int[] FirstLanes(int count)
	{
		return count switch
		{
			1 => [0],
			2 => [0, 1],
			3 => [0, 1, 2],
			_ => [0, 1, 2, 3],
		};
	}
}
