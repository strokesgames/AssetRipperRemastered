using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Resource arrays indexed with a dynamic value, such as <c>textures[i].Sample(...)</c>.
/// </summary>
/// <remarks>
/// Shader Model 5.0 only indexes resource arrays with literals, which is why FXC unrolls such loops. An operation on an
/// element picked at run time is therefore written as a switch over the registers of the range, with the operation on each
/// register in its own case; the results all go to the components the first case writes. Every register of the range is
/// declared as its own resource already.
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
	private bool TryCreateDynamicHandle(LlvmInstruction instruction, DxilResourceClass resourceClass, DxilResource? resource, int lowerBound, long count, LlvmValue index)
	{
		if (resource is null || count is < 1 or > MaxDynamicRange)
		{
			return false;
		}
		slots[instruction] = new DxilDynamicHandleSlot(resourceClass, lowerBound, (int)count, resource, Read(index));
		return true;
	}

	/// <summary>
	/// Converts an operation on a dynamically indexed handle as a switch over the registers of its range; returns false when
	/// the operation has no such handle.
	/// </summary>
	private bool TryConvertWithDynamicHandle(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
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
		UsilInstruction header = new();
		header.InstructionType = UsilInstructionType.Switch;
		header.SrcOperands.Add(new UsilOperand(dynamic.Index));
		output.Add(header);
		DxilValueSlot? first = null;
		for (int k = 0; k < dynamic.Count; k++)
		{
			int register = dynamic.LowerBound + k;
			UsilInstruction label = new();
			label.InstructionType = UsilInstructionType.Case;
			label.SrcOperands.Add(new UsilOperand(register));
			output.Add(label);
			slots[handle] = new DxilHandleSlot(dynamic.Class, register, dynamic.Resource);
			slots.Remove(instruction);
			ConvertCall(instruction);
			DxilValueSlot? produced = slots.GetValueOrDefault(instruction);
			if (k == 0)
			{
				first = produced;
			}
			else
			{
				CopyResult(instruction, produced, first);
			}
			AddControl(UsilInstructionType.Break);
		}
		AddControl(UsilInstructionType.EndSwitch);
		slots[handle] = dynamic;
		if (first is not null)
		{
			slots[instruction] = first;
		}
		return true;
	}

	/// <summary>
	/// Moves the result one case of a dynamic resource switch computed into the components the first case wrote.
	/// </summary>
	private void CopyResult(LlvmInstruction instruction, DxilValueSlot? from, DxilValueSlot? to)
	{
		switch (from, to)
		{
			case (null, null):
				break;
			case (DxilVectorSlot source, DxilVectorSlot destination):
				{
					int[] mask = GetUsedComponents(instruction, 4);
					if (source.Register != destination.Register)
					{
						Emit(UsilInstructionType.Move, Temp(destination.Register, mask), Temp(source.Register, [.. mask]));
					}
				}
				break;
			case (DxilOperandSlot source, DxilOperandSlot { Operand.OperandType: UsilOperandType.TempRegister } destination):
				if (!SameLane(destination.Operand, source.Operand))
				{
					Emit(UsilInstructionType.Move, new UsilOperand(destination.Operand), new UsilOperand(source.Operand));
				}
				break;
			default:
				throw new DxilException($"The result of {instruction} on a dynamically indexed resource has no single place.");
		}
	}
}
