using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Optimizers;

/// <summary>
/// Rewrites AND masks of comparison results as conditional moves.
/// </summary>
/// <remarks>
/// It is not run: it matches on register names only, without liveness checks.
/// </remarks>
internal sealed class UsilAndOptimizer : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		bool changes = false;

		HashSet<string> comparisonResultRegisters = new(StringComparer.Ordinal);

		List<UsilInstruction> instructions = shader.Instructions;
		foreach (UsilInstruction instruction in instructions)
		{

			UsilOperand? destOperand = instruction.DestOperand;

			if (IsComparisonOrBooleanOp(instruction))
			{
				if (destOperand is not null)
				{
					SetRegisterIsComparison(destOperand!, true, comparisonResultRegisters);
				}
			}
			else if (instruction.InstructionType == UsilInstructionType.And)
			{
				UsilOperand leftOperand = instruction.SrcOperands[0];
				UsilOperand rightOperand = instruction.SrcOperands[1];
				if (rightOperand.OperandType == UsilOperandType.ImmediateFloat &&
					rightOperand.ImmFloat[0] == 1)
				{
					instruction.InstructionType = UsilInstructionType.MoveConditional;
					instruction.SrcOperands =
					[
						leftOperand,
						CreateFloatImmediate(1f),
						CreateFloatImmediate(0f),
					];

					if (destOperand is not null)
					{
						SetRegisterIsComparison(destOperand!, false, comparisonResultRegisters);
					}
				}
				else
				{
					bool leftIsComparison = IsRegisterComparison(leftOperand, comparisonResultRegisters);
					bool rightIsComparison = IsRegisterComparison(rightOperand, comparisonResultRegisters);
					if (leftIsComparison || rightIsComparison)
					{
						UsilOperand cmpOperand = leftIsComparison ? leftOperand : rightOperand;
						UsilOperand resOperand = leftIsComparison ? rightOperand : leftOperand;

						instruction.InstructionType = UsilInstructionType.MoveConditional;
						instruction.SrcOperands =
						[
							cmpOperand,
							resOperand,
							CreateFloatImmediate(0f),
						];
					}

					if (leftIsComparison && rightIsComparison)
					{
						SetRegisterIsComparison(destOperand!, true, comparisonResultRegisters);
					}
					else
					{
						SetRegisterIsComparison(destOperand!, false, comparisonResultRegisters);
					}
				}
			}
		}
		return changes;
	}

	/// <summary>
	/// Creates a float immediate operand with no mask.
	/// </summary>
	private static UsilOperand CreateFloatImmediate(float value)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ImmediateFloat;
		operand.ImmFloat = [value];
		return operand;
	}

	private static void SetRegisterIsComparison(UsilOperand operand, bool isComparison, HashSet<string> comparisonResultRegisters)
	{
		foreach (int maskIdx in operand.Mask)
		{

			if (isComparison)
			{
				comparisonResultRegisters.Add($"{operand.ToString(true)}.{UsilConstants.MaskChars[maskIdx]}");
			}
			else
			{
				comparisonResultRegisters.Remove($"{operand.ToString(true)}.{UsilConstants.MaskChars[maskIdx]}");
			}
		}
	}

	private static bool IsRegisterComparison(UsilOperand operand, HashSet<string> comparisonResultRegisters)
	{
		foreach (int maskIdx in operand.Mask)
		{
			if (!comparisonResultRegisters.Contains($"{operand.ToString(true)}.{UsilConstants.MaskChars[maskIdx]}"))
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsComparisonOrBooleanOp(UsilInstruction instruction)
	{

		return instruction.IsComparisonType() || instruction.InstructionType == UsilInstructionType.Not;
	}
}
