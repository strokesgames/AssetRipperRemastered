using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// <c>v[i] = x</c> with a dynamic <c>i</c>: a copy of <c>v</c> where each component takes <c>x</c> when its index is
	/// <c>i</c>.
	/// </summary>
	private void ConvertInsertDynamic(SpirvInstruction instruction)
	{
		UsilOperand vector = Read(instruction[2]);
		int count = vector.GetValueCount();
		if (module.TryGetConstantValue(instruction[4], out uint constant) && constant < (uint)count)
		{
			UsilOperand constantDest = DefineRegister(instruction[1], count, GetKind(GetResultType(instruction)));
			EmitMove(constantDest, vector);
			EmitMove(RegisterOperand(UsilOperandType.TempRegister, constantDest.RegisterIndex, [(int)constant]), Read(instruction[3], 1));
			return;
		}
		UsilOperand dest = DefineRegister(instruction[1], count, GetKind(GetResultType(instruction)));
		UsilOperand lanes = NewTemporary(count);
		for (int lane = 0; lane < count; lane++)
		{
			EmitInteger(UsilInstructionType.Equal, false, RegisterOperand(UsilOperandType.TempRegister, lanes.RegisterIndex, [lane]), Read(instruction[4], 1), IntImmediate(lane));
		}
		Emit(UsilInstructionType.MoveConditional, dest, Copy(lanes), Read(instruction[3], count), vector);
	}

	/// <summary>
	/// Selects between two arrays, structs or matrices with one scalar condition, element by element.
	/// </summary>
	/// <returns>The selected value, or null when the condition is not a scalar or the values are not composites of the same
	/// shape.</returns>
	private SpirvValue? TrySelectComposite(SpirvInstruction instruction)
	{
		SpirvValue condition = GetValue(instruction[2]);
		if (condition.Operand is not { } conditionOperand || condition.Count != 1)
		{
			return null;
		}
		return SelectComposite(conditionOperand, GetValue(instruction[3]), GetValue(instruction[4]));
	}

	private SpirvValue? SelectComposite(UsilOperand condition, SpirvValue whenTrue, SpirvValue whenFalse)
	{
		EnsureStack();
		if (whenTrue.Operand is { } trueOperand && whenFalse.Operand is { } falseOperand)
		{
			int count = trueOperand.GetValueCount();
			if (falseOperand.GetValueCount() != count)
			{
				return null;
			}
			UsilOperand dest = NewTemporary(count);
			Emit(UsilInstructionType.MoveConditional, dest, Resize(condition, count), Copy(trueOperand), Copy(falseOperand));
			return new SpirvValue(Copy(dest), whenTrue.Kind);
		}
		if (whenTrue.Elements is not { } trueElements || whenFalse.Elements is not { } falseElements || trueElements.Length != falseElements.Length
			|| whenTrue.RowMatrix != whenFalse.RowMatrix)
		{
			return null;
		}
		SpirvValue[] elements = new SpirvValue[trueElements.Length];
		for (int i = 0; i < elements.Length; i++)
		{
			if (SelectComposite(condition, trueElements[i], falseElements[i]) is not { } element)
			{
				return null;
			}
			elements[i] = element;
		}
		return new SpirvValue(elements, whenTrue.RowMatrix);
	}
}
