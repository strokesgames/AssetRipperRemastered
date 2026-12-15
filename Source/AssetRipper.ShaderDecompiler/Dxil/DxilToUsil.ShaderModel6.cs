using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The conversion of the DXIL operations that become one HLSL function call: wave and quad operations, attribute
/// evaluation, sample indices and positions, barriers and atomic operations on unordered access views.
/// </summary>
/// <remarks>
/// <para>
/// Wave and quad operations only exist from Shader Model 6.0. A program that uses them records the Unity
/// <c>#pragma require</c> feature of each in <see cref="UShaderProgram.RequiredFeatures"/>, and its pass is compiled with
/// DXC, as the original was. Everything else here is Shader Model 5 HLSL that FXC compiles.
/// </para>
/// <para>
/// Rasterizer values that DXIL does not pack into input rows, such as SV_SampleIndex, get an input register of their own
/// after the packed ones, as FXC gives them, so that their reads are ordinary input register reads.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	private const string WaveBasic = "WaveBasic";
	private const string WaveVote = "WaveVote";
	private const string WaveBallot = "WaveBallot";
	private const string WaveMath = "WaveMath";
	private const string QuadShuffle = "QuadShuffle";

	/// <summary>
	/// The input registers given to unpacked rasterizer values, by semantic kind.
	/// </summary>
	private readonly Dictionary<DxilSemanticKind, int> unpackedInputs = [];

	/// <summary>
	/// Gives the unpacked rasterizer inputs of a pixel program a register after the packed ones.
	/// </summary>
	private void AssignUnpackedInputRegisters()
	{
		int next = Shader.Inputs.Where(i => i.Register >= 0).Select(i => i.Register + 1).DefaultIfEmpty(0).Max();
		for (int i = 0; i < Shader.Inputs.Count; i++)
		{
			UsilInputOutput input = Shader.Inputs[i];
			DxilSemanticKind? kind = input.SemanticName.ToUpperInvariant() switch
			{
				"SV_SAMPLEINDEX" => DxilSemanticKind.SampleIndex,
				"SV_PRIMITIVEID" => DxilSemanticKind.PrimitiveID,
				"SV_ISFRONTFACE" => DxilSemanticKind.IsFrontFace,
				"SV_INNERCOVERAGE" => DxilSemanticKind.InnerCoverage,
				_ => null,
			};
			if (input.Register >= 0 || kind is not { } semantic || unpackedInputs.ContainsKey(semantic))
			{
				continue;
			}
			unpackedInputs.Add(semantic, next);
			Shader.Inputs[i] = input with { Register = next, Mask = 1 };
			next++;
		}
	}

	/// <summary>
	/// Reads an unpacked rasterizer input from the register <see cref="AssignUnpackedInputRegisters"/> gave it.
	/// </summary>
	private bool TryReadUnpackedInput(LlvmInstruction instruction, DxilSemanticKind kind)
	{
		if (!unpackedInputs.TryGetValue(kind, out int register))
		{
			return false;
		}
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.InputRegister;
		operand.RegisterIndex = register;
		operand.Mask = [0];
		slots[instruction] = new DxilOperandSlot(operand);
		return true;
	}

	/// <summary>
	/// Converts the operations of this file; returns false for any other operation.
	/// </summary>
	private bool TryConvertShaderModel6Operation(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		switch (opcode)
		{
			case DxilOpCode.WaveIsFirstLane:
				Call(instruction, new UsilIntrinsic("WaveIsFirstLane", UsilValueKind.Bool), WaveBasic);
				return true;
			case DxilOpCode.WaveGetLaneIndex:
				Call(instruction, new UsilIntrinsic("WaveGetLaneIndex", UsilValueKind.UInt), WaveBasic);
				return true;
			case DxilOpCode.WaveGetLaneCount:
				Call(instruction, new UsilIntrinsic("WaveGetLaneCount", UsilValueKind.UInt), WaveBasic);
				return true;
			case DxilOpCode.WaveAnyTrue:
				Call(instruction, new UsilIntrinsic("WaveActiveAnyTrue", UsilValueKind.Bool, UsilValueKind.Bool), WaveVote, Read(arguments[1]));
				return true;
			case DxilOpCode.WaveAllTrue:
				Call(instruction, new UsilIntrinsic("WaveActiveAllTrue", UsilValueKind.Bool, UsilValueKind.Bool), WaveVote, Read(arguments[1]));
				return true;
			case DxilOpCode.WaveActiveAllEqual:
				Call(instruction, new UsilIntrinsic("WaveActiveAllEqual", UsilValueKind.Bool, ValueKind(arguments[1], false)), WaveVote, Read(arguments[1]));
				return true;
			case DxilOpCode.WaveActiveBallot:
				Ballot(instruction, arguments[1]);
				return true;
			case DxilOpCode.WaveReadLaneAt:
				{
					UsilValueKind kind = ValueKind(arguments[1], false);
					Call(instruction, new UsilIntrinsic("WaveReadLaneAt", kind, kind, UsilValueKind.UInt), WaveBasic, Read(arguments[1]), Read(arguments[2]));
				}
				return true;
			case DxilOpCode.WaveReadLaneFirst:
				{
					UsilValueKind kind = ValueKind(arguments[1], false);
					Call(instruction, new UsilIntrinsic("WaveReadLaneFirst", kind, kind), WaveBasic, Read(arguments[1]));
				}
				return true;
			case DxilOpCode.WaveActiveOp:
			case DxilOpCode.WavePrefixOp:
				return WaveArithmetic(instruction, opcode, arguments);
			case DxilOpCode.WaveActiveBit:
				{
					string? name = TryGetInteger(arguments[2], out long operation) ? operation switch
					{
						0 => "WaveActiveBitAnd",
						1 => "WaveActiveBitOr",
						2 => "WaveActiveBitXor",
						_ => null,
					} : null;
					if (name is null)
					{
						return false;
					}
					Call(instruction, new UsilIntrinsic(name, UsilValueKind.UInt, UsilValueKind.UInt), WaveMath, Read(arguments[1]));
				}
				return true;
			case DxilOpCode.WaveAllBitCount:
				Call(instruction, new UsilIntrinsic("WaveActiveCountBits", UsilValueKind.UInt, UsilValueKind.Bool), WaveBallot, Read(arguments[1]));
				return true;
			case DxilOpCode.WavePrefixBitCount:
				Call(instruction, new UsilIntrinsic("WavePrefixCountBits", UsilValueKind.UInt, UsilValueKind.Bool), WaveBallot, Read(arguments[1]));
				return true;
			case DxilOpCode.QuadReadLaneAt:
				{
					UsilValueKind kind = ValueKind(arguments[1], false);
					Call(instruction, new UsilIntrinsic("QuadReadLaneAt", kind, kind, UsilValueKind.UInt), QuadShuffle, Read(arguments[1]), Read(arguments[2]));
				}
				return true;
			case DxilOpCode.QuadOp:
				{
					string? name = TryGetInteger(arguments[2], out long operation) ? operation switch
					{
						0 => "QuadReadAcrossX",
						1 => "QuadReadAcrossY",
						2 => "QuadReadAcrossDiagonal",
						_ => null,
					} : null;
					if (name is null)
					{
						return false;
					}
					UsilValueKind kind = ValueKind(arguments[1], false);
					Call(instruction, new UsilIntrinsic(name, kind, kind), QuadShuffle, Read(arguments[1]));
				}
				return true;
			case DxilOpCode.EvalSnapped:
			case DxilOpCode.EvalSampleIndex:
			case DxilOpCode.EvalCentroid:
				return Evaluate(instruction, opcode, arguments);
			case DxilOpCode.SampleIndex:
				return TryReadUnpackedInput(instruction, DxilSemanticKind.SampleIndex);
			case DxilOpCode.InnerCoverage:
				return TryReadUnpackedInput(instruction, DxilSemanticKind.InnerCoverage);
			case DxilOpCode.RenderTargetGetSampleCount:
				{
					UsilInstruction count = Define(instruction, UsilInstructionType.SampleCountInfo);
					count.IsIntUnsigned = true;
				}
				return true;
			case DxilOpCode.RenderTargetGetSamplePosition:
				SamplePosition(instruction, null, arguments[1]);
				return true;
			case DxilOpCode.Texture2DMSGetSamplePosition:
				if (GetHandle(arguments[1], DxilResourceClass.ShaderResource) is not { } texture)
				{
					return false;
				}
				SamplePosition(instruction, texture, arguments[2]);
				return true;
			case DxilOpCode.Barrier:
				return Barrier(arguments);
			case DxilOpCode.AtomicBinOp:
			case DxilOpCode.AtomicCompareExchange:
				return Atomic(instruction, opcode, arguments);
			default:
				return false;
		}
	}

	/// <summary>
	/// The type a value of <paramref name="value"/>'s LLVM type is read as: float, a bool mask as uint, and integers as int
	/// or uint by <paramref name="signed"/>.
	/// </summary>
	private static UsilValueKind ValueKind(LlvmValue value, bool signed)
	{
		if (value.Type.IsFloatingPoint)
		{
			return UsilValueKind.Float;
		}
		return signed && value.Type.Width > 1 ? UsilValueKind.Int : UsilValueKind.UInt;
	}

	/// <summary>
	/// Emits a call whose result, if it has one, defines <paramref name="instruction"/>'s value.
	/// </summary>
	private UsilInstruction Call(LlvmInstruction instruction, UsilIntrinsic intrinsic, string? feature, params UsilOperand[] sources)
	{
		intrinsic.RequiredFeature = feature;
		if (feature is not null)
		{
			Shader.RequiredFeatures.Add(feature);
		}
		UsilInstruction call;
		if (intrinsic.ResultKind is null)
		{
			call = new UsilInstruction();
			call.InstructionType = UsilInstructionType.Intrinsic;
			call.SrcOperands.AddRange(sources);
			output.Add(call);
		}
		else
		{
			call = Define(instruction, UsilInstructionType.Intrinsic, sources);
		}
		call.Intrinsic = intrinsic;
		return call;
	}

	private void Ballot(LlvmInstruction instruction, LlvmValue condition)
	{
		// waveActiveBallot returns %dx.types.fouri32: the four words of the mask, held in the components of one register.
		int[] mask = GetUsedComponents(instruction, 4);
		int register = AllocateRegister();
		UsilIntrinsic intrinsic = new("WaveActiveBallot", UsilValueKind.UInt, UsilValueKind.Bool);
		intrinsic.ResultComponents = 4;
		intrinsic.RequiredFeature = WaveBallot;
		Shader.RequiredFeatures.Add(WaveBallot);
		Emit(UsilInstructionType.Intrinsic, Temp(register, mask), Read(condition)).Intrinsic = intrinsic;
		slots[instruction] = new DxilVectorSlot(register);
	}

	private bool WaveArithmetic(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		// waveActiveOp(value, op, sop) and wavePrefixOp(value, op, sop): op 0 sum, 1 product, 2 min, 3 max; sop 0 signed.
		if (!TryGetInteger(arguments[2], out long operation) || !TryGetInteger(arguments[3], out long sign))
		{
			return false;
		}
		bool prefix = opcode == DxilOpCode.WavePrefixOp;
		string? name = (prefix, operation) switch
		{
			(false, 0) => "WaveActiveSum",
			(false, 1) => "WaveActiveProduct",
			(false, 2) => "WaveActiveMin",
			(false, 3) => "WaveActiveMax",
			(true, 0) => "WavePrefixSum",
			(true, 1) => "WavePrefixProduct",
			_ => null,
		};
		if (name is null)
		{
			return false;
		}
		UsilValueKind kind = ValueKind(arguments[1], sign == 0);
		Call(instruction, new UsilIntrinsic(name, kind, kind), WaveMath, Read(arguments[1]));
		return true;
	}

	private bool Evaluate(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		// evalSnapped(id, row, column, offset x, offset y), evalSampleIndex(id, row, column, sample), evalCentroid(id, row, column)
		if (!TryGetInteger(arguments[1], out long id) || info.Inputs.FirstOrDefault(e => e.Id == id) is not { StartRow: >= 0 } element
			|| !TryGetInteger(arguments[2], out long row) || !TryGetInteger(arguments[3], out long column))
		{
			return false;
		}
		UsilOperand attribute = new();
		attribute.OperandType = UsilOperandType.InputRegister;
		attribute.RegisterIndex = element.StartRow + (int)row;
		attribute.Mask = [Math.Max(element.StartColumn, 0) + (int)column];
		UsilInstruction call = opcode switch
		{
			DxilOpCode.EvalCentroid => Call(instruction, new UsilIntrinsic("EvaluateAttributeCentroid", UsilValueKind.Float, UsilValueKind.Float), null, attribute),
			DxilOpCode.EvalSampleIndex => Call(instruction, new UsilIntrinsic("EvaluateAttributeAtSample", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.UInt), null,
				attribute, Read(arguments[4])),
			_ => Call(instruction, new UsilIntrinsic("EvaluateAttributeSnapped", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Int), null,
				attribute, Compose(arguments.Slice(4, 2))),
		};
		call.Intrinsic!.ReadsInputAttribute = true;
		return true;
	}

	private void SamplePosition(LlvmInstruction instruction, DxilHandleSlot? texture, LlvmValue index)
	{
		// The result is %dx.types.SamplePos { float x, float y }.
		int[] mask = GetUsedComponents(instruction, 2);
		int register = AllocateRegister();
		UsilIntrinsic intrinsic;
		UsilInstruction call;
		if (texture is null)
		{
			intrinsic = new UsilIntrinsic("GetRenderTargetSamplePosition", UsilValueKind.Float, UsilValueKind.Int);
			call = Emit(UsilInstructionType.Intrinsic, Temp(register, mask), Read(index));
		}
		else
		{
			intrinsic = new UsilIntrinsic("GetSamplePosition", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Int);
			intrinsic.IsResourceMethod = true;
			call = Emit(UsilInstructionType.Intrinsic, Temp(register, mask), ResourceOperand(UsilOperandType.ResourceRegister, texture.Register, [0, 1, 2, 3]), Read(index));
		}
		intrinsic.ResultComponents = 2;
		call.Intrinsic = intrinsic;
		slots[instruction] = new DxilVectorSlot(register);
	}

	private bool Barrier(ReadOnlySpan<LlvmValue> arguments)
	{
		// barrier(mode): 1 sync the thread group, 2 fence UAVs globally, 4 fence UAVs in the group, 8 fence group shared memory.
		if (!TryGetInteger(arguments[1], out long mode))
		{
			return false;
		}
		bool groupShared = (mode & 8) != 0;
		bool views = (mode & 6) != 0;
		string name = (groupShared, views) switch
		{
			(true, true) => "AllMemoryBarrier",
			(false, true) => "DeviceMemoryBarrier",
			_ => "GroupMemoryBarrier",
		};
		if ((mode & 1) != 0)
		{
			name += "WithGroupSync";
		}
		UsilInstruction call = new();
		call.InstructionType = UsilInstructionType.Intrinsic;
		call.Intrinsic = new UsilIntrinsic(name, null);
		output.Add(call);
		return true;
	}

	private bool Atomic(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		// atomicBinOp(view, operation, offset 0, offset 1, offset 2, value);
		// atomicCompareExchange(view, offset 0, offset 1, offset 2, comparison, value). Both return the original value.
		if (GetHandle(arguments[1], DxilResourceClass.UnorderedAccess) is not { } view || IsWideInteger(instruction.Type))
		{
			return false;
		}
		bool exchange = opcode == DxilOpCode.AtomicCompareExchange;
		int offsets = exchange ? 2 : 3;
		long operation = 0;
		if (!exchange && !TryGetInteger(arguments[2], out operation))
		{
			return false;
		}
		(string? name, UsilValueKind kind) = exchange ? ("InterlockedCompareExchange", UsilValueKind.UInt) : operation switch
		{
			0 => ("InterlockedAdd", UsilValueKind.UInt),
			1 => ("InterlockedAnd", UsilValueKind.UInt),
			2 => ("InterlockedOr", UsilValueKind.UInt),
			3 => ("InterlockedXor", UsilValueKind.UInt),
			4 => ("InterlockedMin", UsilValueKind.Int),
			5 => ("InterlockedMax", UsilValueKind.Int),
			6 => ("InterlockedMin", UsilValueKind.UInt),
			7 => ("InterlockedMax", UsilValueKind.UInt),
			8 => ("InterlockedExchange", UsilValueKind.UInt),
			_ => (null, UsilValueKind.UInt),
		};
		if (name is null)
		{
			return false;
		}
		DxilResourceKind resourceKind = view.Resource?.Kind ?? DxilResourceKind.TypedBuffer;
		int addressCount = resourceKind switch
		{
			DxilResourceKind.RawBuffer or DxilResourceKind.TypedBuffer or DxilResourceKind.Texture1D => 1,
			DxilResourceKind.StructuredBuffer or DxilResourceKind.Texture1DArray or DxilResourceKind.Texture2D => 2,
			_ => 3,
		};
		bool used = users.ContainsKey(instruction);
		// InterlockedExchange and InterlockedCompareExchange always return the original value; the other functions only
		// when it is used. A compare and exchange whose result is unused is a compare and store.
		if (exchange && !used)
		{
			name = "InterlockedCompareStore";
		}
		bool hasResult = used || name == "InterlockedExchange";
		List<UsilValueKind> kinds = [kind];
		List<UsilOperand> sources =
		[
			ResourceOperand(UsilOperandType.UavRegister, view.Register, [0]),
			Compose(arguments.Slice(offsets, addressCount)),
		];
		if (exchange)
		{
			kinds.Add(kind);
			sources.Add(Read(arguments[5]));
			sources.Add(Read(arguments[6]));
		}
		else
		{
			sources.Add(Read(arguments[6]));
		}
		UsilIntrinsic intrinsic = new(name, hasResult ? kind : null, [.. kinds]);
		UsilInstruction atomic;
		if (hasResult)
		{
			atomic = Define(instruction, UsilInstructionType.UavAtomic, [.. sources]);
		}
		else
		{
			atomic = new UsilInstruction();
			atomic.InstructionType = UsilInstructionType.UavAtomic;
			atomic.SrcOperands.AddRange(sources);
			output.Add(atomic);
		}
		atomic.Intrinsic = intrinsic;
		MakeScalarView(view.Register);
		return true;
	}

	/// <summary>
	/// Declares a typed view that atomic operations use with a scalar element, as HLSL requires of their destinations.
	/// </summary>
	private void MakeScalarView(int register)
	{
		if (!Shader.Uavs.TryGetValue(register, out UsilResource? resource) || resource.Type is UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer)
		{
			return;
		}
		Shader.Uavs[register] = resource with { ElementType = resource.ElementKind == UsilValueKind.Int ? "int" : "uint" };
	}
}
