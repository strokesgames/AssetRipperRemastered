using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// Converts one instruction that is not a terminator or merge instruction.
	/// </summary>
	private void ConvertInstruction(SpirvInstruction instruction, SpirvBlock block, int index)
	{
		if (SpirvOpInfo.HasResultType(instruction.Op) && SpirvOpInfo.HasResult(instruction.Op) && skipped.Contains(instruction[1]))
		{
			return;
		}
		switch (instruction.Op)
		{
			case SpirvOp.Nop:
			case SpirvOp.Line:
			case SpirvOp.NoLine:
			case SpirvOp.Undef:
			case SpirvOp.Phi:
			case SpirvOp.SelectionMerge:
			case SpirvOp.LoopMerge:
				break;
			case SpirvOp.MemoryBarrier:
				if (!(entryPoint.Model == SpirvExecutionModel.GLCompute ? TryConvertComputeBarrier(instruction, block, index) : TryConvertMemoryBarrier(instruction)))
				{
					Unsupported(instruction, "the memory semantics are not a constant");
				}
				break;
			case SpirvOp.ControlBarrier when entryPoint.Model == SpirvExecutionModel.GLCompute:
				if (!TryConvertComputeBarrier(instruction, block, index))
				{
					Unsupported(instruction, "the memory semantics are not a constant");
				}
				break;
			case SpirvOp.Variable:
				DeclareLocalVariable(instruction, module.GetType(GetResultType(instruction).ElementType));
				break;
			case SpirvOp.Load:
				ConvertLoad(instruction);
				break;
			case SpirvOp.Store:
				ConvertStore(instruction, block, index);
				break;
			case SpirvOp.AccessChain:
			case SpirvOp.InBoundsAccessChain:
				ConvertAccessChain(instruction);
				break;
			case SpirvOp.CopyObject:
			case SpirvOp.CopyLogical:
				if (paths.ContainsKey(instruction[2]) || variables.ContainsKey(instruction[2]))
				{
					paths[instruction[1]] = ResolvePointer(instruction[2]);
				}
				else
				{
					values[instruction[1]] = GetValue(instruction[2]);
				}
				break;
			case SpirvOp.CopyMemory:
				{
					AccessPath source = ResolvePointer(instruction[1]);
					SpirvType type = GetPointeeType(source);
					SpirvValue? value = GetComponentCount(type) > 0
						? GetLocation(source, out _) is { } location ? new SpirvValue(location, GetKind(type)) : null
						: LoadComposite(source, type);
					if (value is null)
					{
						Unsupported(instruction, "the copied memory cannot be represented");
					}
					else
					{
						StoreValue(ResolvePointer(instruction[0]), value, instruction);
					}
				}
				break;
			case SpirvOp.Bitcast:
				ConvertBitcast(instruction);
				break;
			case SpirvOp.UConvert:
			case SpirvOp.SConvert:
			case SpirvOp.FConvert:
				ConvertBitcast(instruction);
				break;
			case SpirvOp.VectorShuffle:
				ConvertShuffle(instruction);
				break;
			case SpirvOp.CompositeExtract:
				ConvertExtract(instruction);
				break;
			case SpirvOp.CompositeConstruct:
				ConvertConstruct(instruction);
				break;
			case SpirvOp.CompositeInsert:
				ConvertInsert(instruction);
				break;
			case SpirvOp.VectorExtractDynamic:
				ConvertExtractDynamic(instruction);
				break;
			case SpirvOp.SampledImage:
				{
					SpirvValue image = GetValue(instruction[2]);
					SpirvValue sampler = GetValue(instruction[3]);
					values[instruction[1]] = SpirvValue.ForResource(image.Texture, sampler.Sampler, image.ImageType);
				}
				break;
			case SpirvOp.Image:
				{
					SpirvValue sampledImage = GetValue(instruction[2]);
					values[instruction[1]] = SpirvValue.ForResource(sampledImage.Texture, -1, sampledImage.ImageType);
				}
				break;
			case SpirvOp.ImageSampleImplicitLod:
			case SpirvOp.ImageSampleExplicitLod:
			case SpirvOp.ImageSampleDrefImplicitLod:
			case SpirvOp.ImageSampleDrefExplicitLod:
				ConvertImageSample(instruction);
				break;
			case SpirvOp.ImageFetch:
				ConvertImageFetch(instruction);
				break;
			case SpirvOp.ImageGather:
			case SpirvOp.ImageDrefGather:
				ConvertImageGather(instruction);
				break;
			case SpirvOp.ImageQuerySizeLod:
			case SpirvOp.ImageQuerySize:
			case SpirvOp.ImageQueryLevels:
				ConvertImageQuerySize(instruction);
				break;
			case SpirvOp.ImageQuerySamples:
				ConvertImageQuerySamples(instruction);
				break;
			case SpirvOp.ImageQueryLod:
				ConvertImageQueryLod(instruction);
				break;
			case SpirvOp.ImageRead:
				ConvertImageRead(instruction);
				break;
			case SpirvOp.ImageWrite:
				ConvertImageWrite(instruction);
				break;
			case SpirvOp.ConvertFToU:
				Unary(instruction, UsilInstructionType.FloatToUInt);
				break;
			case SpirvOp.ConvertFToS:
				Unary(instruction, UsilInstructionType.FloatToInt);
				break;
			case SpirvOp.ConvertSToF:
				Unary(instruction, UsilInstructionType.IntToFloat);
				break;
			case SpirvOp.ConvertUToF:
				Unary(instruction, UsilInstructionType.UIntToFloat);
				break;
			case SpirvOp.QuantizeToF16:
				{
					UsilOperand dest = DefineResult(instruction);
					UsilOperand half = NewTemporary(dest.Mask.Length);
					Emit(UsilInstructionType.FloatToHalf, half, Read(instruction[2], dest.Mask.Length));
					Emit(UsilInstructionType.HalfToFloat, dest, Copy(half));
					NeedsShaderModel5 = true;
				}
				break;
			case SpirvOp.FNegate:
				{
					UsilOperand dest = DefineResult(instruction);
					UsilOperand source = Read(instruction[2], dest.Mask.Length);
					source.Negative = !source.Negative;
					EmitMove(dest, source);
				}
				break;
			case SpirvOp.SNegate:
				{
					UsilOperand dest = DefineResult(instruction);
					EmitInteger(UsilInstructionType.Multiply, false, dest, Read(instruction[2], dest.Mask.Length), IntImmediate(-1, dest.Mask.Length));
				}
				break;
			case SpirvOp.FAdd:
				Binary(instruction, UsilInstructionType.Add);
				break;
			case SpirvOp.FSub:
				Binary(instruction, UsilInstructionType.Subtract);
				break;
			case SpirvOp.FMul:
			case SpirvOp.VectorTimesScalar:
				Binary(instruction, UsilInstructionType.Multiply);
				break;
			case SpirvOp.FDiv:
				if (!TryConvertFragCoordReciprocal(instruction))
				{
					Binary(instruction, UsilInstructionType.Divide);
				}
				break;
			case SpirvOp.IAdd:
				IntegerBinary(instruction, UsilInstructionType.Add, IsUnsignedResult(instruction));
				break;
			case SpirvOp.ISub:
				IntegerBinary(instruction, UsilInstructionType.Subtract, IsUnsignedResult(instruction));
				break;
			case SpirvOp.IMul:
				IntegerBinary(instruction, UsilInstructionType.Multiply, IsUnsignedResult(instruction));
				break;
			case SpirvOp.UDiv:
				IntegerBinary(instruction, UsilInstructionType.Divide, true);
				break;
			case SpirvOp.SDiv:
				IntegerBinary(instruction, UsilInstructionType.Divide, false);
				break;
			case SpirvOp.UMod:
				IntegerBinary(instruction, UsilInstructionType.Remainder, true);
				break;
			case SpirvOp.SRem:
			case SpirvOp.SMod:
				ConvertSignedRemainder(instruction);
				break;
			case SpirvOp.FRem:
			case SpirvOp.FMod:
				ConvertFloatRemainder(instruction);
				break;
			case SpirvOp.MatrixTimesScalar:
			case SpirvOp.VectorTimesMatrix:
			case SpirvOp.MatrixTimesVector:
			case SpirvOp.MatrixTimesMatrix:
			case SpirvOp.Transpose:
				ConvertMatrixOperation(instruction);
				break;
			case SpirvOp.Dot:
				ConvertDot(instruction);
				break;
			case SpirvOp.Any:
			case SpirvOp.All:
				ConvertReduction(instruction);
				break;
			case SpirvOp.IsNan:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					Emit(UsilInstructionType.NotEqual, dest, Read(instruction[2], count), Read(instruction[2], count));
				}
				break;
			case SpirvOp.IsInf:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand source = Read(instruction[2], count);
					source.AbsoluteValue = true;
					Emit(UsilInstructionType.Equal, dest, source, FloatImmediate(float.PositiveInfinity, count));
				}
				break;
			case SpirvOp.LogicalEqual:
				IntegerBinary(instruction, UsilInstructionType.Equal, false);
				break;
			case SpirvOp.LogicalNotEqual:
				IntegerBinary(instruction, UsilInstructionType.NotEqual, false);
				break;
			case SpirvOp.LogicalOr:
			case SpirvOp.BitwiseOr:
				IntegerBinary(instruction, UsilInstructionType.Or, true);
				break;
			case SpirvOp.LogicalAnd:
			case SpirvOp.BitwiseAnd:
				IntegerBinary(instruction, UsilInstructionType.And, true);
				break;
			case SpirvOp.BitwiseXor:
				IntegerBinary(instruction, UsilInstructionType.Xor, true);
				break;
			case SpirvOp.LogicalNot:
			case SpirvOp.Not:
				{
					UsilOperand dest = DefineResult(instruction);
					EmitInteger(UsilInstructionType.Not, true, dest, Read(instruction[2], dest.Mask.Length));
				}
				break;
			case SpirvOp.Select:
				ConvertSelect(instruction);
				break;
			case SpirvOp.IEqual:
				IntegerBinary(instruction, UsilInstructionType.Equal, false);
				break;
			case SpirvOp.INotEqual:
				IntegerBinary(instruction, UsilInstructionType.NotEqual, false);
				break;
			case SpirvOp.UGreaterThan:
				IntegerBinary(instruction, UsilInstructionType.GreaterThan, true);
				break;
			case SpirvOp.SGreaterThan:
				IntegerBinary(instruction, UsilInstructionType.GreaterThan, false);
				break;
			case SpirvOp.UGreaterThanEqual:
				IntegerBinary(instruction, UsilInstructionType.GreaterThanOrEqual, true);
				break;
			case SpirvOp.SGreaterThanEqual:
				IntegerBinary(instruction, UsilInstructionType.GreaterThanOrEqual, false);
				break;
			case SpirvOp.ULessThan:
				IntegerBinary(instruction, UsilInstructionType.LessThan, true);
				break;
			case SpirvOp.SLessThan:
				IntegerBinary(instruction, UsilInstructionType.LessThan, false);
				break;
			case SpirvOp.ULessThanEqual:
				IntegerBinary(instruction, UsilInstructionType.LessThanOrEqual, true);
				break;
			case SpirvOp.SLessThanEqual:
				IntegerBinary(instruction, UsilInstructionType.LessThanOrEqual, false);
				break;
			case SpirvOp.FOrdEqual:
			case SpirvOp.FUnordEqual:
				Binary(instruction, UsilInstructionType.Equal);
				break;
			case SpirvOp.FOrdNotEqual:
			case SpirvOp.FUnordNotEqual:
				Binary(instruction, UsilInstructionType.NotEqual);
				break;
			case SpirvOp.FOrdLessThan:
			case SpirvOp.FUnordLessThan:
				Binary(instruction, UsilInstructionType.LessThan);
				break;
			case SpirvOp.FOrdGreaterThan:
			case SpirvOp.FUnordGreaterThan:
				Binary(instruction, UsilInstructionType.GreaterThan);
				break;
			case SpirvOp.FOrdLessThanEqual:
			case SpirvOp.FUnordLessThanEqual:
				Binary(instruction, UsilInstructionType.LessThanOrEqual);
				break;
			case SpirvOp.FOrdGreaterThanEqual:
			case SpirvOp.FUnordGreaterThanEqual:
				Binary(instruction, UsilInstructionType.GreaterThanOrEqual);
				break;
			case SpirvOp.ShiftLeftLogical:
				ConvertShift(instruction, UsilInstructionType.ShiftLeft, IsUnsignedResult(instruction));
				break;
			case SpirvOp.ShiftRightLogical:
				ConvertShift(instruction, UsilInstructionType.ShiftRight, true);
				break;
			case SpirvOp.ShiftRightArithmetic:
				ConvertShift(instruction, UsilInstructionType.ShiftRight, false);
				break;
			case SpirvOp.BitFieldInsert:
				{
					// SPIR-V: base, insert, offset, count. USIL: width, offset, insert, base.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					EmitInteger(UsilInstructionType.BitFieldInsert, true, dest, Read(instruction[5], count), Read(instruction[4], count), Read(instruction[3], count), Read(instruction[2], count));
				}
				break;
			case SpirvOp.BitFieldUExtract:
			case SpirvOp.BitFieldSExtract:
				{
					// SPIR-V: base, offset, count. USIL: width, offset, value.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					bool unsigned = instruction.Op == SpirvOp.BitFieldUExtract;
					EmitInteger(unsigned ? UsilInstructionType.BitFieldExtractUnsigned : UsilInstructionType.BitFieldExtractSigned, unsigned, dest, Read(instruction[4], count), Read(instruction[3], count), Read(instruction[2], count));
				}
				break;
			case SpirvOp.BitReverse:
				Unary(instruction, UsilInstructionType.BitReverse);
				NeedsShaderModel5 = true;
				break;
			case SpirvOp.BitCount:
				Unary(instruction, UsilInstructionType.CountBits);
				NeedsShaderModel5 = true;
				break;
			case SpirvOp.DPdx:
			case SpirvOp.DPdxCoarse:
				Unary(instruction, UsilInstructionType.DerivativeRenderTargetX);
				break;
			case SpirvOp.DPdy:
			case SpirvOp.DPdyCoarse:
				Unary(instruction, UsilInstructionType.DerivativeRenderTargetY);
				break;
			case SpirvOp.DPdxFine:
				Unary(instruction, UsilInstructionType.DerivativeRenderTargetXFine);
				NeedsShaderModel5 = true;
				break;
			case SpirvOp.DPdyFine:
				Unary(instruction, UsilInstructionType.DerivativeRenderTargetYFine);
				NeedsShaderModel5 = true;
				break;
			case SpirvOp.Fwidth:
			case SpirvOp.FwidthCoarse:
			case SpirvOp.FwidthFine:
				ConvertFwidth(instruction);
				break;
			case SpirvOp.ExtInst:
				ConvertExtended(instruction);
				break;
			case SpirvOp.FunctionCall:
				InlineCall(instruction);
				break;
			case SpirvOp.VectorInsertDynamic:
				ConvertInsertDynamic(instruction);
				break;
			case SpirvOp.ImageTexelPointer:
				// Only atomic operations use texel pointers; they read the image and coordinates themselves.
				break;
			case >= SpirvOp.AtomicLoad and <= SpirvOp.AtomicXor:
				if (!TryConvertComputeAtomic(instruction) && !TryConvertAtomic(instruction))
				{
					Unsupported(instruction, "the atomic operation's target or type is not supported");
					if (instruction.Op != SpirvOp.AtomicStore)
					{
						values[instruction[1]] = CreateZero(GetResultType(instruction));
					}
				}
				break;
			case SpirvOp.DemoteToHelperInvocation:
				// Direct3D's discard lets the pixel go on as a helper for the derivatives of its neighbors, as demotion does.
				Emit(UsilInstructionType.Discard, null);
				break;
			case >= SpirvOp.GroupNonUniformElect and <= SpirvOp.GroupNonUniformQuadSwap:
				if (!TryConvertGroupNonUniform(instruction))
				{
					Unsupported(instruction, "HLSL has no wave function for this operation, scope or group operation");
					values[instruction[1]] = CreateZero(GetResultType(instruction));
				}
				break;
			default:
				Unsupported(instruction);
				if (SpirvOpInfo.HasResultType(instruction.Op) && SpirvOpInfo.HasResult(instruction.Op))
				{
					values[instruction[1]] = CreateZero(GetResultType(instruction));
				}
				break;
		}
	}

	private SpirvType GetPointeeType(AccessPath path)
	{
		SpirvType type = variables[path.Root].Type;
		foreach (PathIndex index in path.Indices)
		{
			type = type.Kind switch
			{
				SpirvTypeKind.Struct when index.IsConstant => module.GetType(type.Members[index.Constant]),
				SpirvTypeKind.Array or SpirvTypeKind.RuntimeArray or SpirvTypeKind.Matrix or SpirvTypeKind.Vector => module.GetType(type.ElementType),
				_ => throw new SpirvException("An access chain indexes a type that has no elements."),
			};
		}
		return type;
	}

	private bool IsUnsignedResult(SpirvInstruction instruction)
	{
		return GetKind(GetResultType(instruction)) == UsilValueKind.UInt;
	}

	private void Unary(SpirvInstruction instruction, UsilInstructionType type)
	{
		UsilOperand dest = DefineResult(instruction);
		Emit(type, dest, Read(instruction[2], dest.Mask.Length));
	}

	private void Binary(SpirvInstruction instruction, UsilInstructionType type)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		Emit(type, dest, Read(instruction[2], count), Read(instruction[3], count));
	}

	private void IntegerBinary(SpirvInstruction instruction, UsilInstructionType type, bool unsigned)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		EmitInteger(type, unsigned, dest, Read(instruction[2], count), Read(instruction[3], count));
	}

	private void ConvertShift(SpirvInstruction instruction, UsilInstructionType type, bool unsigned)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		EmitInteger(type, unsigned, dest, Read(instruction[2], count), Read(instruction[3], count));
	}

	private void ConvertBitcast(SpirvInstruction instruction)
	{
		SpirvType type = GetResultType(instruction);
		SpirvValue source = GetValue(instruction[2]);
		int count = GetComponentCount(type);
		if (source.Operand is null || count == 0 || count != source.Count || GetScalarType(type).Width != 32)
		{
			Unsupported(instruction, "only 32-bit scalars and vectors of the same size are supported");
			values[instruction[1]] = CreateZero(type);
			return;
		}
		values[instruction[1]] = new SpirvValue(Copy(source.Operand), GetKind(type));
	}

	private void ConvertShuffle(SpirvInstruction instruction)
	{
		uint id = instruction[1];
		SpirvType type = GetResultType(instruction);
		int count = instruction.OperandCount - 4;
		UsilOperand first = Read(instruction[2]);
		UsilOperand second = Read(instruction[3]);
		int firstCount = first.GetValueCount();
		int[] components = new int[count];
		for (int i = 0; i < count; i++)
		{
			uint component = instruction[4 + i];
			components[i] = component == uint.MaxValue ? 0 : (int)component;
		}

		if (GetShuffleSource(instruction) is { } single)
		{
			// Components past the first vector index the second one, which is the same vector when both operands are.
			UsilOperand source = single == instruction[2] ? first : second;
			int[] lanes = components.Select(c => c >= firstCount ? c - firstCount : c).ToArray();
			values[id] = new SpirvValue(Select(source, lanes), GetKind(type));
			return;
		}

		// A coalesced shuffle is a partial assignment of the variable one source was loaded from: only the other source's
		// components are written.
		UsilOperand dest = DefineResult(instruction);
		bool partial = coalesced.Contains(id);
		List<int> firstLanes = [];
		List<int> secondLanes = [];
		for (int i = 0; i < count; i++)
		{
			(components[i] < firstCount ? firstLanes : secondLanes).Add(i);
		}
		bool firstIsVariable = partial && aliasLoads.Contains(instruction[2]) && IsWholeVariableLoad(instruction[2], dest);
		bool secondIsVariable = partial && !firstIsVariable;
		if (!firstIsVariable && firstLanes.Count > 0)
		{
			EmitMove(RegisterOperand(dest.OperandType, dest.RegisterIndex, firstLanes.Select(i => dest.Mask[i]).ToArray()), Select(first, firstLanes.Select(i => components[i]).ToArray()));
		}
		if (!secondIsVariable && secondLanes.Count > 0)
		{
			EmitMove(RegisterOperand(dest.OperandType, dest.RegisterIndex, secondLanes.Select(i => dest.Mask[i]).ToArray()), Select(second, secondLanes.Select(i => components[i] - firstCount).ToArray()));
		}
	}

	/// <summary>
	/// Whether <paramref name="id"/> reads the whole register <paramref name="dest"/> refers to, lane for lane.
	/// </summary>
	private bool IsWholeVariableLoad(uint id, UsilOperand dest)
	{
		UsilOperand source = Read(id);
		return source.OperandType == dest.OperandType && source.RegisterIndex == dest.RegisterIndex && source.Mask.AsSpan().SequenceEqual(dest.Mask);
	}

	private void ConvertExtract(SpirvInstruction instruction)
	{
		uint id = instruction[1];
		SpirvValue value = GetValue(instruction[2]);
		for (int i = 3; i < instruction.OperandCount; i++)
		{
			if (value.RowMatrix)
			{
				value = Transpose(value);
			}
			int index = (int)instruction[i];
			if (value.Elements is { } elements)
			{
				if (index >= elements.Length)
				{
					throw new SpirvException($"Extract index {index} is out of range.");
				}
				value = elements[index];
			}
			else if (value.Operand is { } operand && i == instruction.OperandCount - 1 && index < operand.GetValueCount())
			{
				value = new SpirvValue(Select(operand, [index]), value.Kind);
			}
			else
			{
				throw new SpirvException("An extract index goes past the end of a value.");
			}
		}
		values[id] = value.Operand is null ? value : new SpirvValue(value.Operand, GetKind(GetResultType(instruction)));
	}

	private void ConvertConstruct(SpirvInstruction instruction)
	{
		uint id = instruction[1];
		SpirvType type = GetResultType(instruction);
		List<SpirvValue> parts = [];
		for (int i = 2; i < instruction.OperandCount; i++)
		{
			parts.Add(GetValue(instruction[i]));
		}
		if (type.Kind != SpirvTypeKind.Vector)
		{
			values[id] = new SpirvValue([.. parts]);
			return;
		}
		if (TryCombineParts(parts, aliasConstructs.Contains(id)) is { } combined)
		{
			values[id] = new SpirvValue(combined, GetKind(type));
			return;
		}
		if (parts.All(p => p.Operand is not null && p.Operand.IsImmediate))
		{
			List<uint> bits = [];
			foreach (SpirvValue part in parts)
			{
				bits.AddRange(GetImmediateBits(part.Operand!));
			}
			values[id] = Immediate([.. bits], GetKind(type));
			return;
		}
		UsilOperand dest = DefineRegister(id, type.Count, GetKind(type));
		int lane = 0;
		foreach (SpirvValue part in parts)
		{
			UsilOperand source = part.Operand ?? throw new SpirvException("A vector is built from a value that is not a scalar or vector.");
			int count = Math.Min(source.GetValueCount(), type.Count - lane);
			if (count <= 0)
			{
				break;
			}
			EmitMove(RegisterOperand(UsilOperandType.TempRegister, dest.RegisterIndex, Enumerable.Range(lane, count).ToArray()), Resize(source, count));
			lane += count;
		}
	}

	/// <summary>
	/// The single operand that reads all parts of a vector when they are components of one register that never changes, so
	/// that <c>float3(a.x, a.y, a.z)</c> reads <c>a.xyz</c>.
	/// </summary>
	/// <remarks>
	/// Inputs, constant buffers and the registers of SSA values qualify. The registers of variables only qualify when
	/// <paramref name="variableSafe"/>: the parts read a load that <see cref="FindAliasLoads"/> proved unchanged until the
	/// vector's last use; otherwise a later store could change them first.
	/// </remarks>
	private UsilOperand? TryCombineParts(List<SpirvValue> parts, bool variableSafe)
	{
		if (parts.Count == 0 || parts.Any(p => p.Operand is null))
		{
			return null;
		}
		UsilOperand first = parts[0].Operand!;
		bool immutable = first.OperandType switch
		{
			UsilOperandType.InputRegister => true,
			UsilOperandType.ConstantBuffer => first.ArrayRelative is null,
			UsilOperandType.TempRegister => variableSafe || !variableRegisters.Contains(first.RegisterIndex),
			UsilOperandType.OutputRegister => variableSafe,
			_ => false,
		};
		if (!immutable)
		{
			return null;
		}
		List<int> mask = [];
		foreach (SpirvValue part in parts)
		{
			UsilOperand operand = part.Operand!;
			if (operand.OperandType != first.OperandType || operand.RegisterIndex != first.RegisterIndex || operand.ArrayIndex != first.ArrayIndex
				|| operand.ArrayRelative is not null || operand.Negative || operand.AbsoluteValue)
			{
				return null;
			}
			mask.AddRange(operand.Mask);
		}
		if (mask.Count > 4)
		{
			return null;
		}
		UsilOperand result = Copy(first);
		result.Mask = [.. mask];
		return result;
	}

	private void ConvertInsert(SpirvInstruction instruction)
	{
		uint id = instruction[1];
		SpirvValue composite = GetValue(instruction[3]);
		SpirvValue inserted = GetValue(instruction[2]);
		int[] indices = instruction.GetOperands(4).ToArray().Select(i => (int)i).ToArray();
		values[id] = Insert(instruction, composite, inserted, indices, 0);
	}

	private SpirvValue Insert(SpirvInstruction instruction, SpirvValue composite, SpirvValue inserted, int[] indices, int position)
	{
		EnsureStack();
		if (composite.Elements is { } elements)
		{
			SpirvValue[] copy = [.. elements];
			copy[indices[position]] = position + 1 == indices.Length ? inserted : Insert(instruction, elements[indices[position]], inserted, indices, position + 1);
			return new SpirvValue(copy);
		}
		if (composite.Operand is null || inserted.Operand is null || position + 1 != indices.Length)
		{
			throw new SpirvException("An insert goes past the end of a value.");
		}
		int count = composite.Operand.GetValueCount();
		UsilOperand dest = position == 0
			? DefineRegister(instruction[1], count, composite.Kind)
			: NewTemporary(count);
		EmitMove(dest, Copy(composite.Operand));
		EmitMove(RegisterOperand(UsilOperandType.TempRegister, dest.RegisterIndex, [indices[position]]), Resize(inserted.Operand, 1));
		return new SpirvValue(Copy(dest), composite.Kind);
	}

	private void ConvertExtractDynamic(SpirvInstruction instruction)
	{
		if (module.TryGetConstantValue(instruction[3], out uint component))
		{
			UsilOperand source = Read(instruction[2]);
			values[instruction[1]] = new SpirvValue(Select(source, [(int)Math.Min(component, (uint)source.GetValueCount() - 1)]), GetKind(GetResultType(instruction)));
			return;
		}

		// v[i] with a dynamic i: pick the component with a chain of conditional moves.
		UsilOperand vector = Read(instruction[2]);
		UsilOperand dest = DefineResult(instruction);
		EmitMove(dest, Select(vector, [0]));
		for (int lane = 1; lane < vector.GetValueCount(); lane++)
		{
			UsilOperand condition = NewTemporary(1);
			EmitInteger(UsilInstructionType.Equal, false, condition, Read(instruction[3], 1), IntImmediate(lane));
			Emit(UsilInstructionType.MoveConditional, Copy(dest), Copy(condition), Select(vector, [lane]), Copy(dest));
		}
	}

	private void ConvertSelect(SpirvInstruction instruction)
	{
		SpirvValue whenTrue = GetValue(instruction[3]);
		if (whenTrue.Operand is null)
		{
			if (TrySelectComposite(instruction) is { } selected)
			{
				values[instruction[1]] = selected;
				return;
			}
			Unsupported(instruction, "selecting between composites is not supported");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		Emit(UsilInstructionType.MoveConditional, dest, Read(instruction[2], count), Read(instruction[3], count), Read(instruction[4], count));
	}

	private void ConvertDot(SpirvInstruction instruction)
	{
		int count = GetValue(instruction[2]).Count;
		UsilOperand dest = DefineResult(instruction);
		UsilInstructionType type = count switch
		{
			1 => UsilInstructionType.Multiply,
			2 => UsilInstructionType.DotProduct2,
			3 => UsilInstructionType.DotProduct3,
			_ => UsilInstructionType.DotProduct4,
		};
		Emit(type, dest, Read(instruction[2], Math.Min(count, 4)), Read(instruction[3], Math.Min(count, 4)));
	}

	private void ConvertReduction(SpirvInstruction instruction)
	{
		UsilOperand vector = Read(instruction[2]);
		UsilOperand dest = DefineResult(instruction);
		int count = vector.GetValueCount();
		UsilInstructionType type = instruction.Op == SpirvOp.Any ? UsilInstructionType.Or : UsilInstructionType.And;
		if (count == 1)
		{
			EmitMove(dest, vector);
			return;
		}
		EmitInteger(type, true, dest, Select(vector, [0]), Select(vector, [1]));
		for (int lane = 2; lane < count; lane++)
		{
			EmitInteger(type, true, Copy(dest), Copy(dest), Select(vector, [lane]));
		}
	}

	private void ConvertFwidth(SpirvInstruction instruction)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand x = NewTemporary(count);
		UsilOperand y = NewTemporary(count);
		Emit(UsilInstructionType.DerivativeRenderTargetX, x, Read(instruction[2], count));
		Emit(UsilInstructionType.DerivativeRenderTargetY, y, Read(instruction[2], count));
		UsilOperand absoluteX = Copy(x);
		absoluteX.AbsoluteValue = true;
		UsilOperand absoluteY = Copy(y);
		absoluteY.AbsoluteValue = true;
		Emit(UsilInstructionType.Add, dest, absoluteX, absoluteY);
	}

	private void ConvertSignedRemainder(SpirvInstruction instruction)
	{
		// a - (a / b) * b, which takes the sign of a; SMod then adds b when the signs of the remainder and b differ.
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand a = Read(instruction[2], count);
		UsilOperand b = Read(instruction[3], count);
		UsilOperand quotient = NewTemporary(count);
		EmitInteger(UsilInstructionType.Divide, false, quotient, a, b);
		UsilOperand product = NewTemporary(count);
		EmitInteger(UsilInstructionType.Multiply, false, product, Copy(quotient), Copy(b));
		if (instruction.Op == SpirvOp.SRem)
		{
			EmitInteger(UsilInstructionType.Subtract, false, dest, Copy(a), Copy(product));
			return;
		}
		UsilOperand remainder = NewTemporary(count);
		EmitInteger(UsilInstructionType.Subtract, false, remainder, Copy(a), Copy(product));
		UsilOperand signs = NewTemporary(count);
		EmitInteger(UsilInstructionType.Xor, true, signs, Copy(remainder), Copy(b));
		UsilOperand differ = NewTemporary(count);
		EmitInteger(UsilInstructionType.LessThan, false, differ, Copy(signs), IntImmediate(0, count));
		UsilOperand nonZero = NewTemporary(count);
		EmitInteger(UsilInstructionType.NotEqual, false, nonZero, Copy(remainder), IntImmediate(0, count));
		UsilOperand adjust = NewTemporary(count);
		EmitInteger(UsilInstructionType.And, true, adjust, Copy(differ), Copy(nonZero));
		EmitInteger(UsilInstructionType.And, true, Copy(adjust), Copy(adjust), Copy(b));
		EmitInteger(UsilInstructionType.Add, false, dest, Copy(remainder), Copy(adjust));
	}

	private void ConvertFloatRemainder(SpirvInstruction instruction)
	{
		// FRem: a - b * trunc(a / b); FMod: a - b * floor(a / b).
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand a = Read(instruction[2], count);
		UsilOperand b = Read(instruction[3], count);
		UsilOperand quotient = NewTemporary(count);
		Emit(UsilInstructionType.Divide, quotient, a, b);
		Emit(instruction.Op == SpirvOp.FRem ? UsilInstructionType.Truncate : UsilInstructionType.Floor, Copy(quotient), Copy(quotient));
		UsilOperand negated = Copy(quotient);
		negated.Negative = true;
		Emit(UsilInstructionType.MultiplyAdd, dest, negated, Copy(b), Copy(a));
	}

	/// <summary>
	/// Converts matrix arithmetic. A matrix is a list of column vectors, or of row vectors when it was loaded from a
	/// row-major uniform; each operation uses the form that needs no reshuffling, as FXC does: <c>v * M</c> is a dot product
	/// per column or a multiply-add chain over the rows, and <c>M * v</c> the other way round.
	/// </summary>
	private void ConvertMatrixOperation(SpirvInstruction instruction)
	{
		uint id = instruction[1];
		switch (instruction.Op)
		{
			case SpirvOp.MatrixTimesScalar:
				{
					SpirvValue matrix = GetMatrix(instruction[2]);
					SpirvValue[] vectors = matrix.Elements!;
					SpirvValue[] result = new SpirvValue[vectors.Length];
					for (int i = 0; i < vectors.Length; i++)
					{
						int count = vectors[i].Count;
						UsilOperand vector = NewTemporary(count);
						Emit(UsilInstructionType.Multiply, vector, Copy(vectors[i].Operand!), Read(instruction[3], count));
						result[i] = new SpirvValue(Copy(vector), UsilValueKind.Float);
					}
					values[id] = new SpirvValue(result, matrix.RowMatrix);
				}
				break;
			case SpirvOp.VectorTimesMatrix:
				{
					SpirvValue matrix = GetMatrix(instruction[3]);
					UsilOperand dest = DefineResult(instruction);
					UsilOperand vector = Read(instruction[2]);
					if (matrix.RowMatrix)
					{
						EmitWeightedSum(dest, matrix.Elements!, vector);
					}
					else
					{
						EmitDots(dest, matrix.Elements!, vector);
					}
				}
				break;
			case SpirvOp.MatrixTimesVector:
				{
					SpirvValue matrix = GetMatrix(instruction[2]);
					UsilOperand dest = DefineResult(instruction);
					EmitMatrixTimesVector(dest, matrix, Read(instruction[3]));
				}
				break;
			case SpirvOp.MatrixTimesMatrix:
				{
					SpirvValue left = GetMatrix(instruction[2]);
					SpirvValue[] right = Transpose(GetMatrix(instruction[3]), true).Elements!;
					int rows = left.RowMatrix ? left.Elements!.Length : left.Elements![0].Count;
					SpirvValue[] result = new SpirvValue[right.Length];
					for (int j = 0; j < right.Length; j++)
					{
						UsilOperand column = NewTemporary(rows);
						EmitMatrixTimesVector(column, left, Copy(right[j].Operand!));
						result[j] = new SpirvValue(Copy(column), UsilValueKind.Float);
					}
					values[id] = new SpirvValue(result);
				}
				break;
			case SpirvOp.Transpose:
				{
					SpirvValue matrix = GetMatrix(instruction[2]);
					values[id] = new SpirvValue(matrix.Elements!, !matrix.RowMatrix);
				}
				break;
		}
	}

	private SpirvValue GetMatrix(uint id)
	{
		SpirvValue value = GetValue(id);
		if (value.Elements is not { Length: > 0 } vectors || vectors.Any(c => c.Operand is null))
		{
			throw new SpirvException($"%{id} is not a matrix of vectors.");
		}
		return value;
	}

	/// <summary>
	/// The same matrix with its vectors in the other form: rows become columns and columns become rows.
	/// </summary>
	/// <param name="matrix">The matrix.</param>
	/// <param name="toColumns">When true, returns the matrix as columns, transposing only when it is in row form.</param>
	private SpirvValue Transpose(SpirvValue matrix, bool toColumns = true)
	{
		if (matrix.RowMatrix != toColumns)
		{
			return matrix;
		}
		SpirvValue[] vectors = matrix.Elements!;
		int size = vectors[0].Count;
		SpirvValue[] result = new SpirvValue[size];
		for (int i = 0; i < size; i++)
		{
			UsilOperand vector = NewTemporary(vectors.Length);
			for (int j = 0; j < vectors.Length; j++)
			{
				EmitMove(RegisterOperand(UsilOperandType.TempRegister, vector.RegisterIndex, [j]), Select(vectors[j].Operand!, [i]));
			}
			result[i] = new SpirvValue(Copy(vector), vectors[0].Kind);
		}
		return new SpirvValue(result, !matrix.RowMatrix);
	}

	/// <summary>
	/// M * v for a matrix in either form.
	/// </summary>
	private void EmitMatrixTimesVector(UsilOperand dest, SpirvValue matrix, UsilOperand vector)
	{
		if (matrix.RowMatrix)
		{
			EmitDots(dest, matrix.Elements!, vector);
		}
		else
		{
			EmitWeightedSum(dest, matrix.Elements!, vector);
		}
	}

	/// <summary>
	/// Component j of the result is dot(vector, vectors[j]).
	/// </summary>
	private void EmitDots(UsilOperand dest, SpirvValue[] vectors, UsilOperand vector)
	{
		for (int j = 0; j < vectors.Length && j < dest.Mask.Length; j++)
		{
			int size = vectors[j].Count;
			EmitDot(RegisterOperand(dest.OperandType, dest.RegisterIndex, [dest.Mask[j]]), Resize(vector, size), Copy(vectors[j].Operand!), size);
		}
	}

	/// <summary>
	/// The sum of vectors[j] * vector[j], as a multiply followed by multiply-adds.
	/// </summary>
	private void EmitWeightedSum(UsilOperand dest, SpirvValue[] vectors, UsilOperand vector)
	{
		int count = dest.Mask.Length;
		Emit(UsilInstructionType.Multiply, dest, Resize(vectors[0].Operand!, count), Resize(Select(vector, [0]), count));
		for (int j = 1; j < vectors.Length && j < vector.GetValueCount(); j++)
		{
			Emit(UsilInstructionType.MultiplyAdd, Copy(dest), Resize(vectors[j].Operand!, count), Resize(Select(vector, [j]), count), Copy(dest));
		}
	}

	private void EmitDot(UsilOperand dest, UsilOperand a, UsilOperand b, int count)
	{
		UsilInstructionType type = count switch
		{
			1 => UsilInstructionType.Multiply,
			2 => UsilInstructionType.DotProduct2,
			3 => UsilInstructionType.DotProduct3,
			_ => UsilInstructionType.DotProduct4,
		};
		Emit(type, dest, Resize(a, Math.Min(count, 4)), Resize(b, Math.Min(count, 4)));
	}
}
