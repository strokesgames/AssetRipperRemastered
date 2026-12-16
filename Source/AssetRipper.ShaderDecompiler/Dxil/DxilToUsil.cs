using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil.ControlFlow;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Converts the entry function of a DXIL module to a USIL program, so that the HLSL writer shared with the DXBC path can
/// write it.
/// </summary>
/// <remarks>
/// <para>
/// DXIL is scalar SSA. Every value that needs storage gets its own component of a temporary register, so values never
/// share storage and no liveness analysis is needed; the register storage analysis later decides per value whether it
/// lives in the float or the uint variable. Inputs, constant buffer members and constants are not copied: their uses
/// read them in place, as DXBC instructions do. Booleans are kept as the all-ones or zero masks DXBC comparisons produce.
/// </para>
/// <para>
/// The control flow is first structured by <see cref="DxilStructurizer"/>. Phi nodes get their own register component,
/// which is written by a copy on every edge into their block.
/// </para>
/// <para>
/// Operations without a USIL equivalent are written as an error comment, their results are set to zero so the output
/// still compiles, and they are listed in <see cref="UShaderProgram.UnsupportedInstructions"/>, which marks the stage as
/// partial.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	/// <summary>
	/// The deepest nesting of array types and aggregate constants the converter follows; real programs stay far below it.
	/// </summary>
	private const int MaxNestingDepth = 64;

	/// <summary>
	/// The most scalars a local or global array may have; larger ones are reported as unsupported.
	/// </summary>
	internal const long MaxArrayScalars = 4096;

	/// <summary>
	/// The most constants <see cref="Flatten"/> visits for one initializer. An aggregate may use one element constant many times,
	/// so a small module could otherwise describe an initializer with more elements than could ever be visited.
	/// </summary>
	private const int MaxFlattenVisits = 1 << 20;

	private readonly DxilContainer container;
	private readonly DxilModuleInfo info;
	private readonly Dictionary<LlvmValue, DxilValueSlot> slots = [];
	private readonly Dictionary<LlvmValue, List<LlvmInstruction>> users = [];
	private readonly Dictionary<LlvmGlobalVariable, int> globalArrays = [];
	private readonly List<UsilInstruction> prologue = [];
	private List<UsilInstruction> output = [];
	private int registerCount;
	private int laneRegister = -1;
	private int nextLane = 4;
	private int arrayCount;
	private UsilOperand? jumpFlag;

	/// <summary>
	/// Creates a converter for the entry function of <paramref name="info"/>.
	/// </summary>
	public DxilToUsil(DxilContainer container, DxilModuleInfo info)
	{
		this.container = container;
		this.info = info;
	}

	/// <summary>
	/// The converted program.
	/// </summary>
	public UShaderProgram Shader { get; } = new();

	/// <summary>
	/// Converts the program.
	/// </summary>
	/// <exception cref="DxilException">The control flow cannot be structured or the module is malformed.</exception>
	public void Convert()
	{
		Shader.ShaderFunctionType = GetFunctionType(container.ShaderKind);
		if (Shader.ShaderFunctionType == UShaderFunctionType.Unknown)
		{
			return;
		}
		if (phaseFunction is null)
		{
			ConvertSignatures();
			ConvertStageInfo();
		}
		DeclareResources();

		LlvmFunction function = phaseFunction ?? info.EntryFunction;
		DxilControlFlowGraph graph = new(function);
		List<DxilStructuredNode> nodes = DxilStructurizer.Structurize(graph);
		foreach (LlvmBasicBlock block in graph.Blocks)
		{
			foreach (LlvmInstruction instruction in block.Instructions)
			{
				foreach (LlvmValue operand in instruction.Operands)
				{
					if (!users.TryGetValue(operand, out List<LlvmInstruction>? list))
					{
						list = [];
						users.Add(operand, list);
					}
					list.Add(instruction);
				}
				if (instruction.Opcode == LlvmOpcode.Phi)
				{
					slots[instruction] = new DxilOperandSlot(IsWide(instruction.Type) ? AllocatePair() : AllocateLane());
					ClearIfSometimesUndefined(instruction);
				}
			}
		}

		ComputeLaneHints(graph);

		output = Shader.Instructions;
		EmitNodes(nodes);
		Shader.Instructions.InsertRange(0, prologue);
		if (Shader.Instructions.Count == 0 || Shader.Instructions[^1].InstructionType != UsilInstructionType.Return)
		{
			AddControl(UsilInstructionType.Return);
		}
		MergeMoves(Shader.Instructions);
		MergeAttributeEvaluations(Shader.Instructions);

		string tempPrefix = UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister);
		for (int i = 0; i < registerCount; i++)
		{
			Shader.Locals.Add(new UsilLocal("float4", tempPrefix + i.ToString(CultureInfo.InvariantCulture), UsilLocalType.Vector4));
		}
		CheckGroupAtomicSignedness();
		ConvertPatchConstantPhase();
	}

	private void ConvertSignatures()
	{
		DxbcSignature input = ParseSignature("ISG1") ?? ParseSignature("ISGN") ?? DxbcSignature.Empty;
		DxbcSignature output = ParseSignature("OSG1") ?? ParseSignature("OSGN") ?? DxbcSignature.Empty;
		AddSignature(input, false);
		AddSignature(output, true);

		if (Shader.ShaderFunctionType != UShaderFunctionType.Fragment)
		{
			return;
		}
		OrderInputsBySource();
		AssignUnpackedInputRegisters();
		foreach (DxilSignatureElement element in info.Inputs)
		{
			string modifier = element.Interpolation switch
			{
				DxilInterpolationMode.Constant => "nointerpolation",
				DxilInterpolationMode.LinearCentroid => "centroid",
				DxilInterpolationMode.LinearNoPerspective => "noperspective",
				DxilInterpolationMode.LinearNoPerspectiveCentroid => "noperspective centroid",
				DxilInterpolationMode.LinearSample => "sample",
				DxilInterpolationMode.LinearNoPerspectiveSample => "noperspective sample",
				_ => string.Empty,
			};
			// SV_Position is always interpolated without perspective; DXIL states it, HLSL source does not.
			if (modifier.Length == 0 || element.StartRow < 0 || (element.SemanticKind == DxilSemanticKind.Position && element.Interpolation == DxilInterpolationMode.LinearNoPerspective))
			{
				continue;
			}
			for (int row = 0; row < element.Rows; row++)
			{
				Shader.InputInterpolation[element.StartRow + row] = modifier;
			}
		}
	}

	/// <summary>
	/// Puts the pixel inputs the rasterizer generates in the order of their DXIL element ids, which is the order of the
	/// original parameters, after the interpolated inputs.
	/// </summary>
	/// <remarks>
	/// The signature part lists the values DXC does not pack after the packed ones, but the HLSL writer declares the
	/// rasterizer values as parameters in input order, and FXC packs SV_SampleIndex, SV_IsFrontFace and SV_PrimitiveID by
	/// parameter order. The interpolated inputs keep their order, which the vertex outputs share.
	/// </remarks>
	private void OrderInputsBySource()
	{
		List<UsilInputOutput> generated = Shader.Inputs
			.Where(i => i.SemanticName.ToUpperInvariant() is "SV_ISFRONTFACE" or "SV_SAMPLEINDEX" or "SV_PRIMITIVEID" or "SV_COVERAGE" or "SV_INNERCOVERAGE")
			.OrderBy(i => info.Inputs.FirstOrDefault(e => string.Equals(e.SemanticName, i.SemanticName, StringComparison.OrdinalIgnoreCase))?.Id ?? int.MaxValue)
			.ToList();
		if (generated.Count < 2)
		{
			return;
		}
		List<UsilInputOutput> interpolated = Shader.Inputs.Where(i => !generated.Contains(i)).ToList();
		Shader.Inputs.Clear();
		Shader.Inputs.AddRange(interpolated);
		Shader.Inputs.AddRange(generated);
	}

	private DxbcSignature? ParseSignature(string name)
	{
		return container.GetChunk(name) is { } data ? DxbcSignature.Parse(data, name) : null;
	}

	private void AddSignature(DxbcSignature signature, bool isOutput)
	{
		foreach (DxbcSignatureElement element in signature.Elements)
		{
			UsilInputOutput item = new(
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
			(isOutput ? Shader.Outputs : Shader.Inputs).Add(item);
		}
	}

	private void DeclareResources()
	{
		foreach (DxilResource resource in info.Resources)
		{
			int count = resource.RangeSize is > 0 and <= 64 ? (int)resource.RangeSize : 1;
			for (int i = 0; i < count; i++)
			{
				int register = resource.LowerBound + i;
				switch (resource.Class)
				{
					case DxilResourceClass.ConstantBuffer:
						Shader.ConstantBufferSizes[register] = Math.Max((resource.SizeInBytes + 15) / 16, 1);
						break;
					case DxilResourceClass.Sampler:
						Shader.Samplers[register] = resource.IsComparisonSampler;
						break;
					case DxilResourceClass.ShaderResource:
						Shader.Resources[register] = CreateResource(resource, register, false);
						break;
					case DxilResourceClass.UnorderedAccess:
						Shader.Uavs[register] = CreateResource(resource, register, true);
						break;
				}
			}
		}
	}

	private static UsilResource CreateResource(DxilResource resource, int register, bool writable)
	{
		UsilResourceType type = resource.Kind switch
		{
			DxilResourceKind.Texture1D => UsilResourceType.Texture1D,
			DxilResourceKind.Texture1DArray => UsilResourceType.Texture1DArray,
			DxilResourceKind.Texture2DArray => UsilResourceType.Texture2DArray,
			DxilResourceKind.Texture2DMS => UsilResourceType.Texture2DMS,
			DxilResourceKind.Texture2DMSArray => UsilResourceType.Texture2DMSArray,
			DxilResourceKind.Texture3D => UsilResourceType.Texture3D,
			DxilResourceKind.TextureCube => UsilResourceType.TextureCube,
			DxilResourceKind.TextureCubeArray => UsilResourceType.TextureCubeArray,
			DxilResourceKind.TypedBuffer => UsilResourceType.Buffer,
			DxilResourceKind.RawBuffer => UsilResourceType.ByteAddressBuffer,
			DxilResourceKind.StructuredBuffer => UsilResourceType.StructuredBuffer,
			_ => UsilResourceType.Texture2D,
		};
		(string elementType, UsilValueKind elementKind) = resource.ElementType switch
		{
			DxilComponentType.U32 or DxilComponentType.U16 or DxilComponentType.U64 => ("uint4", UsilValueKind.UInt),
			DxilComponentType.I32 or DxilComponentType.I16 or DxilComponentType.I64 => ("int4", UsilValueKind.Int),
			DxilComponentType.UNormF32 or DxilComponentType.UNormF16 => ("unorm float4", UsilValueKind.Float),
			DxilComponentType.SNormF32 or DxilComponentType.SNormF16 => ("snorm float4", UsilValueKind.Float),
			_ => ("float4", UsilValueKind.Float),
		};
		if (type is UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer)
		{
			(elementType, elementKind) = ("uint", UsilValueKind.UInt);
		}
		return new UsilResource(register, type, elementType, elementKind, resource.SampleCount, resource.Stride, writable);
	}

	private void EmitNodes(List<DxilStructuredNode> nodes)
	{
		foreach (DxilStructuredNode node in nodes)
		{
			switch (node)
			{
				case DxilBlockNode block:
					foreach (LlvmInstruction instruction in block.Block.Instructions)
					{
						if (instruction.Opcode != LlvmOpcode.Phi && !instruction.IsTerminator)
						{
							ConvertInstruction(instruction);
						}
					}
					break;
				case DxilEdgeNode edge:
					EmitPhiCopies(edge.From, edge.To);
					break;
				case DxilIfNode ifNode:
					{
						LlvmValue condition = ifNode.Block.Terminator!.Operands[0];
						UsilInstruction test = new();
						test.InstructionType = ifNode.Negate ? UsilInstructionType.IfFalse : UsilInstructionType.IfTrue;
						test.SrcOperands.Add(Read(condition));
						output.Add(test);
						EmitNodes(ifNode.Then);
						if (ifNode.Else.Count > 0)
						{
							AddControl(UsilInstructionType.Else);
							EmitNodes(ifNode.Else);
						}
						AddControl(UsilInstructionType.EndIf);
					}
					break;
				case DxilSwitchNode switchNode:
					{
						UsilInstruction header = new();
						header.InstructionType = UsilInstructionType.Switch;
						header.SrcOperands.Add(Read(switchNode.Block.Terminator!.Operands[0]));
						output.Add(header);
						foreach ((List<LlvmValue> values, bool isDefault, List<DxilStructuredNode> body) in switchNode.Cases)
						{
							foreach (LlvmValue value in values)
							{
								UsilInstruction label = new();
								label.InstructionType = UsilInstructionType.Case;
								label.SrcOperands.Add(Read(value));
								output.Add(label);
							}
							if (isDefault)
							{
								AddControl(UsilInstructionType.Default);
							}
							EmitNodes(body);
						}
						AddControl(UsilInstructionType.EndSwitch);
					}
					break;
				case DxilLoopNode loop:
					AddControl(UsilInstructionType.Loop);
					// A continue at the very end of the body is implied by the loop.
					EmitNodes(loop.Body[^1] is DxilJumpNode { Kind: DxilJumpKind.Continue } ? loop.Body.GetRange(0, loop.Body.Count - 1) : loop.Body);
					AddControl(UsilInstructionType.EndLoop);
					break;
				case DxilJumpNode jump:
					AddControl(jump.Kind switch
					{
						DxilJumpKind.Break => UsilInstructionType.Break,
						DxilJumpKind.Continue => UsilInstructionType.Continue,
						_ => UsilInstructionType.Return,
					});
					break;
				case DxilFlagNode flag:
					Emit(UsilInstructionType.Move, GetJumpFlag(), new UsilOperand(flag.Value));
					break;
				case DxilFlagCheckNode check:
					{
						UsilOperand taken = AllocateLane();
						Emit(UsilInstructionType.Equal, taken, GetJumpFlag(), new UsilOperand(check.Id)).IsIntVariant = true;
						UsilInstruction test = new();
						test.InstructionType = UsilInstructionType.IfTrue;
						test.SrcOperands.Add(new UsilOperand(taken));
						output.Add(test);
						EmitNodes(check.Body);
						AddControl(UsilInstructionType.EndIf);
					}
					break;
			}
		}
	}

	/// <summary>
	/// The register component of the jump flag of <see cref="DxilFlagNode"/>, cleared at the start of the program.
	/// </summary>
	private UsilOperand GetJumpFlag()
	{
		if (jumpFlag is null)
		{
			jumpFlag = AllocateLane();
			UsilInstruction clear = new();
			clear.InstructionType = UsilInstructionType.Move;
			clear.DestOperand = new UsilOperand(jumpFlag);
			clear.SrcOperands.Add(new UsilOperand(0));
			prologue.Add(clear);
		}
		return new UsilOperand(jumpFlag);
	}

	/// <summary>
	/// Sets the component of a phi with an undefined incoming value to zero at the start of the program.
	/// </summary>
	/// <remarks>
	/// The edge an undefined value comes in on gets no copy, so on that path the component is never written. Reading such a
	/// component is harmless, since any value is allowed, but FXC can reject the program when it reads a register no path
	/// wrote ("temp not initialized").
	/// </remarks>
	private void ClearIfSometimesUndefined(LlvmInstruction phi)
	{
		if (!phi.Operands.Any(o => o is LlvmConstant { Kind: LlvmConstantKind.Undef }))
		{
			return;
		}
		UsilOperand component = ((DxilOperandSlot)slots[phi]).Operand;
		UsilOperand zero = new(0);
		if (component.Mask.Length == 2)
		{
			// The two words of a 64-bit value.
			zero.ImmInt = [0, 0];
			zero.Mask = [0, 1];
		}
		UsilInstruction clear = new();
		clear.InstructionType = UsilInstructionType.Move;
		clear.DestOperand = new UsilOperand(component);
		clear.SrcOperands.Add(zero);
		prologue.Add(clear);
	}

	private void EmitPhiCopies(LlvmBasicBlock from, LlvmBasicBlock to)
	{
		List<(UsilOperand Destination, UsilOperand Source)> copies = [];
		foreach (LlvmInstruction phi in to.Instructions)
		{
			if (phi.Opcode != LlvmOpcode.Phi)
			{
				continue;
			}
			int index = Array.IndexOf(phi.Targets, from);
			if (index < 0 || phi.Operands[index] is LlvmConstant { Kind: LlvmConstantKind.Undef })
			{
				continue;
			}
			UsilOperand destination = Read(phi);
			UsilOperand source = Read(phi.Operands[index]);
			if (!SameLane(destination, source))
			{
				copies.Add((destination, source));
			}
		}
		// The copies happen at once: when one reads a phi another one writes, go through scratch components first.
		bool overlap = copies.Any(c => copies.Any(d => SharesLane(c.Source, d.Destination)));
		if (overlap)
		{
			List<(UsilOperand, UsilOperand)> staged = [];
			foreach ((UsilOperand destination, UsilOperand source) in copies)
			{
				UsilOperand scratch = destination.Mask.Length == 2 ? AllocatePair() : AllocateLane();
				Emit(UsilInstructionType.Move, scratch, source);
				staged.Add((destination, new UsilOperand(scratch)));
			}
			copies = staged;
		}
		foreach ((UsilOperand destination, UsilOperand source) in copies)
		{
			Emit(UsilInstructionType.Move, destination, source);
		}
	}

	/// <summary>
	/// Whether two register operands have a component in common, such as the two words of a double and one of them.
	/// </summary>
	private static bool SharesLane(UsilOperand a, UsilOperand b)
	{
		return a.OperandType == UsilOperandType.TempRegister && b.OperandType == UsilOperandType.TempRegister
			&& a.RegisterIndex == b.RegisterIndex && a.Mask.Intersect(b.Mask).Any();
	}

	private static bool SameLane(UsilOperand a, UsilOperand b)
	{
		return a.OperandType == UsilOperandType.TempRegister && b.OperandType == UsilOperandType.TempRegister
			&& a.RegisterIndex == b.RegisterIndex && a.Mask.Length == 1 && b.Mask.Length == 1 && a.Mask[0] == b.Mask[0]
			&& !b.Negative && !b.AbsoluteValue;
	}

	private void ConvertInstruction(LlvmInstruction instruction)
	{
		if (InvolvesWideValue(instruction))
		{
			if (!TryConvertWideValue(instruction))
			{
				Unsupported(instruction, $"64-bit {instruction}");
			}
			return;
		}
		switch (instruction.Opcode)
		{
			case LlvmOpcode.Binary:
				ConvertBinary(instruction);
				break;
			case LlvmOpcode.Cast when instruction.Type.Kind == LlvmTypeKind.Pointer && GetGroupPointer(instruction.Operands[0]) is { } groupPointer:
				// Thread group memory holds dwords, so a pointer cast between 32-bit types points to the same scalar.
				slots[instruction] = groupPointer;
				break;
			case LlvmOpcode.Cast:
				ConvertCast(instruction);
				break;
			case LlvmOpcode.Compare:
				ConvertCompare(instruction);
				break;
			case LlvmOpcode.Select:
				Define(instruction, UsilInstructionType.MoveConditional, Read(instruction.Operands[0]), Read(instruction.Operands[1]), Read(instruction.Operands[2]));
				break;
			case LlvmOpcode.ExtractValue:
				ConvertExtractValue(instruction);
				break;
			case LlvmOpcode.ExtractElement:
				ConvertExtractElement(instruction);
				break;
			case LlvmOpcode.InsertElement:
				ConvertInsertElement(instruction);
				break;
			case LlvmOpcode.ShuffleVector:
				ConvertShuffleVector(instruction);
				break;
			case LlvmOpcode.Call:
				ConvertCall(instruction);
				break;
			case LlvmOpcode.Alloca:
				ConvertAlloca(instruction);
				break;
			case LlvmOpcode.ElementPointer:
				ConvertElementPointer(instruction);
				break;
			case LlvmOpcode.Load or LlvmOpcode.Store when GetGroupPointer(instruction.Operands[0]) is { } groupAccess:
				ConvertGroupMemoryAccess(instruction, groupAccess);
				break;
			case LlvmOpcode.AtomicReadModifyWrite:
			case LlvmOpcode.CompareExchange:
				ConvertGroupAtomic(instruction);
				break;
			case LlvmOpcode.Load:
				if (GetPointer(instruction.Operands[0]) is { } source)
				{
					Define(instruction, UsilInstructionType.Move, ArrayElement(source));
				}
				else
				{
					Unsupported(instruction, "load from this pointer");
				}
				break;
			case LlvmOpcode.Store:
				if (GetPointer(instruction.Operands[0]) is { } target)
				{
					Emit(UsilInstructionType.Move, ArrayElement(target), Read(instruction.Operands[1]));
				}
				else
				{
					Unsupported(instruction, "store to this pointer");
				}
				break;
			default:
				Unsupported(instruction, instruction.Opcode.ToString());
				break;
		}
	}

	private void ConvertBinary(LlvmInstruction instruction)
	{
		LlvmBinaryOpcode opcode = (LlvmBinaryOpcode)instruction.SubOpcode;
		UsilOperand left = Read(instruction.Operands[0]);
		UsilOperand right = Read(instruction.Operands[1]);
		if (instruction.Type.IsFloatingPoint)
		{
			UsilInstructionType? type = opcode switch
			{
				LlvmBinaryOpcode.Add => UsilInstructionType.Add,
				LlvmBinaryOpcode.Sub => UsilInstructionType.Subtract,
				LlvmBinaryOpcode.Mul => UsilInstructionType.Multiply,
				LlvmBinaryOpcode.SDiv => UsilInstructionType.Divide,
				_ => null,
			};
			if (opcode == LlvmBinaryOpcode.SRem)
			{
				FloatRemainder(instruction);
				return;
			}
			if (type is null)
			{
				Unsupported(instruction, opcode.ToString());
				return;
			}
			Define(instruction, type.Value, left, right);
			return;
		}
		if (!instruction.Type.IsInteger)
		{
			Unsupported(instruction, $"{opcode} on {instruction.Type}");
			return;
		}
		(UsilInstructionType integerType, bool isInt, bool isUnsigned) = opcode switch
		{
			LlvmBinaryOpcode.Add => (UsilInstructionType.Add, true, false),
			LlvmBinaryOpcode.Sub => (UsilInstructionType.Subtract, true, false),
			LlvmBinaryOpcode.Mul => (UsilInstructionType.Multiply, true, false),
			LlvmBinaryOpcode.UDiv => (UsilInstructionType.Divide, true, true),
			LlvmBinaryOpcode.SDiv => (UsilInstructionType.Divide, true, false),
			LlvmBinaryOpcode.URem => (UsilInstructionType.Remainder, true, true),
			LlvmBinaryOpcode.Shl => (UsilInstructionType.ShiftLeft, true, false),
			LlvmBinaryOpcode.LShr => (UsilInstructionType.ShiftRight, true, true),
			LlvmBinaryOpcode.AShr => (UsilInstructionType.ShiftRight, true, false),
			LlvmBinaryOpcode.And => (UsilInstructionType.And, false, false),
			LlvmBinaryOpcode.Or => (UsilInstructionType.Or, false, false),
			LlvmBinaryOpcode.Xor => (UsilInstructionType.Xor, false, false),
			_ => (UsilInstructionType.Comment, false, false),
		};
		if (integerType == UsilInstructionType.Comment)
		{
			SignedRemainder(instruction);
			return;
		}
		UsilInstruction result = Define(instruction, integerType, left, right);
		result.IsIntVariant = isInt;
		result.IsIntUnsigned = isUnsigned;
	}

	private void ConvertCast(LlvmInstruction instruction)
	{
		LlvmCastOpcode opcode = (LlvmCastOpcode)instruction.SubOpcode;
		LlvmValue value = instruction.Operands[0];
		UsilOperand source = Read(value);
		int sourceWidth = value.Type.IsInteger ? value.Type.Width : 32;
		switch (opcode)
		{
			case LlvmCastOpcode.FPToUI:
				Define(instruction, UsilInstructionType.FloatToUInt, source);
				break;
			case LlvmCastOpcode.FPToSI:
				Define(instruction, UsilInstructionType.FloatToInt, source);
				break;
			case LlvmCastOpcode.UIToFP when sourceWidth == 1:
				Define(instruction, UsilInstructionType.MoveConditional, source, new UsilOperand(1f), new UsilOperand(0f));
				break;
			case LlvmCastOpcode.SIToFP when sourceWidth == 1:
				Define(instruction, UsilInstructionType.MoveConditional, source, new UsilOperand(-1f), new UsilOperand(0f));
				break;
			case LlvmCastOpcode.UIToFP:
				Define(instruction, UsilInstructionType.UIntToFloat, source);
				break;
			case LlvmCastOpcode.SIToFP:
				Define(instruction, UsilInstructionType.IntToFloat, source);
				break;
			case LlvmCastOpcode.ZExt when sourceWidth == 1:
				Define(instruction, UsilInstructionType.MoveConditional, source, new UsilOperand(1), new UsilOperand(0));
				break;
			case LlvmCastOpcode.SExt when sourceWidth is > 1 and < 32:
				{
					UsilInstruction extend = Define(instruction, UsilInstructionType.BitFieldExtractSigned, new UsilOperand(sourceWidth), new UsilOperand(0), source);
					extend.IsIntVariant = true;
				}
				break;
			case LlvmCastOpcode.Trunc when instruction.Type.Width == 1:
				{
					UsilOperand bit = AllocateLane();
					Emit(UsilInstructionType.And, bit, source, new UsilOperand(1));
					UsilInstruction test = Define(instruction, UsilInstructionType.NotEqual, new UsilOperand(bit), new UsilOperand(0));
					test.IsIntVariant = true;
				}
				break;
			case LlvmCastOpcode.Trunc when instruction.Type.Width < 32:
				Define(instruction, UsilInstructionType.And, source, new UsilOperand(unchecked((int)((1u << instruction.Type.Width) - 1))));
				break;
			case LlvmCastOpcode.ZExt:
			case LlvmCastOpcode.SExt:
			case LlvmCastOpcode.Trunc:
			case LlvmCastOpcode.FPExt:
			case LlvmCastOpcode.FPTrunc:
			case LlvmCastOpcode.BitCast:
				Define(instruction, UsilInstructionType.Move, source);
				break;
			default:
				Unsupported(instruction, opcode.ToString());
				break;
		}
	}

	private void ConvertCompare(LlvmInstruction instruction)
	{
		LlvmPredicate predicate = (LlvmPredicate)instruction.SubOpcode;
		UsilOperand left = Read(instruction.Operands[0]);
		UsilOperand right = Read(instruction.Operands[1]);
		bool isInt = (int)predicate >= (int)LlvmPredicate.IntEqual;
		bool isUnsigned = predicate is LlvmPredicate.UnsignedGreater or LlvmPredicate.UnsignedGreaterOrEqual or LlvmPredicate.UnsignedLess or LlvmPredicate.UnsignedLessOrEqual;
		// Unordered and ordered forms differ only for NaN; HLSL comparisons are ordered except !=, as are DXBC's.
		UsilInstructionType? type = predicate switch
		{
			LlvmPredicate.OrderedEqual or LlvmPredicate.UnorderedEqual or LlvmPredicate.IntEqual => UsilInstructionType.Equal,
			LlvmPredicate.OrderedNotEqual or LlvmPredicate.UnorderedNotEqual or LlvmPredicate.IntNotEqual => UsilInstructionType.NotEqual,
			LlvmPredicate.OrderedGreater or LlvmPredicate.UnorderedGreater or LlvmPredicate.UnsignedGreater or LlvmPredicate.SignedGreater => UsilInstructionType.GreaterThan,
			LlvmPredicate.OrderedGreaterOrEqual or LlvmPredicate.UnorderedGreaterOrEqual or LlvmPredicate.UnsignedGreaterOrEqual or LlvmPredicate.SignedGreaterOrEqual => UsilInstructionType.GreaterThanOrEqual,
			LlvmPredicate.OrderedLess or LlvmPredicate.UnorderedLess or LlvmPredicate.UnsignedLess or LlvmPredicate.SignedLess => UsilInstructionType.LessThan,
			LlvmPredicate.OrderedLessOrEqual or LlvmPredicate.UnorderedLessOrEqual or LlvmPredicate.UnsignedLessOrEqual or LlvmPredicate.SignedLessOrEqual => UsilInstructionType.LessThanOrEqual,
			_ => null,
		};
		switch (predicate)
		{
			case LlvmPredicate.FalseAlways:
				Define(instruction, UsilInstructionType.Move, new UsilOperand(0));
				return;
			case LlvmPredicate.TrueAlways:
				Define(instruction, UsilInstructionType.Move, new UsilOperand(-1));
				return;
			case LlvmPredicate.Ordered:
			case LlvmPredicate.Unordered:
				{
					// ord: neither operand is NaN; uno: either is. x != x holds exactly for NaN.
					bool unordered = predicate == LlvmPredicate.Unordered;
					UsilInstructionType test = unordered ? UsilInstructionType.NotEqual : UsilInstructionType.Equal;
					UsilOperand first = AllocateLane();
					Emit(test, first, left, new UsilOperand(left));
					UsilOperand second = AllocateLane();
					Emit(test, second, right, new UsilOperand(right));
					Define(instruction, unordered ? UsilInstructionType.Or : UsilInstructionType.And, new UsilOperand(first), new UsilOperand(second));
				}
				return;
		}
		if (type is null)
		{
			Unsupported(instruction, predicate.ToString());
			return;
		}
		UsilInstruction result = Define(instruction, type.Value, left, right);
		result.IsIntVariant = isInt;
		result.IsIntUnsigned = isUnsigned;
	}

	private void ConvertExtractValue(LlvmInstruction instruction)
	{
		LlvmValue aggregate = instruction.Operands[0];
		int index = instruction.Indices.Length == 1 ? (int)instruction.Indices[0] : -1;
		DxilValueSlot? slot = slots.GetValueOrDefault(aggregate);
		switch (slot)
		{
			case DxilVectorSlot vector when index is >= 0 and < 4:
				slots[instruction] = new DxilOperandSlot(Temp(vector.Register, [index]));
				break;
			case DxilConstantBufferRowSlot row when index is >= 0 and < 4 && aggregate.Type.Members.Count == 4:
				{
					UsilOperand operand = new(row.Row);
					operand.Mask = [index];
					slots[instruction] = new DxilOperandSlot(operand);
				}
				break;
			default:
				Unsupported(instruction, $"extractvalue {index} of {aggregate.Type}");
				break;
		}
	}

	private void ConvertAlloca(LlvmInstruction instruction)
	{
		LlvmType allocated = instruction.ExplicitType ?? instruction.Type.ElementType!;
		long length = GetScalarCount(allocated);
		if (length is <= 0 or > MaxArrayScalars)
		{
			Unsupported(instruction, $"alloca of {allocated}");
			return;
		}
		slots[instruction] = new DxilPointerSlot(DeclareArray((int)length), 0, null);
	}

	private int DeclareArray(int length)
	{
		int array = arrayCount++;
		UsilLocal local = new("float4", UsilOperand.GetTypeShortForm(UsilOperandType.IndexableTempRegister) + array.ToString(CultureInfo.InvariantCulture), UsilLocalType.Vector4, true);
		local.ArrayLength = length;
		Shader.Locals.Add(local);
		return array;
	}

	/// <summary>
	/// The number of scalars in a type built of arrays and scalars, or -1 for other types and for arrays nested deeper than
	/// <see cref="MaxNestingDepth"/>.
	/// </summary>
	/// <remarks>
	/// Counts above <paramref name="limit"/> are returned as <paramref name="limit"/> + 1, which every caller rejects,
	/// so array lengths from the module can never overflow the count.
	/// </remarks>
	/// <param name="type">The type.</param>
	/// <param name="limit">The largest count that is returned as it is: <see cref="MaxArrayScalars"/> unless given.</param>
	internal static long GetScalarCount(LlvmType type, long limit = MaxArrayScalars)
	{
		long count = 1;
		for (int depth = 0; depth <= MaxNestingDepth; depth++)
		{
			if (type.IsFloatingPoint || type.IsInteger)
			{
				return count;
			}
			if (type.Kind != LlvmTypeKind.Array || type.ElementType is not { } element)
			{
				return -1;
			}
			if (type.Count < 0)
			{
				return -1;
			}
			if (type.Count > limit || count * type.Count > limit)
			{
				return limit + 1;
			}
			count *= type.Count;
			type = element;
		}
		return -1;
	}

	private DxilPointerSlot? GetPointer(LlvmValue pointer)
	{
		if (slots.GetValueOrDefault(pointer) is DxilPointerSlot slot)
		{
			return slot;
		}
		if (pointer is LlvmGlobalVariable global)
		{
			return GetGlobalArray(global, out _);
		}
		if (pointer is LlvmConstant { Kind: LlvmConstantKind.ElementPointer } expression && expression.Elements.Length > 0 && expression.Elements[0] is LlvmGlobalVariable baseGlobal)
		{
			DxilPointerSlot? root = GetGlobalArray(baseGlobal, out LlvmType? type);
			return root is null || type is null ? null : Offset(root, type, expression.Elements.AsSpan(1));
		}
		return null;
	}

	private DxilPointerSlot? GetGlobalArray(LlvmGlobalVariable global, out LlvmType? type)
	{
		type = global.ValueType;
		if (global.AddressSpace != 0)
		{
			return null;
		}
		if (!globalArrays.TryGetValue(global, out int array))
		{
			long length = GetScalarCount(global.ValueType);
			if (length is <= 0 or > MaxArrayScalars)
			{
				return null;
			}
			array = DeclareArray((int)length);
			globalArrays.Add(global, array);
			// The initializer is copied into the array before the program runs, like DXBC's immediate constant buffer.
			List<LlvmConstant> scalars = [];
			if (global.Initializer is LlvmConstant initializer)
			{
				int visits = MaxFlattenVisits;
				Flatten(initializer, scalars, length, ref visits);
			}
			for (int i = 0; i < scalars.Count && i < length; i++)
			{
				UsilInstruction move = new();
				move.InstructionType = UsilInstructionType.Move;
				move.DestOperand = ArrayElement(new DxilPointerSlot(array, i, null));
				move.SrcOperands.Add(Immediate(scalars[i]));
				prologue.Add(move);
			}
		}
		return new DxilPointerSlot(array, 0, null);
	}

	/// <summary>
	/// Appends the scalars of <paramref name="constant"/> to <paramref name="scalars"/>, up to <paramref name="limit"/> of them.
	/// </summary>
	/// <exception cref="DxilException">The constant is nested deeper than <see cref="MaxNestingDepth"/>, or it takes more
	/// than <see cref="MaxFlattenVisits"/> visits.</exception>
	internal static void Flatten(LlvmConstant constant, List<LlvmConstant> scalars, long limit, ref int visits, int depth = 0)
	{
		if (depth > MaxNestingDepth)
		{
			throw new DxilException("A global initializer is nested too deeply.");
		}
		if (--visits < 0)
		{
			throw new DxilException("A global initializer has too many elements.");
		}
		if (scalars.Count >= limit)
		{
			return;
		}
		switch (constant.Kind)
		{
			case LlvmConstantKind.Aggregate:
				foreach (LlvmValue element in constant.Elements)
				{
					if (element is LlvmConstant elementConstant)
					{
						Flatten(elementConstant, scalars, limit, ref visits, depth + 1);
					}
					if (scalars.Count >= limit)
					{
						break;
					}
				}
				break;
			case LlvmConstantKind.Data:
				{
					LlvmType elementType = constant.Type.ElementType ?? constant.Type;
					foreach (ulong bits in constant.Data)
					{
						if (scalars.Count >= limit)
						{
							break;
						}
						LlvmConstant element = new(elementType, elementType.IsFloatingPoint ? LlvmConstantKind.Float : LlvmConstantKind.Integer);
						element.Bits = bits;
						scalars.Add(element);
					}
				}
				break;
			case LlvmConstantKind.Null:
				{
					long count = GetScalarCount(constant.Type);
					LlvmType scalarType = constant.Type;
					while (scalarType.Kind == LlvmTypeKind.Array && scalarType.ElementType is { } inner)
					{
						scalarType = inner;
					}
					for (long i = 0; i < count && scalars.Count < limit; i++)
					{
						scalars.Add(new LlvmConstant(scalarType, LlvmConstantKind.Null));
					}
				}
				break;
			default:
				scalars.Add(constant);
				break;
		}
	}

	private void ConvertElementPointer(LlvmInstruction instruction)
	{
		if (TryConvertGroupElementPointer(instruction))
		{
			return;
		}
		DxilPointerSlot? root = GetPointer(instruction.Operands[0]);
		LlvmType? sourceType = instruction.ExplicitType;
		if (root is null || sourceType is null)
		{
			Unsupported(instruction, "getelementptr on this pointer");
			return;
		}
		DxilPointerSlot? result = Offset(root, sourceType, instruction.Operands.AsSpan(1));
		if (result is null)
		{
			Unsupported(instruction, "getelementptr with these indices");
			return;
		}
		slots[instruction] = result;
	}

	/// <summary>
	/// Applies getelementptr indices: the first steps over whole objects of <paramref name="type"/>, the others index into it.
	/// </summary>
	private DxilPointerSlot? Offset(DxilPointerSlot root, LlvmType type, ReadOnlySpan<LlvmValue> indices)
	{
		int constant = root.Index;
		UsilOperand? relative = root.Relative;
		LlvmType current = type;
		for (int i = 0; i < indices.Length; i++)
		{
			long stride;
			if (i == 0)
			{
				stride = GetScalarCount(current);
			}
			else
			{
				if (current.Kind != LlvmTypeKind.Array || current.ElementType is null)
				{
					return null;
				}
				current = current.ElementType;
				stride = GetScalarCount(current);
			}
			if (stride <= 0)
			{
				return null;
			}
			if (TryGetInteger(indices[i], out long index))
			{
				constant = checked(constant + (int)(index * stride));
				continue;
			}
			UsilOperand dynamic = Read(indices[i]);
			if (stride != 1)
			{
				UsilOperand scaled = AllocateLane();
				UsilInstruction multiply = Emit(UsilInstructionType.Multiply, scaled, dynamic, new UsilOperand((int)stride));
				multiply.IsIntVariant = true;
				dynamic = new UsilOperand(scaled);
			}
			if (relative is not null)
			{
				UsilOperand sum = AllocateLane();
				UsilInstruction add = Emit(UsilInstructionType.Add, sum, relative, dynamic);
				add.IsIntVariant = true;
				dynamic = new UsilOperand(sum);
			}
			relative = dynamic;
		}
		return new DxilPointerSlot(root.Array, constant, relative);
	}

	private static UsilOperand ArrayElement(DxilPointerSlot pointer)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.IndexableTempRegister;
		operand.RegisterIndex = pointer.Array;
		operand.ArrayIndex = pointer.Index;
		operand.ArrayRelative = pointer.Relative is null ? null : new UsilOperand(pointer.Relative);
		operand.Mask = [0];
		return operand;
	}

	/// <summary>
	/// Reads an SSA value as an operand. Every call returns a new operand object.
	/// </summary>
	private UsilOperand Read(LlvmValue value)
	{
		if (value is LlvmConstant constant)
		{
			return IsWide(constant.Type) ? WideImmediate(constant) : Immediate(constant);
		}
		if (slots.TryGetValue(value, out DxilValueSlot? slot) && slot is DxilOperandSlot operandSlot)
		{
			return new UsilOperand(operandSlot.Operand);
		}
		throw new DxilException($"The value {value} is used before it is defined, or it is not a scalar.");
	}

	private static UsilOperand Immediate(LlvmConstant constant)
	{
		uint bits = constant.Kind is LlvmConstantKind.Integer or LlvmConstantKind.Float ? constant.GetRegisterBits() : 0;
		if (constant.Type.IsFloatingPoint)
		{
			return new UsilOperand(BitConverter.Int32BitsToSingle(unchecked((int)bits)));
		}
		return new UsilOperand(unchecked((int)bits));
	}

	private static bool TryGetInteger(LlvmValue value, out long result)
	{
		switch (value)
		{
			case LlvmConstant { Kind: LlvmConstantKind.Integer } constant:
				result = constant.IntegerValue;
				return true;
			case LlvmConstant { Kind: LlvmConstantKind.Null or LlvmConstantKind.Undef }:
				result = 0;
				return true;
			default:
				result = 0;
				return false;
		}
	}

	private static UsilOperand Temp(int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.TempRegister;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}

	private UsilOperand AllocateLane()
	{
		if (nextLane >= 4)
		{
			laneRegister = registerCount++;
			nextLane = 0;
		}
		return Temp(laneRegister, [nextLane++]);
	}

	private int AllocateRegister()
	{
		return registerCount++;
	}

	/// <summary>
	/// Emits an instruction that defines <paramref name="instruction"/>'s value in a new register component.
	/// </summary>
	private UsilInstruction Define(LlvmInstruction instruction, UsilInstructionType type, params UsilOperand[] sources)
	{
		UsilOperand destination = laneHints.TryGetValue(instruction, out UsilOperand? hint) ? new UsilOperand(hint) : AllocateLane();
		slots[instruction] = new DxilOperandSlot(destination);
		return Emit(type, new UsilOperand(destination), sources);
	}

	private UsilInstruction Emit(UsilInstructionType type, UsilOperand destination, params UsilOperand[] sources)
	{
		UsilInstruction result = new();
		result.InstructionType = type;
		result.DestOperand = destination;
		result.SrcOperands.AddRange(sources);
		output.Add(result);
		return result;
	}

	private void AddControl(UsilInstructionType type)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		output.Add(instruction);
	}

	/// <summary>
	/// Records an instruction that has no USIL equivalent: an error comment, zero for its result, and an entry in the report.
	/// </summary>
	private void Unsupported(LlvmInstruction instruction, string description)
	{
		string text = instruction.Opcode == LlvmOpcode.Call && instruction.Callee is { } callee
			? $"{callee.Name} ({description})"
			: description;
		Shader.UnsupportedInstructions.Add(text);
		UsilInstruction comment = new();
		comment.InstructionType = UsilInstructionType.Comment;
		UsilOperand commentOperand = new();
		commentOperand.OperandType = UsilOperandType.Comment;
		commentOperand.Comment = $" ERROR: unsupported DXIL instruction, not decompiled: {text}";
		comment.DestOperand = commentOperand;
		output.Add(comment);
		if (instruction.Type.IsFirstClass)
		{
			if (instruction.Type.Kind == LlvmTypeKind.Struct)
			{
				int register = AllocateRegister();
				Emit(UsilInstructionType.Move, Temp(register, [0, 1, 2, 3]), new UsilOperand(0));
				slots[instruction] = new DxilVectorSlot(register);
			}
			else if (instruction.Type.IsInteger || instruction.Type.IsFloatingPoint)
			{
				Define(instruction, UsilInstructionType.Move, instruction.Type.IsFloatingPoint ? new UsilOperand(0f) : new UsilOperand(0));
			}
		}
	}
}
