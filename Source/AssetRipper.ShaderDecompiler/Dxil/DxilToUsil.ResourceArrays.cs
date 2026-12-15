using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Resource arrays indexed with a dynamic value, such as <c>textures[i].Sample(...)</c>.
/// </summary>
/// <remarks>
/// <para>
/// Shader Model 5.0 only indexes resource arrays with literals, which is why FXC unrolls such loops. An operation on an
/// element picked at run time is therefore written as a switch over the registers of the range, with the operation on each
/// register in its own case; the results all go to the components the first case writes. Every register of the range is
/// declared as its own resource already.
/// </para>
/// <para>
/// An index without NonUniformResourceIndex is the same for every lane of a wave, so all lanes take the same case. With
/// NonUniformResourceIndex, the lanes of one quad may take different cases, and an operation that computes derivatives of
/// its coordinates (Sample, SampleBias, SampleCmp, CalculateLevelOfDetail) would compute them in divergent control flow,
/// where they are undefined. Such an operation is computed for every register before the switch, where the quad still
/// runs together, and the switch only selects the result: the same values as the original, at the cost of one operation
/// per register.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	/// <summary>
	/// The most registers a dynamically indexed range may have.
	/// </summary>
	private const int MaxDynamicRange = 64;

	/// <summary>
	/// Records a handle whose register is picked at run time; returns false when its range is unknown or too large.
	/// </summary>
	/// <remarks>
	/// A dynamically indexed constant buffer array is reported as unsupported here, which counts as handled: a constant
	/// buffer row is read in place where it is used, so there is no register the cases of a switch could fill.
	/// </remarks>
	private bool TryCreateDynamicHandle(LlvmInstruction instruction, DxilResourceClass resourceClass, DxilResource? resource, int lowerBound, long count, LlvmValue index, bool nonUniform)
	{
		if (resourceClass == DxilResourceClass.ConstantBuffer)
		{
			Unsupported(instruction, "a dynamically indexed constant buffer array");
			return true;
		}
		if (resource is null || count is < 1 or > MaxDynamicRange)
		{
			return false;
		}
		slots[instruction] = new DxilDynamicHandleSlot(resourceClass, lowerBound, (int)count, resource, Read(index), nonUniform);
		return true;
	}

	/// <summary>
	/// Whether the non-uniform flag argument of a handle creation, at <paramref name="position"/>, is set.
	/// </summary>
	private static bool IsNonUniform(ReadOnlySpan<LlvmValue> arguments, int position)
	{
		return position < arguments.Length && TryGetInteger(arguments[position], out long flag) && flag != 0;
	}

	/// <summary>
	/// Whether an operation computes derivatives of its coordinates across the quad.
	/// </summary>
	private static bool UsesImplicitDerivatives(DxilOpCode opcode)
	{
		return opcode is DxilOpCode.Sample or DxilOpCode.SampleBias or DxilOpCode.SampleCmp or DxilOpCode.CalculateLOD;
	}

	/// <summary>
	/// Converts an operation on a dynamically indexed handle as a switch over the registers of its range; returns false when
	/// the operation has no such handle.
	/// </summary>
	private bool TryConvertWithDynamicHandle(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		int handleArgument = -1;
		for (int i = 1; i < arguments.Length; i++)
		{
			if (slots.GetValueOrDefault(arguments[i]) is DxilDynamicHandleSlot)
			{
				if (handleArgument >= 0)
				{
					Unsupported(instruction, "an operation on two dynamically indexed resources");
					return true;
				}
				handleArgument = i;
			}
		}
		if (handleArgument < 0)
		{
			return false;
		}
		LlvmValue handle = arguments[handleArgument];
		DxilDynamicHandleSlot dynamic = (DxilDynamicHandleSlot)slots[handle];
		int start = output.Count;
		bool beforeSwitch = dynamic.NonUniform && UsesImplicitDerivatives(opcode);
		List<DxilValueSlot?> computed = [];
		if (beforeSwitch)
		{
			for (int k = 0; k < dynamic.Count; k++)
			{
				computed.Add(ConvertForRegister(instruction, handle, dynamic, k));
			}
		}
		UsilInstruction header = new();
		header.InstructionType = UsilInstructionType.Switch;
		header.SrcOperands.Add(new UsilOperand(dynamic.Index));
		output.Add(header);
		DxilValueSlot? first = null;
		bool placed = true;
		for (int k = 0; k < dynamic.Count && placed; k++)
		{
			UsilInstruction label = new();
			label.InstructionType = UsilInstructionType.Case;
			label.SrcOperands.Add(new UsilOperand(dynamic.LowerBound + k));
			output.Add(label);
			DxilValueSlot? produced = beforeSwitch ? computed[k] : ConvertForRegister(instruction, handle, dynamic, k);
			if (k == 0)
			{
				first = produced;
			}
			else
			{
				placed = TryCopyResult(instruction, produced, first);
			}
			AddControl(UsilInstructionType.Break);
		}
		slots[handle] = dynamic;
		if (!placed)
		{
			// The cases cannot share one result, so nothing of the switch is kept and the operation is reported instead.
			output.RemoveRange(start, output.Count - start);
			slots.Remove(instruction);
			Unsupported(instruction, "an operation on a dynamically indexed resource whose result has no single place");
			return true;
		}
		AddControl(UsilInstructionType.EndSwitch);
		if (first is not null)
		{
			slots[instruction] = first;
		}
		return true;
	}

	/// <summary>
	/// Converts the operation for one register of the range of a dynamically indexed handle and returns where its result is.
	/// </summary>
	private DxilValueSlot? ConvertForRegister(LlvmInstruction instruction, LlvmValue handle, DxilDynamicHandleSlot dynamic, int offset)
	{
		slots[handle] = new DxilHandleSlot(dynamic.Class, dynamic.LowerBound + offset, dynamic.Resource);
		slots.Remove(instruction);
		ConvertCall(instruction);
		return slots.GetValueOrDefault(instruction);
	}

	/// <summary>
	/// Moves the result one register's operation computed into the components the first register's operation wrote; returns
	/// false when the result is not in a register it could be moved from.
	/// </summary>
	private bool TryCopyResult(LlvmInstruction instruction, DxilValueSlot? from, DxilValueSlot? to)
	{
		switch (from, to)
		{
			case (null, null):
				return true;
			case (DxilVectorSlot source, DxilVectorSlot destination):
				{
					int[] mask = GetUsedComponents(instruction, 4);
					if (source.Register != destination.Register)
					{
						Emit(UsilInstructionType.Move, Temp(destination.Register, mask), Temp(source.Register, [.. mask]));
					}
				}
				return true;
			case (DxilOperandSlot source, DxilOperandSlot { Operand.OperandType: UsilOperandType.TempRegister } destination):
				if (!SameLane(destination.Operand, source.Operand))
				{
					Emit(UsilInstructionType.Move, new UsilOperand(destination.Operand), new UsilOperand(source.Operand));
				}
				return true;
			default:
				return false;
		}
	}
}
