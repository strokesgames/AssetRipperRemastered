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
internal sealed class DirectXProgramToUsil(DxbcContainer container)
{
	private readonly Dictionary<int, ResourceDimension> resourceDimensions = [];

	/// <summary>
	/// The converted program.
	/// </summary>
	public UShaderProgram Shader { get; } = new();

	private List<UsilInstruction> Instructions => Shader.Instructions;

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
			_ => UShaderFunctionType.Unknown,
		};
		AddOutputLocal();
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			ConvertInstruction(instruction);
		}
		ConvertSignature(container.InputSignature, false);
		ConvertSignature(container.OutputSignature, true);
	}

	private void ConvertSignature(DxbcSignature signature, bool isOutput)
	{
		foreach (DxbcSignatureElement element in signature.Elements)
		{
			UsilInputOutput item = new(
				HlslNamingUtils.GetFormatName(element),
				isOutput ? HlslNamingUtils.GetOutputName(element) : HlslNamingUtils.GetInputName(element),
				HlslNamingUtils.GetSemantic(element),
				element.Register,
				element.Mask,
				isOutput);
			(isOutput ? Shader.Outputs : Shader.Inputs).Add(item);
		}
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
				Simple(inst, UsilInstructionType.FirstBitHigh, ImmediateKind.Int, isInt: true, isUnsigned: true);
				break;
			case Opcode.firstbit_shi:
				Simple(inst, UsilInstructionType.FirstBitHighSigned, ImmediateKind.Int, isInt: true);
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
				break;
			case Opcode.gather4_c:
				Sample(inst, UsilInstructionType.GatherComparison, extraFloatOperands: 1, samplerType: false);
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
			case Opcode.discard:
				ConditionalBlock(inst, UsilInstructionType.Discard);
				break;
			case Opcode.resinfo:
				ResourceInfo(inst);
				break;
			case Opcode.sampleinfo:
				Simple(inst, UsilInstructionType.SampleCountInfo, ImmediateKind.Int);
				break;
			case Opcode.@if:
				Instructions.Add(Condition(inst));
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
				if (inst.Declaration!.Operand is { } resource)
				{
					resourceDimensions[resource.GetIndex(0)] = inst.Declaration.ResourceDimension;
				}
				break;
			case Opcode.dcl_resource_raw:
				if (inst.Declaration!.Operand is { } rawResource)
				{
					Shader.RawResourceRegisters.Add(rawResource.GetIndex(0));
				}
				break;
			case Opcode.dcl_resource_structured:
				if (inst.Declaration!.Operand is { } structuredResource)
				{
					Shader.StructuredResourceStrides[structuredResource.GetIndex(0)] = inst.Declaration.Stride;
				}
				break;
			case Opcode.customdata:
				if (inst.Declaration!.IsImmediateConstantBuffer)
				{
					AddImmediateConstantBuffer(inst.Declaration.CustomData);
				}
				break;
			default:
				if (!inst.IsDeclaration)
				{
					Unsupported(inst);
				}
				break;
		}
	}

	private void Unsupported(ShdrInstruction inst)
	{
		string text = inst.ToString();
		Shader.UnsupportedInstructions.Add(text);
		UsilInstruction comment = new();
		comment.InstructionType = UsilInstructionType.Comment;
		UsilOperand commentOperand = new();
		commentOperand.OperandType = UsilOperandType.Comment;
		commentOperand.Comment = $" Unsupported: {text}";
		comment.DestOperand = commentOperand;
		Instructions.Add(comment);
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
			Instructions.Add(usilInst);
		}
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
			Instructions.Add(usilInst);
		}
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
			Instructions.Add(usilInst);
		}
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
		ResourceDimension dimension = resourceDimensions.GetValueOrDefault(resource.GetIndex(0), ResourceDimension.texture2d);

		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
		usilInst.SrcOperands.Add(Fill(address, MapMask(GetSampleLocationMask(dimension), address.Swizzle), ImmediateKind.Float));
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Float));
		usilInst.SrcOperands.Add(Fill(sampler, UsilConstants.XyzwMask, ImmediateKind.Float));
		for (int i = 0; i < extraFloatOperands; i++)
		{
			ShdrOperand extra = inst.Operands[4 + i];
			usilInst.SrcOperands.Add(Fill(extra, extra.Swizzle, ImmediateKind.Float));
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
		ResourceDimension dimension = resourceDimensions.GetValueOrDefault(resource.GetIndex(0), ResourceDimension.texture2d);

		UsilInstruction usilInst = new();
		usilInst.InstructionType = inst.Opcode == Opcode.ld ? UsilInstructionType.LoadResource : UsilInstructionType.LoadResourceMultisampled;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Typeless);
		usilInst.SrcOperands.Add(Fill(address, MapMask(GetLoadLocationMask(dimension), address.Swizzle), ImmediateKind.Int));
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
		// ld_structured dest, index, byteOffset, resource
		ShdrOperand resource = inst.Operands[3];
		if (resource.Type != Operand.Resource)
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
		usilInst.SrcOperands.Add(Fill(resource, resource.Swizzle, ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	private void LoadRaw(ShdrInstruction inst)
	{
		// ld_raw dest, byteOffset, resource: reads consecutive dwords starting at the byte offset, then applies the resource swizzle.
		ShdrOperand resource = inst.Operands[2];
		if (resource.Type != Operand.Resource)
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

	private void ResourceInfo(ShdrInstruction inst)
	{
		// resinfo dest, mipLevel, resource: each destination lane receives the resource component its swizzle selects.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand mipLevel = inst.Operands[1];
		ShdrOperand resource = inst.Operands[2];

		UsilOperand?[] byComponent = new UsilOperand?[4];
		List<(int DestLane, int SourceLane)> copies = [];
		List<int> zeroLanes = [];
		int sizeCount = GetSizeComponentCount(resourceDimensions.GetValueOrDefault(resource.GetIndex(0), ResourceDimension.texture2d));
		foreach (int lane in dest.Swizzle)
		{
			int component = resource.Swizzle.Length == 4 ? resource.Swizzle[lane] : resource.Swizzle.Length > 0 ? resource.Swizzle[0] : lane;
			if (component < 3 && component >= sizeCount)
			{
				// resinfo returns 0 for size components the resource does not have, and GetDimensions has no parameter for them.
				zeroLanes.Add(lane);
			}
			else if (byComponent[component] is null)
			{
				byComponent[component] = Fill(dest, [lane], ImmediateKind.Float);
			}
			else
			{
				copies.Add((lane, byComponent[component]!.Mask[0]));
			}
		}

		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.ResourceDimensionInfo;
		usilInst.SrcOperands.Add(Fill(resource, UsilConstants.XyzwMask, ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(mipLevel, mipLevel.Swizzle, ImmediateKind.Int));
		for (int component = 0; component < 4; component++)
		{
			usilInst.SrcOperands.Add(byComponent[component] ?? NullOperand());
		}
		Instructions.Add(usilInst);

		foreach (int lane in zeroLanes)
		{
			UsilInstruction zero = new();
			zero.InstructionType = UsilInstructionType.Move;
			zero.DestOperand = Fill(dest, [lane], ImmediateKind.Float);
			zero.SrcOperands.Add(new UsilOperand(0f));
			Instructions.Add(zero);
		}

		foreach ((int destLane, int sourceLane) in copies)
		{
			UsilInstruction copy = new();
			copy.InstructionType = UsilInstructionType.Move;
			copy.DestOperand = Fill(dest, [destLane], ImmediateKind.Float);
			copy.SrcOperands.Add(Fill(dest, [sourceLane], ImmediateKind.Float));
			Instructions.Add(copy);
		}

		if (inst.ResInfoReturnType == 1)
		{
			// resinfo_rcpFloat returns the reciprocal of the sizes.
			UsilInstruction reciprocal = new();
			reciprocal.InstructionType = UsilInstructionType.Reciprocal;
			reciprocal.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Float);
			reciprocal.SrcOperands.Add(Fill(dest, dest.Swizzle, ImmediateKind.Float));
			Instructions.Add(reciprocal);
		}
	}

	/// <summary>
	/// The number of size components (width, height, depth or elements) GetDimensions returns for a resource.
	/// </summary>
	private static int GetSizeComponentCount(ResourceDimension dimension)
	{
		return dimension switch
		{
			ResourceDimension.buffer or ResourceDimension.texture1d => 1,
			ResourceDimension.texture2darray or ResourceDimension.texture3d or ResourceDimension.texture2dmsarray or ResourceDimension.texturecubearray => 3,
			_ => 2,
		};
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
		Instructions.Add(Condition(inst));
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
		UsilLocal local = new("float4", "icb", UsilLocalType.Vector4, true);
		for (int i = 0; i + 3 < data.Length; i += 4)
		{
			UsilOperand vector = new();
			vector.OperandType = UsilOperandType.ImmediateFloat;
			vector.ImmFloat = [ToTypelessFloat(data[i]), ToTypelessFloat(data[i + 1]), ToTypelessFloat(data[i + 2]), ToTypelessFloat(data[i + 3])];
			vector.Mask = UsilConstants.XyzwMask;
			local.DefaultValues.Add(vector);
		}
		local.ArrayLength = local.DefaultValues.Count;
		Shader.Locals.Add(local);
	}

	private void AddOutputLocal()
	{
		if (container.Program.ProgramType == DxbcProgramType.Pixel)
		{
			Shader.Locals.Add(new UsilLocal(UsilConstants.FragmentOutputStructName, UsilConstants.FragmentOutputLocalName, UsilLocalType.Vector4));
		}
		else
		{
			Shader.Locals.Add(new UsilLocal(UsilConstants.VertexToFragmentStructName, UsilConstants.VertexOutputLocalName, UsilLocalType.Vector4));
		}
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
				result.ArrayIndex = source.GetIndex(0);
				if (source.GetRelative(0) is { } immediateRelative)
				{
					result.ArrayRelative = Fill(immediateRelative, immediateRelative.Swizzle, ImmediateKind.Int);
				}
				break;
			case Operand.Input:
				result.OperandType = UsilOperandType.InputRegister;
				result.RegisterIndex = source.GetIndex(source.IndexDimension > 1 ? 1 : 0);
				break;
			case Operand.Output:
				result.OperandType = UsilOperandType.OutputRegister;
				result.RegisterIndex = source.GetIndex(0);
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
			case Operand.InputCoverageMask:
				result.OperandType = UsilOperandType.InputCoverageMask;
				break;
			case Operand.InputThreadGroupID:
				result.OperandType = UsilOperandType.InputThreadGroupID;
				break;
			case Operand.InputThreadID:
				result.OperandType = UsilOperandType.InputThreadID;
				break;
			case Operand.InputThreadIDInGroup:
				result.OperandType = UsilOperandType.InputThreadIDInGroup;
				break;
			case Operand.InputThreadIDInGroupFlattened:
				result.OperandType = UsilOperandType.InputThreadIDInGroupFlattened;
				break;
			case Operand.InputPrimitiveID:
				result.OperandType = UsilOperandType.InputPrimitiveID;
				break;
			case Operand.InputForkInstanceID:
				result.OperandType = UsilOperandType.InputForkInstanceID;
				break;
			case Operand.InputGSInstanceID:
				result.OperandType = UsilOperandType.InputGSInstanceID;
				break;
			case Operand.InputDomainPoint:
				result.OperandType = UsilOperandType.InputDomainPoint;
				break;
			case Operand.OutputControlPointID:
				result.OperandType = UsilOperandType.OutputControlPointID;
				break;
			case Operand.OutputDepth:
				result.OperandType = UsilOperandType.OutputDepth;
				break;
			case Operand.OutputCoverageMask:
				result.OperandType = UsilOperandType.OutputCoverageMask;
				break;
			case Operand.OutputDepthGreaterEqual:
				result.OperandType = UsilOperandType.OutputDepthGreaterEqual;
				break;
			case Operand.OutputDepthLessEqual:
				result.OperandType = UsilOperandType.OutputDepthLessEqual;
				break;
			case Operand.StencilRef:
				result.OperandType = UsilOperandType.StencilRef;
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
		}
		else
		{
			result.OperandType = UsilOperandType.ImmediateFloat;
			result.ImmFloat = lanes.Select(b => BitConverter.Int32BitsToSingle(unchecked((int)b))).ToArray();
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

	private static float ToTypelessFloat(uint bits)
	{
		// Integer data in the immediate constant buffer is kept as its numeric value, matching how integers flow through float registers.
		return LooksLikeInteger(bits) ? unchecked((int)bits) : BitConverter.Int32BitsToSingle(unchecked((int)bits));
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
		return swizzle.Length > count ? swizzle[..count] : swizzle;
	}

	private static int[] GetSampleLocationMask(ResourceDimension dimension)
	{
		return dimension switch
		{
			ResourceDimension.texture1d => [0],
			ResourceDimension.texture1darray or ResourceDimension.texture2d => [0, 1],
			ResourceDimension.texture2darray or ResourceDimension.texture3d or ResourceDimension.texturecube => [0, 1, 2],
			ResourceDimension.texturecubearray => [0, 1, 2, 3],
			_ => [0, 1],
		};
	}

	private static int[] GetLoadLocationMask(ResourceDimension dimension)
	{
		return dimension switch
		{
			ResourceDimension.buffer => [0],
			ResourceDimension.texture1d or ResourceDimension.texture2dms => [0, 1],
			ResourceDimension.texture1darray or ResourceDimension.texture2d or ResourceDimension.texture2dmsarray => [0, 1, 2],
			ResourceDimension.texture2darray or ResourceDimension.texture3d => [0, 1, 2, 3],
			_ => [0, 1],
		};
	}
}
