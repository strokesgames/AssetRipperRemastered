using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The geometry, hull and domain shader parts of the DXIL to USIL conversion.
/// </summary>
/// <remarks>
/// <para>
/// The programs take the form the DXBC converter gives the same stages (see <see cref="DirectXProgramToUsil"/>), so that
/// <see cref="HlslStageChainWriter"/> writes them: the inputs of every vertex or control point are
/// <see cref="UsilOperandType.InputControlPointRegister"/> operands whose array index is the vertex (the last argument of
/// <c>loadInput</c>), the output control points a patch constant function reads are
/// <see cref="UsilOperandType.OutputControlPointRegister"/> operands, and patch constants are
/// <see cref="UsilOperandType.PatchConstantRegister"/> operands indexed by register. The stage declarations come from the
/// entry point's properties (<see cref="DxilStageProperties"/>) and the patch constant signature from the PSG1 part.
/// </para>
/// <para>
/// A DXIL hull shader is two functions: the entry function computes one output control point, and the patch constant
/// function, which the hull shader state names, computes the patch constants. The entry function becomes the control point
/// program and the patch constant function its only phase, a fork phase with one instance; the HLSL writer calls it from
/// the patch constant function it writes, so the compiler builds the same function again.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	/// <summary>
	/// The patch constant function this converter converts as a hull shader phase, or null for the entry function.
	/// </summary>
	private readonly LlvmFunction? phaseFunction;

	/// <summary>
	/// Creates a converter for the patch constant function <paramref name="phaseFunction"/> of a hull shader.
	/// </summary>
	private DxilToUsil(DxilContainer container, DxilModuleInfo info, LlvmFunction phaseFunction) : this(container, info)
	{
		this.phaseFunction = phaseFunction;
	}

	/// <summary>
	/// Whether the program reads its inputs per vertex or control point: geometry, hull and domain programs.
	/// </summary>
	private bool ReadsControlPoints => Shader.ShaderFunctionType is UShaderFunctionType.Geometry or UShaderFunctionType.Hull or UShaderFunctionType.Domain;

	/// <summary>
	/// The USIL function type of a DXIL shader kind; kinds that are not converted are unknown.
	/// </summary>
	internal static UShaderFunctionType GetFunctionType(DxilShaderKind kind)
	{
		return kind switch
		{
			DxilShaderKind.Vertex => UShaderFunctionType.Vertex,
			DxilShaderKind.Pixel => UShaderFunctionType.Fragment,
			DxilShaderKind.Geometry => UShaderFunctionType.Geometry,
			DxilShaderKind.Hull => UShaderFunctionType.Hull,
			DxilShaderKind.Domain => UShaderFunctionType.Domain,
			DxilShaderKind.Compute => UShaderFunctionType.Compute,
			_ => UShaderFunctionType.Unknown,
		};
	}

	/// <summary>
	/// Fills the stage declarations and the patch constant signature of geometry, hull and domain programs and the thread
	/// group size of compute programs.
	/// </summary>
	/// <remarks>
	/// A declaration the properties do not give stays empty, and the pass writer then reports the missing declaration
	/// instead of writing a guessed value (see <see cref="HlslStageChainWriter.FindMissingDeclaration"/>).
	/// </remarks>
	private void ConvertStageInfo()
	{
		DxilStageProperties properties = info.StageProperties;
		switch (Shader.ShaderFunctionType)
		{
			case UShaderFunctionType.Geometry:
				{
					UsilStageInfo stage = new();
					if (properties.InputPrimitive is (>= 1 and <= 3) or 6 or 7 or (>= 8 and <= 39))
					{
						(stage.InputPrimitive, stage.InputVertexCount) = DirectXProgramToUsil.GetInputPrimitive((Primitive)properties.InputPrimitive);
					}
					stage.OutputStreamType = properties.OutputStreamType;
					stage.MaxVertexCount = properties.MaxVertexCount;
					// DXIL states an instance count of 1 for a program without [instance]; only a larger count is an attribute.
					stage.InstanceCount = properties.InstanceCount > 1 ? properties.InstanceCount : 0;
					if ((properties.ActiveStreamMask & ~1) != 0)
					{
						for (int stream = 0; stream < 4; stream++)
						{
							if ((properties.ActiveStreamMask & (1 << stream)) != 0)
							{
								stage.Streams.Add(stream);
							}
						}
					}
					DxbcSignature outputs = ParseSignature("OSG1") ?? ParseSignature("OSGN") ?? DxbcSignature.Empty;
					if (outputs.Elements.Any(e => e.Stream != 0))
					{
						stage.OutputStreams.AddRange(outputs.Elements.Select(e => e.Stream));
					}
					Shader.StageInfo = stage;
				}
				break;
			case UShaderFunctionType.Hull:
				{
					UsilStageInfo stage = new();
					stage.InputControlPointCount = properties.InputControlPointCount;
					stage.OutputControlPointCount = properties.OutputControlPointCount;
					stage.Domain = properties.DomainKeyword;
					stage.Partitioning = properties.PartitioningKeyword;
					stage.OutputTopology = properties.OutputPrimitiveKeyword;
					stage.MaxTessFactor = properties.MaxTessFactor;
					stage.HasControlPointPhase = true;
					AddPatchConstants(stage, true);
					Shader.StageInfo = stage;
				}
				break;
			case UShaderFunctionType.Domain:
				{
					UsilStageInfo stage = new();
					stage.InputControlPointCount = properties.InputControlPointCount;
					stage.Domain = properties.DomainKeyword;
					AddPatchConstants(stage, false);
					Shader.StageInfo = stage;
				}
				break;
			case UShaderFunctionType.Compute:
				if (properties.ThreadGroupSize.Length == 3)
				{
					Shader.ThreadGroupSize = [.. properties.ThreadGroupSize];
				}
				break;
		}
	}

	private void AddPatchConstants(UsilStageInfo stage, bool isOutput)
	{
		DxbcSignature signature = ParseSignature("PSG1") ?? ParseSignature("PCSG") ?? DxbcSignature.Empty;
		foreach (DxbcSignatureElement element in signature.Elements)
		{
			stage.PatchConstants.Add(CreateInputOutput(element, isOutput));
		}
	}

	/// <summary>
	/// The USIL input or output of a signature element, as <see cref="AddSignature"/> creates it.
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

	/// <summary>
	/// Converts the patch constant function of a hull shader and adds it as the program's only phase.
	/// </summary>
	/// <remarks>
	/// The phase has its own registers, like the phases of a DXBC hull shader. Its unsupported instructions and required
	/// features are the hull program's, so the stage is reported with them.
	/// </remarks>
	private void ConvertPatchConstantPhase()
	{
		if (phaseFunction is not null || Shader.ShaderFunctionType != UShaderFunctionType.Hull || Shader.StageInfo is not { } stage)
		{
			return;
		}
		if (info.StageProperties.PatchConstantFunction is not { IsDeclaration: false } function)
		{
			throw new DxilException("The hull shader names no patch constant function with a body.");
		}
		DxilToUsil phase = new(container, info, function);
		phase.Convert();
		stage.Phases.Add(new UsilHullPhase(phase.Shader, false, 1));
		Shader.UnsupportedInstructions.AddRange(phase.Shader.UnsupportedInstructions);
		Shader.RequiredFeatures.UnionWith(phase.Shader.RequiredFeatures);
	}

	/// <summary>
	/// Converts the operations of geometry, hull, domain and compute programs and the stores to raw and structured views;
	/// returns false for any other operation.
	/// </summary>
	private bool TryConvertStageOperation(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		switch (opcode)
		{
			case DxilOpCode.EmitStream:
				return StreamOperation(arguments, UsilInstructionType.EmitVertex);
			case DxilOpCode.CutStream:
				return StreamOperation(arguments, UsilInstructionType.CutPrimitive);
			case DxilOpCode.EmitThenCutStream:
				return StreamOperation(arguments, UsilInstructionType.EmitVertexThenCut);
			case DxilOpCode.GSInstanceID:
				slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.InputGSInstanceID));
				return true;
			case DxilOpCode.OutputControlPointID:
				slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.OutputControlPointID));
				return true;
			case DxilOpCode.DomainLocation:
				{
					// domainLocation(component)
					if (!TryGetInteger(arguments[1], out long component) || component is < 0 or > 2)
					{
						return false;
					}
					UsilOperand location = new();
					location.OperandType = UsilOperandType.InputDomainPoint;
					location.Mask = [(int)component];
					slots[instruction] = new DxilOperandSlot(location);
				}
				return true;
			case DxilOpCode.LoadOutputControlPoint:
				return LoadOutputControlPoint(instruction, arguments);
			case DxilOpCode.LoadPatchConstant:
				return LoadPatchConstant(instruction, arguments);
			case DxilOpCode.StorePatchConstant:
				return StorePatchConstant(arguments);
			case DxilOpCode.ThreadId:
				return ThreadIdComponent(instruction, arguments, UsilOperandType.InputThreadID);
			case DxilOpCode.GroupId:
				return ThreadIdComponent(instruction, arguments, UsilOperandType.InputThreadGroupID);
			case DxilOpCode.ThreadIdInGroup:
				return ThreadIdComponent(instruction, arguments, UsilOperandType.InputThreadIDInGroup);
			case DxilOpCode.FlattenedThreadIdInGroup:
				slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.InputThreadIDInGroupFlattened));
				return true;
			case DxilOpCode.RawBufferStore:
				if (GetHandle(arguments[1], DxilResourceClass.UnorderedAccess) is not { Resource.Kind: DxilResourceKind.RawBuffer or DxilResourceKind.StructuredBuffer } view)
				{
					return false;
				}
				RawOrStructuredStore(instruction, arguments, view);
				return true;
			case DxilOpCode.BufferUpdateCounter:
				return UpdateCounter(instruction, arguments);
			default:
				return false;
		}
	}

	private bool StreamOperation(ReadOnlySpan<LlvmValue> arguments, UsilInstructionType type)
	{
		// emitStream(stream), cutStream(stream), emitThenCutStream(stream)
		if (!TryGetInteger(arguments[1], out long stream) || stream is < 0 or > 3)
		{
			return false;
		}
		UsilInstruction streamInstruction = new();
		streamInstruction.InstructionType = type;
		streamInstruction.SrcOperands.Add(new UsilOperand((int)stream));
		output.Add(streamInstruction);
		return true;
	}

	/// <summary>
	/// Sets the vertex or control point of an input operand: a constant array index, or the index value as a relative index.
	/// </summary>
	private void SetControlPoint(UsilOperand operand, UsilOperandType type, LlvmValue index)
	{
		operand.OperandType = type;
		if (TryGetInteger(index, out long constant))
		{
			operand.ArrayIndex = (int)constant;
		}
		else
		{
			operand.ArrayIndex = 0;
			operand.ArrayRelative = Read(index);
		}
	}

	private bool LoadOutputControlPoint(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// loadOutputControlPoint(id, row, column, control point): the outputs of the control point function.
		if (!TryGetInteger(arguments[1], out long id) || info.Outputs.FirstOrDefault(e => e.Id == id) is not { StartRow: >= 0 } element
			|| !TryGetInteger(arguments[2], out long row) || !TryGetInteger(arguments[3], out long column))
		{
			return false;
		}
		UsilOperand operand = new();
		operand.RegisterIndex = element.StartRow + (int)row;
		operand.Mask = [Math.Max(element.StartColumn, 0) + (int)column];
		SetControlPoint(operand, UsilOperandType.OutputControlPointRegister, arguments[4]);
		slots[instruction] = new DxilOperandSlot(operand);
		return true;
	}

	private bool LoadPatchConstant(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// loadPatchConstant(id, row, column)
		if (PatchConstantOperand(arguments) is not { } operand)
		{
			return false;
		}
		slots[instruction] = new DxilOperandSlot(operand);
		return true;
	}

	private bool StorePatchConstant(ReadOnlySpan<LlvmValue> arguments)
	{
		// storePatchConstant(id, row, column, value)
		if (PatchConstantOperand(arguments) is not { } operand)
		{
			return false;
		}
		Emit(UsilInstructionType.Move, operand, Read(arguments[4]));
		return true;
	}

	/// <summary>
	/// The patch constant register component that a loadPatchConstant or storePatchConstant addresses, or null.
	/// </summary>
	/// <remarks>
	/// The row of an element with several rows, such as SV_TessFactor, may be computed; it then indexes the patch constant
	/// array relative to the element's first register, as the relative indices of DXBC fork phases do.
	/// </remarks>
	private UsilOperand? PatchConstantOperand(ReadOnlySpan<LlvmValue> arguments)
	{
		if (!TryGetInteger(arguments[1], out long id) || info.PatchConstants.FirstOrDefault(e => e.Id == id) is not { StartRow: >= 0 } element
			|| !TryGetInteger(arguments[3], out long column))
		{
			return null;
		}
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.PatchConstantRegister;
		operand.Mask = [Math.Max(element.StartColumn, 0) + (int)column];
		if (TryGetInteger(arguments[2], out long row))
		{
			operand.ArrayIndex = element.StartRow + (int)row;
		}
		else
		{
			operand.ArrayIndex = element.StartRow;
			operand.ArrayRelative = Read(arguments[2]);
		}
		return operand;
	}

	private bool ThreadIdComponent(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, UsilOperandType type)
	{
		// threadId(component), groupId(component), threadIdInGroup(component)
		if (!TryGetInteger(arguments[1], out long component) || component is < 0 or > 2)
		{
			return false;
		}
		UsilOperand operand = Special(type);
		operand.Mask = [(int)component];
		slots[instruction] = new DxilOperandSlot(operand);
		return true;
	}
}
