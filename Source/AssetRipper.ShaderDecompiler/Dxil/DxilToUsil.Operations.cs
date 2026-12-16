using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The conversion of <c>dx.op</c> calls.
/// </summary>
internal sealed partial class DxilToUsil
{
	private const string OperationPrefix = "dx.op.";

	private void ConvertCall(LlvmInstruction instruction)
	{
		LlvmFunction? callee = instruction.Callee;
		ReadOnlySpan<LlvmValue> arguments = instruction.Arguments;
		if (callee is null || !callee.Name.StartsWith(OperationPrefix, StringComparison.Ordinal) || arguments.Length == 0 || !TryGetInteger(arguments[0], out long number))
		{
			Unsupported(instruction, $"call to {callee?.Name ?? "an unknown function"}");
			return;
		}
		DxilOpCode opcode = (DxilOpCode)number;
		if (opcode is not (DxilOpCode.CreateHandle or DxilOpCode.CreateHandleFromBinding or DxilOpCode.AnnotateHandle)
			&& TryConvertWithDynamicHandle(instruction, opcode, arguments))
		{
			return;
		}
		switch (opcode)
		{
			case DxilOpCode.LoadInput:
				LoadInput(instruction, arguments);
				break;
			case DxilOpCode.StoreOutput:
				StoreOutput(instruction, arguments);
				break;
			case DxilOpCode.FAbs:
				{
					UsilOperand source = Read(arguments[1]);
					source.AbsoluteValue = true;
					Define(instruction, UsilInstructionType.Move, source);
				}
				break;
			case DxilOpCode.Saturate:
				Define(instruction, UsilInstructionType.Move, Read(arguments[1])).Saturate = true;
				break;
			case DxilOpCode.IsNaN:
				Define(instruction, UsilInstructionType.NotEqual, Read(arguments[1]), Read(arguments[1]));
				break;
			case DxilOpCode.IsInf:
			case DxilOpCode.IsFinite:
				{
					UsilOperand magnitude = Read(arguments[1]);
					magnitude.AbsoluteValue = true;
					Define(instruction, opcode == DxilOpCode.IsInf ? UsilInstructionType.Equal : UsilInstructionType.LessThan, magnitude, new UsilOperand(float.PositiveInfinity));
				}
				break;
			case DxilOpCode.Cos:
				Unary(instruction, arguments, UsilInstructionType.Cosine);
				break;
			case DxilOpCode.Sin:
				Unary(instruction, arguments, UsilInstructionType.Sine);
				break;
			case DxilOpCode.Tan:
				{
					UsilOperand sine = AllocateLane();
					Emit(UsilInstructionType.Sine, sine, Read(arguments[1]));
					UsilOperand cosine = AllocateLane();
					Emit(UsilInstructionType.Cosine, cosine, Read(arguments[1]));
					Define(instruction, UsilInstructionType.Divide, new UsilOperand(sine), new UsilOperand(cosine));
				}
				break;
			case DxilOpCode.Atan:
			case DxilOpCode.Asin:
			case DxilOpCode.Acos:
			case DxilOpCode.Hcos:
			case DxilOpCode.Hsin:
			case DxilOpCode.Htan:
				Expand(instruction, opcode, arguments[1]);
				break;
			case DxilOpCode.Exp:
				Unary(instruction, arguments, UsilInstructionType.Exponent2);
				break;
			case DxilOpCode.Frc:
				Unary(instruction, arguments, UsilInstructionType.Fractional);
				break;
			case DxilOpCode.Log:
				Unary(instruction, arguments, UsilInstructionType.Logarithm2);
				break;
			case DxilOpCode.Sqrt:
				Unary(instruction, arguments, UsilInstructionType.SquareRoot);
				break;
			case DxilOpCode.Rsqrt:
				Unary(instruction, arguments, UsilInstructionType.SquareRootReciprocal);
				break;
			case DxilOpCode.RoundNearestEven:
				Unary(instruction, arguments, UsilInstructionType.Round);
				break;
			case DxilOpCode.RoundNegativeInfinity:
				Unary(instruction, arguments, UsilInstructionType.Floor);
				break;
			case DxilOpCode.RoundPositiveInfinity:
				Unary(instruction, arguments, UsilInstructionType.Ceiling);
				break;
			case DxilOpCode.RoundZero:
				Unary(instruction, arguments, UsilInstructionType.Truncate);
				break;
			case DxilOpCode.Bfrev:
				Unary(instruction, arguments, UsilInstructionType.BitReverse);
				break;
			case DxilOpCode.Countbits:
				Unary(instruction, arguments, UsilInstructionType.CountBits);
				break;
			case DxilOpCode.FirstbitLo:
				Unary(instruction, arguments, UsilInstructionType.FirstBitLow);
				break;
			case DxilOpCode.FirstbitHi:
				// DXIL counts from the most significant bit, HLSL's firstbithigh from the least significant one.
				Unary(instruction, arguments, UsilInstructionType.FirstBitHighFromMsb);
				break;
			case DxilOpCode.FirstbitSHi:
				Unary(instruction, arguments, UsilInstructionType.FirstBitHighSignedFromMsb);
				break;
			case DxilOpCode.FMax:
				Binary(instruction, arguments, UsilInstructionType.Maximum, false, false);
				break;
			case DxilOpCode.FMin:
				Binary(instruction, arguments, UsilInstructionType.Minimum, false, false);
				break;
			case DxilOpCode.IMax:
				Binary(instruction, arguments, UsilInstructionType.Maximum, true, false);
				break;
			case DxilOpCode.IMin:
				Binary(instruction, arguments, UsilInstructionType.Minimum, true, false);
				break;
			case DxilOpCode.UMax:
				Binary(instruction, arguments, UsilInstructionType.Maximum, true, true);
				break;
			case DxilOpCode.UMin:
				Binary(instruction, arguments, UsilInstructionType.Minimum, true, true);
				break;
			case DxilOpCode.UDiv:
				{
					int register = AllocateRegister();
					UsilInstruction quotient = Emit(UsilInstructionType.Divide, Temp(register, [0]), Read(arguments[1]), Read(arguments[2]));
					quotient.IsIntVariant = true;
					quotient.IsIntUnsigned = true;
					UsilInstruction remainder = Emit(UsilInstructionType.Remainder, Temp(register, [1]), Read(arguments[1]), Read(arguments[2]));
					remainder.IsIntVariant = true;
					remainder.IsIntUnsigned = true;
					slots[instruction] = new DxilVectorSlot(register);
				}
				break;
			case DxilOpCode.FMad:
				// HLSL's mad is FMad for DXC and mad for FXC; a * b + c would be a separate multiply and add for DXC.
				Call(instruction, new UsilIntrinsic("mad", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Float), null,
					Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
				break;
			case DxilOpCode.Fma:
				Define(instruction, UsilInstructionType.MultiplyAdd, Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
				break;
			case DxilOpCode.IMad:
			case DxilOpCode.UMad:
				{
					UsilInstruction multiplyAdd = Define(instruction, UsilInstructionType.MultiplyAdd, Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
					multiplyAdd.IsIntVariant = true;
					multiplyAdd.IsIntUnsigned = opcode == DxilOpCode.UMad;
				}
				break;
			case DxilOpCode.Ibfe:
				Define(instruction, UsilInstructionType.BitFieldExtractSigned, Read(arguments[1]), Read(arguments[2]), Read(arguments[3])).IsIntVariant = true;
				break;
			case DxilOpCode.Ubfe:
				Define(instruction, UsilInstructionType.BitFieldExtractUnsigned, Read(arguments[1]), Read(arguments[2]), Read(arguments[3])).IsIntVariant = true;
				break;
			case DxilOpCode.Bfi:
				Define(instruction, UsilInstructionType.BitFieldInsert, Read(arguments[1]), Read(arguments[2]), Read(arguments[3]), Read(arguments[4])).IsIntVariant = true;
				break;
			case DxilOpCode.Dot2:
				Dot(instruction, arguments, 2, UsilInstructionType.DotProduct2);
				break;
			case DxilOpCode.Dot3:
				Dot(instruction, arguments, 3, UsilInstructionType.DotProduct3);
				break;
			case DxilOpCode.Dot4:
				Dot(instruction, arguments, 4, UsilInstructionType.DotProduct4);
				break;
			case DxilOpCode.CreateHandle:
				CreateHandle(instruction, arguments);
				break;
			case DxilOpCode.CreateHandleFromBinding:
				CreateHandleFromBinding(instruction, arguments);
				break;
			case DxilOpCode.AnnotateHandle:
				if (slots.GetValueOrDefault(arguments[1]) is DxilHandleSlot or DxilDynamicHandleSlot)
				{
					slots[instruction] = slots[arguments[1]];
				}
				else
				{
					Unsupported(instruction, "annotateHandle of an unknown handle");
				}
				break;
			case DxilOpCode.CBufferLoadLegacy:
				ConstantBufferLoadLegacy(instruction, arguments);
				break;
			case DxilOpCode.CBufferLoad:
				ConstantBufferLoad(instruction, arguments);
				break;
			case DxilOpCode.Sample:
				Sample(instruction, arguments, UsilInstructionType.Sample, 0, true);
				break;
			case DxilOpCode.SampleBias:
				Sample(instruction, arguments, UsilInstructionType.SampleLODBias, 1, true);
				break;
			case DxilOpCode.SampleLevel:
				Sample(instruction, arguments, UsilInstructionType.SampleLOD, 1, true);
				break;
			case DxilOpCode.SampleGrad:
				Sample(instruction, arguments, UsilInstructionType.SampleDerivative, 2, false);
				break;
			case DxilOpCode.SampleCmp:
				Sample(instruction, arguments, UsilInstructionType.SampleComparison, 1, true);
				break;
			case DxilOpCode.SampleCmpLevelZero:
				Sample(instruction, arguments, UsilInstructionType.SampleComparisonLODZero, 1, true);
				break;
			case DxilOpCode.TextureGather:
			case DxilOpCode.TextureGatherCmp:
				Gather(instruction, arguments, opcode == DxilOpCode.TextureGatherCmp);
				break;
			case DxilOpCode.TextureLoad:
				TextureLoad(instruction, arguments);
				break;
			case DxilOpCode.BufferLoad:
			case DxilOpCode.RawBufferLoad:
				BufferLoad(instruction, arguments);
				break;
			case DxilOpCode.TextureStore:
			case DxilOpCode.BufferStore:
				TypedStore(instruction, arguments, opcode);
				break;
			case DxilOpCode.GetDimensions:
				GetDimensions(instruction, arguments);
				break;
			case DxilOpCode.CalculateLOD:
				CalculateLevelOfDetail(instruction, arguments);
				break;
			case DxilOpCode.Discard:
				Discard(arguments);
				break;
			case DxilOpCode.DerivCoarseX:
				Unary(instruction, arguments, UsilInstructionType.DerivativeRenderTargetX);
				break;
			case DxilOpCode.DerivCoarseY:
				Unary(instruction, arguments, UsilInstructionType.DerivativeRenderTargetY);
				break;
			case DxilOpCode.DerivFineX:
				Unary(instruction, arguments, UsilInstructionType.DerivativeRenderTargetXFine);
				break;
			case DxilOpCode.DerivFineY:
				Unary(instruction, arguments, UsilInstructionType.DerivativeRenderTargetYFine);
				break;
			case DxilOpCode.Coverage:
				slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.InputCoverageMask));
				break;
			case DxilOpCode.PrimitiveID:
				if (!TryReadUnpackedInput(instruction, DxilSemanticKind.PrimitiveID))
				{
					slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.InputPrimitiveID));
				}
				break;
			case DxilOpCode.BitcastI16toF16:
			case DxilOpCode.BitcastF16toI16:
			case DxilOpCode.BitcastI32toF32:
			case DxilOpCode.BitcastF32toI32:
				Define(instruction, UsilInstructionType.Move, Read(arguments[1]));
				break;
			case DxilOpCode.LegacyF32ToF16:
				Unary(instruction, arguments, UsilInstructionType.FloatToHalf);
				break;
			case DxilOpCode.LegacyF16ToF32:
				Unary(instruction, arguments, UsilInstructionType.HalfToFloat);
				break;
			default:
				if (!TryConvertStageOperation(instruction, opcode, arguments) && !TryConvertShaderModel6Operation(instruction, opcode, arguments))
				{
					Unsupported(instruction, opcode.ToString());
				}
				break;
		}
	}

	private void Unary(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, UsilInstructionType type)
	{
		Define(instruction, type, Read(arguments[1]));
	}

	private void Binary(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, UsilInstructionType type, bool isInt, bool isUnsigned)
	{
		UsilInstruction result = Define(instruction, type, Read(arguments[1]), Read(arguments[2]));
		result.IsIntVariant = isInt;
		result.IsIntUnsigned = isUnsigned;
	}

	private static UsilOperand Special(UsilOperandType type)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.Mask = [0];
		operand.ValueKind = UsilValueKind.UInt;
		return operand;
	}

	private void LoadInput(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// loadInput(id, row, column, vertex)
		if (!TryGetInteger(arguments[1], out long id) || info.Inputs.FirstOrDefault(e => e.Id == id) is not { } element)
		{
			Unsupported(instruction, "loadInput of an unknown element");
			return;
		}
		if (!TryGetInteger(arguments[2], out long row) || !TryGetInteger(arguments[3], out long column))
		{
			Unsupported(instruction, "loadInput with a dynamic index");
			return;
		}
		if (element.StartRow < 0)
		{
			if (TryReadUnpackedInput(instruction, element.SemanticKind))
			{
				return;
			}
			switch (element.SemanticKind)
			{
				case DxilSemanticKind.PrimitiveID:
					slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.InputPrimitiveID));
					return;
				case DxilSemanticKind.Coverage:
					slots[instruction] = new DxilOperandSlot(Special(UsilOperandType.InputCoverageMask));
					return;
				default:
					Unsupported(instruction, $"loadInput of the unpacked {element.SemanticName}");
					return;
			}
		}
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.InputRegister;
		operand.RegisterIndex = element.StartRow + (int)row;
		operand.Mask = [Math.Max(element.StartColumn, 0) + (int)column];
		if (ReadsControlPoints && arguments.Length > 4)
		{
			SetControlPoint(operand, UsilOperandType.InputControlPointRegister, arguments[4]);
		}
		slots[instruction] = new DxilOperandSlot(operand);
	}

	private void StoreOutput(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// storeOutput(id, row, column, value)
		if (!TryGetInteger(arguments[1], out long id) || info.Outputs.FirstOrDefault(e => e.Id == id) is not { } element)
		{
			Unsupported(instruction, "storeOutput of an unknown element");
			return;
		}
		if (!TryGetInteger(arguments[2], out long row) || !TryGetInteger(arguments[3], out long column))
		{
			Unsupported(instruction, "storeOutput with a dynamic index");
			return;
		}
		UsilOperand destination = new();
		destination.Mask = [0];
		if (element.StartRow >= 0)
		{
			destination.OperandType = UsilOperandType.OutputRegister;
			destination.RegisterIndex = element.StartRow + (int)row;
			destination.Mask = [Math.Max(element.StartColumn, 0) + (int)column];
		}
		else
		{
			UsilOperandType? special = element.SemanticKind switch
			{
				DxilSemanticKind.Depth => UsilOperandType.OutputDepth,
				DxilSemanticKind.DepthGreaterEqual => UsilOperandType.OutputDepthGreaterEqual,
				DxilSemanticKind.DepthLessEqual => UsilOperandType.OutputDepthLessEqual,
				DxilSemanticKind.Coverage => UsilOperandType.OutputCoverageMask,
				DxilSemanticKind.StencilRef => UsilOperandType.StencilRef,
				_ => null,
			};
			if (special is null)
			{
				Unsupported(instruction, $"storeOutput to the unpacked {element.SemanticName}");
				return;
			}
			destination.OperandType = special.Value;
			if (special is UsilOperandType.OutputCoverageMask or UsilOperandType.StencilRef)
			{
				destination.ValueKind = UsilValueKind.UInt;
			}
		}
		Emit(UsilInstructionType.Move, destination, Read(arguments[4]));
	}

	private void Dot(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, int size, UsilInstructionType type)
	{
		UsilOperand left = Compose(arguments.Slice(1, size));
		UsilOperand right = Compose(arguments.Slice(1 + size, size));
		Define(instruction, type, left, right);
	}

	/// <summary>
	/// Builds one vector operand from scalar values: in place when they are components of the same register or constant
	/// buffer row, an immediate vector when they are constants, otherwise copied into the components of a new register.
	/// </summary>
	private UsilOperand Compose(ReadOnlySpan<LlvmValue> values)
	{
		List<UsilOperand> parts = [];
		foreach (LlvmValue value in values)
		{
			parts.Add(Read(value));
		}
		if (parts.Count == 1)
		{
			return parts[0];
		}
		if (parts.All(p => p.IsImmediate) && values[0].Type.IsFloatingPoint)
		{
			UsilOperand vector = new();
			vector.OperandType = UsilOperandType.ImmediateFloat;
			vector.ImmFloat = parts.Select(p => p.OperandType == UsilOperandType.ImmediateFloat ? p.ImmFloat[0] : BitConverter.Int32BitsToSingle(p.ImmInt[0])).ToArray();
			vector.Mask = Enumerable.Range(0, parts.Count).ToArray();
			return vector;
		}
		if (parts.All(p => p.IsImmediate))
		{
			UsilOperand vector = new();
			vector.OperandType = UsilOperandType.ImmediateInt;
			vector.ImmInt = parts.Select(p => p.OperandType == UsilOperandType.ImmediateInt ? p.ImmInt[0] : BitConverter.SingleToInt32Bits(p.ImmFloat[0])).ToArray();
			vector.Mask = Enumerable.Range(0, parts.Count).ToArray();
			vector.ValueKind = UsilValueKind.Int;
			return vector;
		}
		if (TryComposeInReservedRegister(parts) is { } reserved)
		{
			return reserved;
		}
		UsilOperand first = parts[0];
		bool sameRow = first.OperandType is UsilOperandType.TempRegister or UsilOperandType.InputRegister or UsilOperandType.ConstantBuffer
			&& parts.All(p => p.OperandType == first.OperandType && p.RegisterIndex == first.RegisterIndex && p.ArrayIndex == first.ArrayIndex
				&& p.ArrayRelative is null && first.ArrayRelative is null && !p.Negative && !p.AbsoluteValue && p.Mask.Length == 1);
		if (sameRow)
		{
			UsilOperand combined = new(first);
			combined.Mask = parts.Select(p => p.Mask[0]).ToArray();
			return combined;
		}
		int register = AllocateRegister();
		for (int i = 0; i < parts.Count; i++)
		{
			Emit(UsilInstructionType.Move, Temp(register, [i]), parts[i]);
		}
		return Temp(register, Enumerable.Range(0, parts.Count).ToArray());
	}

	/// <summary>
	/// Reads a vector whose computed parts were placed in one register by a lane hint, writing its constants into the
	/// components reserved for them.
	/// </summary>
	private UsilOperand? TryComposeInReservedRegister(List<UsilOperand> parts)
	{
		UsilOperand? computed = parts.FirstOrDefault(p => !p.IsImmediate);
		if (computed is null || computed.OperandType != UsilOperandType.TempRegister)
		{
			return null;
		}
		int register = computed.RegisterIndex;
		for (int i = 0; i < parts.Count; i++)
		{
			UsilOperand part = parts[i];
			bool fits = part.IsImmediate
				? constantLanes.Contains((register, i))
				: part.OperandType == UsilOperandType.TempRegister && part.RegisterIndex == register && part.Mask.Length == 1 && part.Mask[0] == i
					&& !part.Negative && !part.AbsoluteValue;
			if (!fits)
			{
				return null;
			}
		}
		for (int i = 0; i < parts.Count; i++)
		{
			if (parts[i].IsImmediate)
			{
				Emit(UsilInstructionType.Move, Temp(register, [i]), parts[i]);
			}
		}
		return Temp(register, Enumerable.Range(0, parts.Count).ToArray());
	}

	private void CreateHandle(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// createHandle(class, range id, index, non-uniform); the index is the register, not an offset into the range.
		if (!TryGetInteger(arguments[1], out long resourceClass) || !TryGetInteger(arguments[2], out long rangeId))
		{
			Unsupported(instruction, "createHandle with a dynamic range");
			return;
		}
		DxilResource? resource = info.FindResource((DxilResourceClass)resourceClass, rangeId);
		if (!TryGetInteger(arguments[3], out long index))
		{
			if (!TryCreateDynamicHandle(instruction, (DxilResourceClass)resourceClass, resource, resource?.LowerBound ?? 0, resource?.RangeSize ?? 0, arguments[3], IsNonUniform(arguments, 4)))
			{
				Unsupported(instruction, "createHandle with a dynamic index into an unbounded or unknown range");
			}
			return;
		}
		slots[instruction] = new DxilHandleSlot((DxilResourceClass)resourceClass, (int)index, resource);
	}

	private void CreateHandleFromBinding(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// createHandleFromBinding({lower bound, upper bound, space, class}, index, non-uniform)
		if (!TryReadBinding(arguments[1], out DxilResourceClass resourceClass, out long lowerBound, out _))
		{
			Unsupported(instruction, "createHandleFromBinding with a dynamic binding");
			return;
		}
		if (!TryGetInteger(arguments[2], out long index))
		{
			DxilResource? range = FindBoundResource(arguments[1]);
			if (!TryCreateDynamicHandle(instruction, resourceClass, range, (int)lowerBound, range?.RangeSize ?? 0, arguments[2], IsNonUniform(arguments, 3)))
			{
				Unsupported(instruction, "createHandleFromBinding with a dynamic index into an unbounded or unknown range");
			}
			return;
		}
		slots[instruction] = new DxilHandleSlot(resourceClass, (int)index, FindBoundResource(arguments[1]));
	}

	/// <summary>
	/// Reads the constant <c>%dx.types.ResBind</c> of a Shader Model 6.6 handle: lower bound, upper bound, space and class.
	/// </summary>
	private static bool TryReadBinding(LlvmValue value, out DxilResourceClass resourceClass, out long lowerBound, out long space)
	{
		resourceClass = default;
		lowerBound = 0;
		space = 0;
		if (value is not LlvmConstant { Kind: LlvmConstantKind.Aggregate } binding || binding.Elements.Length < 4
			|| !TryGetInteger(binding.Elements[0], out lowerBound) || !TryGetInteger(binding.Elements[2], out space)
			|| !TryGetInteger(binding.Elements[3], out long number))
		{
			return false;
		}
		resourceClass = (DxilResourceClass)number;
		return true;
	}

	private DxilResource? FindBoundResource(LlvmValue binding)
	{
		if (!TryReadBinding(binding, out DxilResourceClass resourceClass, out long lowerBound, out long space))
		{
			return null;
		}
		return info.Resources.FirstOrDefault(r => r.Class == resourceClass && r.Space == space && r.LowerBound == lowerBound);
	}

	private DxilHandleSlot? GetHandle(LlvmValue value, DxilResourceClass expected)
	{
		return slots.GetValueOrDefault(value) is DxilHandleSlot handle && handle.Class == expected ? handle : null;
	}

	private void ConstantBufferLoadLegacy(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// cbufferLoadLegacy(handle, row) returns the four 32-bit components of one 16-byte row.
		if (GetHandle(arguments[1], DxilResourceClass.ConstantBuffer) is not { } handle)
		{
			Unsupported(instruction, "cbufferLoadLegacy of an unknown buffer");
			return;
		}
		// A row is four 32-bit components, or two doubles of two words each.
		if (instruction.Type.Members.Count != 4 && !(instruction.Type.Members.Count == 2 && instruction.Type.Members.All(IsDouble)))
		{
			Unsupported(instruction, $"cbufferLoadLegacy returning {instruction.Type}");
			return;
		}
		UsilOperand row = new();
		row.OperandType = UsilOperandType.ConstantBuffer;
		row.RegisterIndex = handle.Register;
		SetIndex(row, arguments[2]);
		slots[instruction] = new DxilConstantBufferRowSlot(row);
	}

	private void ConstantBufferLoad(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// cbufferLoad(handle, byte offset, alignment) returns one scalar.
		if (GetHandle(arguments[1], DxilResourceClass.ConstantBuffer) is not { } handle || !TryGetInteger(arguments[2], out long offset)
			|| instruction.Type.Kind is LlvmTypeKind.Half or LlvmTypeKind.Double || (offset & 3) != 0)
		{
			Unsupported(instruction, "cbufferLoad with a dynamic or unaligned offset");
			return;
		}
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ConstantBuffer;
		operand.RegisterIndex = handle.Register;
		operand.ArrayIndex = (int)(offset / 16);
		operand.Mask = [(int)(offset % 16 / 4)];
		slots[instruction] = new DxilOperandSlot(operand);
	}

	/// <summary>
	/// Sets the row index of a constant buffer operand: constant, or a register plus a constant when the index is an addition.
	/// </summary>
	private void SetIndex(UsilOperand operand, LlvmValue index)
	{
		if (TryGetInteger(index, out long constant))
		{
			operand.ArrayIndex = (int)constant;
			return;
		}
		if (index is LlvmInstruction { Opcode: LlvmOpcode.Binary, SubOpcode: (int)LlvmBinaryOpcode.Add } add)
		{
			if (TryGetInteger(add.Operands[1], out long right))
			{
				operand.ArrayIndex = (int)right;
				operand.ArrayRelative = Read(add.Operands[0]);
				return;
			}
			if (TryGetInteger(add.Operands[0], out long left))
			{
				operand.ArrayIndex = (int)left;
				operand.ArrayRelative = Read(add.Operands[1]);
				return;
			}
		}
		operand.ArrayRelative = Read(index);
	}

	/// <summary>
	/// The texel components the program extracts from a struct-returning operation, as a destination mask.
	/// </summary>
	private int[] GetUsedComponents(LlvmInstruction instruction, int count)
	{
		SortedSet<int> used = [];
		foreach (LlvmInstruction user in users.GetValueOrDefault(instruction) ?? [])
		{
			if (user.Opcode == LlvmOpcode.ExtractValue && user.Indices.Length == 1 && user.Indices[0] < count)
			{
				used.Add((int)user.Indices[0]);
			}
		}
		return used.Count == 0 ? [0] : [.. used];
	}

	private bool UsesStatus(LlvmInstruction instruction)
	{
		return (users.GetValueOrDefault(instruction) ?? []).Any(u => u.Opcode == LlvmOpcode.ExtractValue && u.Indices.Length == 1 && u.Indices[0] == 4);
	}

	private UsilOperand ResourceOperand(UsilOperandType type, int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}

	private static int GetCoordinateCount(DxilResourceKind kind)
	{
		return kind switch
		{
			DxilResourceKind.Texture1D or DxilResourceKind.TypedBuffer => 1,
			DxilResourceKind.Texture1DArray or DxilResourceKind.Texture2D or DxilResourceKind.Texture2DMS => 2,
			DxilResourceKind.TextureCubeArray => 4,
			_ => 3,
		};
	}

	private static int GetOffsetCount(DxilResourceKind kind)
	{
		return kind switch
		{
			DxilResourceKind.Texture1D or DxilResourceKind.Texture1DArray => 1,
			DxilResourceKind.Texture3D or DxilResourceKind.TextureCube or DxilResourceKind.TextureCubeArray => 3,
			_ => 2,
		};
	}

	/// <summary>
	/// Reads constant texel offsets; returns false when an offset is not a constant.
	/// </summary>
	private static bool TryGetOffsets(ReadOnlySpan<LlvmValue> offsets, out int[]? result)
	{
		int[] values = new int[3];
		bool any = false;
		for (int i = 0; i < offsets.Length && i < 3; i++)
		{
			if (!TryGetInteger(offsets[i], out long value))
			{
				result = null;
				return false;
			}
			values[i] = (int)value;
			any |= value != 0;
		}
		result = any ? values : null;
		return true;
	}

	private void Sample(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, UsilInstructionType type, int extraCount, bool samplerType)
	{
		// sample*(texture, sampler, c0, c1, c2, c3, o0, o1, o2, extras..., clamp)
		DxilHandleSlot? texture = GetHandle(arguments[1], DxilResourceClass.ShaderResource);
		DxilHandleSlot? sampler = GetHandle(arguments[2], DxilResourceClass.Sampler);
		if (texture is null || sampler is null)
		{
			Unsupported(instruction, "sample with an unknown texture or sampler");
			return;
		}
		DxilResourceKind kind = texture.Resource?.Kind ?? DxilResourceKind.Texture2D;
		if (UsesStatus(instruction))
		{
			Unsupported(instruction, "CheckAccessFullyMapped status of a sample");
			return;
		}
		if (!TryGetOffsets(arguments.Slice(7, 3), out int[]? offsets))
		{
			Unsupported(instruction, "sample with a dynamic texel offset");
			return;
		}
		int clampIndex = type switch
		{
			UsilInstructionType.Sample => 10,
			UsilInstructionType.SampleLODBias or UsilInstructionType.SampleComparison => 11,
			UsilInstructionType.SampleDerivative => 16,
			_ => -1,
		};
		if (clampIndex >= 0 && clampIndex < arguments.Length && arguments[clampIndex] is not LlvmConstant { Kind: LlvmConstantKind.Undef })
		{
			Unsupported(instruction, "sample with a level of detail clamp");
			return;
		}

		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilInstruction sample = new();
		sample.InstructionType = type;
		sample.DestOperand = Temp(register, mask);
		sample.SrcOperands.Add(Compose(arguments.Slice(3, GetCoordinateCount(kind))));
		sample.SrcOperands.Add(ResourceOperand(UsilOperandType.ResourceRegister, texture.Register, [.. mask]));
		sample.SrcOperands.Add(ResourceOperand(UsilOperandType.SamplerRegister, sampler.Register, [0, 1, 2, 3]));
		if (type == UsilInstructionType.SampleDerivative)
		{
			int gradients = GetOffsetCount(kind);
			sample.SrcOperands.Add(Compose(arguments.Slice(10, gradients)));
			sample.SrcOperands.Add(Compose(arguments.Slice(13, gradients)));
		}
		else if (extraCount > 0)
		{
			sample.SrcOperands.Add(Read(arguments[10]));
		}
		if (samplerType)
		{
			sample.SrcOperands.Add(new UsilOperand(0));
		}
		sample.TexelOffset = offsets;
		output.Add(sample);
		slots[instruction] = new DxilVectorSlot(register);
	}

	private void Gather(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, bool comparison)
	{
		// textureGather(texture, sampler, c0, c1, c2, c3, o0, o1, channel[, compare])
		DxilHandleSlot? texture = GetHandle(arguments[1], DxilResourceClass.ShaderResource);
		DxilHandleSlot? sampler = GetHandle(arguments[2], DxilResourceClass.Sampler);
		if (texture is null || sampler is null || !TryGetInteger(arguments[9], out long channel) || UsesStatus(instruction))
		{
			Unsupported(instruction, "gather with an unknown texture, sampler or channel");
			return;
		}
		if (!TryGetOffsets(arguments.Slice(7, 2), out int[]? offsets))
		{
			Unsupported(instruction, "gather with a dynamic texel offset");
			return;
		}
		DxilResourceKind kind = texture.Resource?.Kind ?? DxilResourceKind.Texture2D;
		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilInstruction gather = new();
		gather.InstructionType = comparison ? UsilInstructionType.GatherComparison : UsilInstructionType.Gather;
		gather.DestOperand = Temp(register, mask);
		gather.SrcOperands.Add(Compose(arguments.Slice(3, GetCoordinateCount(kind))));
		gather.SrcOperands.Add(ResourceOperand(UsilOperandType.ResourceRegister, texture.Register, [.. mask]));
		gather.SrcOperands.Add(ResourceOperand(UsilOperandType.SamplerRegister, sampler.Register, [0, 1, 2, 3]));
		if (comparison)
		{
			gather.SrcOperands.Add(Read(arguments[10]));
		}
		gather.SrcOperands.Add(new UsilOperand((int)channel));
		gather.TexelOffset = offsets;
		output.Add(gather);
		slots[instruction] = new DxilVectorSlot(register);
	}

	private void TextureLoad(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// textureLoad(texture, mip level or sample index, c0, c1, c2, o0, o1, o2)
		if (GetHandle(arguments[1], DxilResourceClass.UnorderedAccess) is { } view && !UsesStatus(instruction))
		{
			LoadTypedView(instruction, view, arguments.Slice(3, 3));
			return;
		}
		DxilHandleSlot? texture = GetHandle(arguments[1], DxilResourceClass.ShaderResource);
		if (texture is null || UsesStatus(instruction))
		{
			Unsupported(instruction, "textureLoad of an unknown texture");
			return;
		}
		if (!TryGetOffsets(arguments.Slice(6, 3), out int[]? offsets))
		{
			Unsupported(instruction, "textureLoad with a dynamic texel offset");
			return;
		}
		DxilResourceKind kind = texture.Resource?.Kind ?? DxilResourceKind.Texture2D;
		bool multisampled = kind is DxilResourceKind.Texture2DMS or DxilResourceKind.Texture2DMSArray;
		int coordinates = kind switch
		{
			DxilResourceKind.Texture1D => 1,
			DxilResourceKind.Texture1DArray or DxilResourceKind.Texture2D or DxilResourceKind.Texture2DMS => 2,
			_ => 3,
		};
		List<LlvmValue> address = [.. arguments.Slice(3, coordinates)];
		if (!multisampled)
		{
			// DXBC's ld reads the mip level from the component after the coordinates.
			address.Add(arguments[2]);
		}
		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilInstruction load = new();
		load.InstructionType = multisampled ? UsilInstructionType.LoadResourceMultisampled : UsilInstructionType.LoadResource;
		load.DestOperand = Temp(register, mask);
		load.SrcOperands.Add(Compose([.. address]));
		load.SrcOperands.Add(ResourceOperand(UsilOperandType.ResourceRegister, texture.Register, [.. mask]));
		if (multisampled)
		{
			load.SrcOperands.Add(Read(arguments[2]));
		}
		load.TexelOffset = offsets;
		output.Add(load);
		slots[instruction] = new DxilVectorSlot(register);
	}

	private void BufferLoad(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// bufferLoad(buffer, index, offset); rawBufferLoad(buffer, index, offset, mask, alignment)
		if (GetHandle(arguments[1], DxilResourceClass.UnorderedAccess) is { Resource.Kind: DxilResourceKind.TypedBuffer } view && !UsesStatus(instruction))
		{
			LoadTypedView(instruction, view, arguments.Slice(2, 1));
			return;
		}
		// Raw and structured views are read like the buffers they view: RWByteAddressBuffer.Load4 and RWStructuredBuffer elements.
		DxilHandleSlot? buffer = GetHandle(arguments[1], DxilResourceClass.ShaderResource) ?? GetHandle(arguments[1], DxilResourceClass.UnorderedAccess);
		DxilResourceKind kind = buffer?.Resource?.Kind ?? DxilResourceKind.Invalid;
		if (buffer is null || UsesStatus(instruction) || kind is not (DxilResourceKind.TypedBuffer or DxilResourceKind.RawBuffer or DxilResourceKind.StructuredBuffer))
		{
			Unsupported(instruction, "buffer load from an unknown buffer");
			return;
		}
		UsilOperandType operandType = buffer.Class == DxilResourceClass.UnorderedAccess ? UsilOperandType.UavRegister : UsilOperandType.ResourceRegister;
		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilInstruction load = new();
		load.DestOperand = Temp(register, mask);
		switch (kind)
		{
			case DxilResourceKind.TypedBuffer:
				load.InstructionType = UsilInstructionType.LoadResource;
				load.SrcOperands.Add(Read(arguments[2]));
				load.SrcOperands.Add(ResourceOperand(UsilOperandType.ResourceRegister, buffer.Register, [.. mask]));
				break;
			case DxilResourceKind.RawBuffer:
				load.InstructionType = UsilInstructionType.LoadResourceRaw;
				load.SrcOperands.Add(Read(arguments[2]));
				load.SrcOperands.Add(ResourceOperand(operandType, buffer.Register, [.. mask]));
				break;
			default:
				load.InstructionType = UsilInstructionType.LoadResourceStructured;
				load.SrcOperands.Add(ReadElementIndex(load, arguments[2]));
				load.SrcOperands.Add(Read(arguments[3]));
				load.SrcOperands.Add(ResourceOperand(operandType, buffer.Register, [.. mask]));
				break;
		}
		output.Add(load);
		slots[instruction] = new DxilVectorSlot(register);
	}

	/// <summary>
	/// A load from a typed unordered access view, such as a read of an RWTexture2D, at the given coordinates.
	/// </summary>
	private void LoadTypedView(LlvmInstruction instruction, DxilHandleSlot view, ReadOnlySpan<LlvmValue> coordinates)
	{
		DxilResourceKind kind = view.Resource?.Kind ?? DxilResourceKind.Texture2D;
		int count = kind switch
		{
			DxilResourceKind.Texture1D or DxilResourceKind.TypedBuffer => 1,
			DxilResourceKind.Texture1DArray or DxilResourceKind.Texture2D => 2,
			_ => 3,
		};
		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilInstruction load = new();
		load.InstructionType = UsilInstructionType.LoadUavTyped;
		load.DestOperand = Temp(register, mask);
		load.SrcOperands.Add(Compose(coordinates[..Math.Min(count, coordinates.Length)]));
		load.SrcOperands.Add(ResourceOperand(UsilOperandType.UavRegister, view.Register, [.. mask]));
		output.Add(load);
		slots[instruction] = new DxilVectorSlot(register);
	}

	private void TypedStore(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, DxilOpCode opcode)
	{
		// textureStore(uav, c0, c1, c2, v0, v1, v2, v3, mask); bufferStore(uav, index, offset, v0, v1, v2, v3, mask)
		DxilHandleSlot? view = GetHandle(arguments[1], DxilResourceClass.UnorderedAccess);
		DxilResourceKind kind = view?.Resource?.Kind ?? DxilResourceKind.Invalid;
		if (view is not null && kind is DxilResourceKind.RawBuffer or DxilResourceKind.StructuredBuffer)
		{
			RawOrStructuredStore(instruction, arguments, view);
			return;
		}
		if (view is null)
		{
			Unsupported(instruction, "store to an unknown view");
			return;
		}
		int coordinates = opcode == DxilOpCode.BufferStore ? 1 : kind switch
		{
			DxilResourceKind.Texture1D => 1,
			DxilResourceKind.Texture1DArray or DxilResourceKind.Texture2D => 2,
			_ => 3,
		};
		int valueStart = opcode == DxilOpCode.BufferStore ? 4 : 5;
		UsilInstruction store = new();
		store.InstructionType = UsilInstructionType.StoreUavTyped;
		store.SrcOperands.Add(ResourceOperand(UsilOperandType.UavRegister, view.Register, [0, 1, 2, 3]));
		store.SrcOperands.Add(Compose(arguments.Slice(2, coordinates)));
		store.SrcOperands.Add(Compose(arguments.Slice(valueStart, 4)));
		output.Add(store);
	}

	private void GetDimensions(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// getDimensions(handle, mip level) returns { width, height, depth or elements, levels } as integers.
		DxilHandleSlot? handle = slots.GetValueOrDefault(arguments[1]) as DxilHandleSlot;
		if (handle is null || handle.Class is not (DxilResourceClass.ShaderResource or DxilResourceClass.UnorderedAccess))
		{
			Unsupported(instruction, "getDimensions of an unknown resource");
			return;
		}
		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilOperandType type = handle.Class == DxilResourceClass.UnorderedAccess ? UsilOperandType.UavRegister : UsilOperandType.ResourceRegister;
		UsilOperand mipLevel = arguments[2] is LlvmConstant { Kind: LlvmConstantKind.Undef } ? new UsilOperand(0) : Read(arguments[2]);
		Emit(UsilInstructionType.ResourceDimensionInfo, Temp(register, mask), ResourceOperand(type, handle.Register, [.. mask]), mipLevel, new UsilOperand(2));
		slots[instruction] = new DxilVectorSlot(register);
	}

	private void CalculateLevelOfDetail(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// calculateLOD(texture, sampler, c0, c1, c2, clamped)
		DxilHandleSlot? texture = GetHandle(arguments[1], DxilResourceClass.ShaderResource);
		DxilHandleSlot? sampler = GetHandle(arguments[2], DxilResourceClass.Sampler);
		if (texture is null || sampler is null || !TryGetInteger(arguments[6], out long clamped))
		{
			Unsupported(instruction, "calculateLOD with an unknown texture or sampler");
			return;
		}
		DxilResourceKind kind = texture.Resource?.Kind ?? DxilResourceKind.Texture2D;
		int component = clamped != 0 ? 0 : 1;
		int register = AllocateRegister();
		UsilInstruction level = new();
		level.InstructionType = UsilInstructionType.LevelOfDetail;
		level.DestOperand = Temp(register, [component]);
		level.SrcOperands.Add(Compose(arguments.Slice(3, Math.Min(GetOffsetCount(kind), 3))));
		level.SrcOperands.Add(ResourceOperand(UsilOperandType.ResourceRegister, texture.Register, [component]));
		level.SrcOperands.Add(ResourceOperand(UsilOperandType.SamplerRegister, sampler.Register, [0, 1, 2, 3]));
		output.Add(level);
		slots[instruction] = new DxilOperandSlot(Temp(register, [component]));
	}

	private void Discard(ReadOnlySpan<LlvmValue> arguments)
	{
		if (TryGetInteger(arguments[1], out long always) && always != 0)
		{
			AddControl(UsilInstructionType.Discard);
			return;
		}
		UsilInstruction test = new();
		test.InstructionType = UsilInstructionType.IfTrue;
		test.SrcOperands.Add(Read(arguments[1]));
		output.Add(test);
		AddControl(UsilInstructionType.Discard);
		AddControl(UsilInstructionType.EndIf);
	}
}
