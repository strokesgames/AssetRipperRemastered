using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The temporary that holds the fragment position in Vulkan's convention, or -1 when nothing reads its w other than as a
	/// reciprocal.
	/// </summary>
	private int fragCoordRegister = -1;

	/// <summary>
	/// The input register of the fragment position, or -1.
	/// </summary>
	private int fragCoordInput = -1;

	/// <summary>
	/// Gives the fragment position of a fragment program Vulkan's w, where something needs it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The w of Vulkan's <c>FragCoord</c> is 1/w of the clip-space position; the w of Direct3D's <c>SV_Position</c>, which the
	/// decompiled program reads instead, is w itself. HLSLcc writes <c>vec4(gl_FragCoord.xyz, 1.0 / gl_FragCoord.w)</c> to get
	/// Direct3D's value back, and Unity compiles DXC programs with <c>-fvk-use-dx-position-w</c>, which adds the same
	/// reciprocal. Read as <c>SV_Position.w</c>, both gave 1/w where the original program had w.
	/// </para>
	/// <para>
	/// That reciprocal becomes a read of <c>SV_Position.w</c> (see <see cref="TryConvertFragCoordReciprocal"/>). When the
	/// program reads w in any other way, a temporary at the start of the program holds the position with Vulkan's w, and the
	/// loads that read w read it (see <see cref="RedirectFragCoord"/>).
	/// </para>
	/// </remarks>
	private void EmitFragCoordConversion()
	{
		if (entryPoint.Model != SpirvExecutionModel.Fragment)
		{
			return;
		}
		foreach ((uint id, Variable variable) in variables)
		{
			if (variable.Kind != VariableKind.Input || variable.BuiltIn != SpirvBuiltIn.FragCoord)
			{
				continue;
			}
			fragCoordInput = variable.Register;
			if (ReadsComponentOtherThanReciprocal(id, 3))
			{
				fragCoordRegister = AllocateTemporary();
				UsilOperand input = RegisterOperand(UsilOperandType.InputRegister, fragCoordInput, Lanes(4));
				EmitMove(RegisterOperand(UsilOperandType.TempRegister, fragCoordRegister, [0, 1, 2]), Select(input, [0, 1, 2]));
				Emit(UsilInstructionType.Divide, RegisterOperand(UsilOperandType.TempRegister, fragCoordRegister, [3]), FloatImmediate(1.0f), Select(input, [3]));
			}
			return;
		}
	}

	/// <summary>
	/// The operand a load of the fragment position reads: the temporary in Vulkan's convention when there is one and the load
	/// reads w, the input otherwise.
	/// </summary>
	private UsilOperand RedirectFragCoord(UsilOperand location, Variable variable)
	{
		if (fragCoordRegister < 0 || variable.Kind != VariableKind.Input || variable.BuiltIn != SpirvBuiltIn.FragCoord
			|| location.OperandType != UsilOperandType.InputRegister || !location.Mask.Contains(3))
		{
			return location;
		}
		return RegisterOperand(UsilOperandType.TempRegister, fragCoordRegister, location.Mask);
	}

	/// <summary>
	/// Converts <c>1.0 / FragCoord.w</c> to a read of <c>SV_Position.w</c>, which is the same value without a rounding.
	/// </summary>
	private bool TryConvertFragCoordReciprocal(SpirvInstruction instruction)
	{
		if (fragCoordInput < 0 || !IsFloatOne(instruction[2]))
		{
			return false;
		}
		SpirvValue denominator = GetValue(instruction[3]);
		if (denominator.Operand is not { } operand || operand.Negative || operand.AbsoluteValue || operand.ArrayRelative is not null
			|| operand.Mask.Any(l => l != 3) || GetComponentCount(GetResultType(instruction)) != operand.Mask.Length)
		{
			return false;
		}
		bool readsW = fragCoordRegister >= 0
			? operand.OperandType == UsilOperandType.TempRegister && operand.RegisterIndex == fragCoordRegister
			: operand.OperandType == UsilOperandType.InputRegister && operand.RegisterIndex == fragCoordInput;
		if (!readsW)
		{
			return false;
		}
		values[instruction[1]] = new SpirvValue(RegisterOperand(UsilOperandType.InputRegister, fragCoordInput, operand.Mask), UsilValueKind.Float);
		return true;
	}

	private bool IsFloatOne(uint id)
	{
		return module.Definitions.TryGetValue(id, out SpirvInstruction? constant) && constant.Op == SpirvOp.Constant
			&& module.GetType(constant[0]).Kind == SpirvTypeKind.Float && constant[2] == unchecked((uint)BitConverter.SingleToInt32Bits(1.0f));
	}

	/// <summary>
	/// Whether any instruction may read component <paramref name="lane"/> of the input vector <paramref name="variable"/>
	/// other than to divide 1 by it.
	/// </summary>
	/// <remarks>
	/// Conservative: a use of a load that is not an extract or shuffle of other components counts as a read.
	/// </remarks>
	private bool ReadsComponentOtherThanReciprocal(uint variable, int lane)
	{
		List<SpirvInstruction> code = [.. module.Functions.Values.SelectMany(f => f.Blocks).SelectMany(b => b.Instructions)];
		HashSet<uint> loads = [];
		HashSet<uint> laneValues = [];
		foreach (SpirvInstruction instruction in code)
		{
			switch (instruction.Op)
			{
				case SpirvOp.Load when instruction[2] == variable:
					loads.Add(instruction[1]);
					break;
				case SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain when instruction[2] == variable:
					if (instruction.OperandCount != 4 || !module.TryGetConstantValue(instruction[3], out uint component))
					{
						return true;
					}
					if (component == (uint)lane)
					{
						foreach (SpirvInstruction load in code)
						{
							if (load.Op == SpirvOp.Load && load[2] == instruction[1])
							{
								laneValues.Add(load[1]);
							}
							else if (load.Op != SpirvOp.Load && UsesId(load, instruction[1]))
							{
								return true;
							}
						}
					}
					break;
				case SpirvOp.Load:
				case SpirvOp.AccessChain:
				case SpirvOp.InBoundsAccessChain:
					break;
				default:
					if (UsesId(instruction, variable))
					{
						return true;
					}
					break;
			}
		}
		foreach (SpirvInstruction instruction in code)
		{
			if (!UsesAny(instruction, loads))
			{
				continue;
			}
			switch (instruction.Op)
			{
				case SpirvOp.CompositeExtract when instruction.OperandCount == 4 && loads.Contains(instruction[2]):
					if (instruction[3] == (uint)lane)
					{
						laneValues.Add(instruction[1]);
					}
					break;
				case SpirvOp.VectorShuffle when instruction.OperandCount >= 4:
					{
						int firstCount = GetComponentCount(module.GetValueType(instruction[2]) ?? module.GetType(instruction[0]));
						for (int i = 4; i < instruction.OperandCount; i++)
						{
							uint selected = instruction[i];
							bool fromFirst = selected < (uint)firstCount;
							uint source = fromFirst ? instruction[2] : instruction[3];
							uint component = fromFirst ? selected : selected - (uint)firstCount;
							if (selected != uint.MaxValue && loads.Contains(source) && component == (uint)lane)
							{
								return true;
							}
						}
					}
					break;
				default:
					return true;
			}
		}
		foreach (SpirvInstruction instruction in code)
		{
			if (UsesAny(instruction, laneValues) && !(instruction.Op == SpirvOp.FDiv && IsFloatOne(instruction[2]) && laneValues.Contains(instruction[3]) && !laneValues.Contains(instruction[2])))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether an instruction has <paramref name="id"/> among its operands, not counting its result type and result.
	/// </summary>
	private static bool UsesId(SpirvInstruction instruction, uint id)
	{
		(int first, int end) = GetIdOperandRange(instruction);
		for (int i = first; i < end; i++)
		{
			if (instruction[i] == id)
			{
				return true;
			}
		}
		return false;
	}

	private static bool UsesAny(SpirvInstruction instruction, HashSet<uint> ids)
	{
		if (ids.Count == 0)
		{
			return false;
		}
		(int first, int end) = GetIdOperandRange(instruction);
		for (int i = first; i < end; i++)
		{
			if (ids.Contains(instruction[i]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The operands of an instruction that can be ids: after the result type and result, and before the literals of the
	/// instructions that end with literals (component indices, extended instruction numbers).
	/// </summary>
	/// <remarks>
	/// Operands of other instructions that are literals are counted too, which only makes the callers more careful.
	/// </remarks>
	private static (int First, int End) GetIdOperandRange(SpirvInstruction instruction)
	{
		int first = SpirvOpInfo.HasResultType(instruction.Op) && SpirvOpInfo.HasResult(instruction.Op) ? 2 : SpirvOpInfo.HasResult(instruction.Op) ? 1 : 0;
		int end = instruction.Op switch
		{
			SpirvOp.VectorShuffle => Math.Min(4, instruction.OperandCount),
			SpirvOp.CompositeExtract => Math.Min(3, instruction.OperandCount),
			SpirvOp.CompositeInsert => Math.Min(4, instruction.OperandCount),
			_ => instruction.OperandCount,
		};
		if (instruction.Op == SpirvOp.ExtInst && instruction.OperandCount > 4)
		{
			// The instruction set and the instruction number; the arguments follow.
			first = 4;
		}
		return (first, end);
	}
}
