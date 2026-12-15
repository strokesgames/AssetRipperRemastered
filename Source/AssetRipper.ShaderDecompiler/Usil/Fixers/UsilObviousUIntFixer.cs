using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Turns float immediates of bitwise instructions into integer immediates with the same bits.
/// </summary>
/// <remarks>
/// Bitwise instructions operate on the raw bits of their operands, so a float immediate there is really a bit mask.
/// The converter already types those immediates as integers; this catches immediates produced by later passes.
/// </remarks>
internal sealed class UsilObviousUIntFixer : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		bool changes = false;
		foreach (UsilInstruction instruction in shader.Instructions)
		{
			if (instruction.InstructionType is not (UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor or UsilInstructionType.Not))
			{
				continue;
			}

			foreach (UsilOperand operand in instruction.SrcOperands)
			{
				if (operand.OperandType == UsilOperandType.ImmediateFloat)
				{
					int[] bits = new int[operand.ImmFloat.Length];
					for (int i = 0; i < bits.Length; i++)
					{
						bits[i] = BitConverter.SingleToInt32Bits(operand.ImmFloat[i]);
					}
					operand.ImmInt = bits;
					operand.OperandType = UsilOperandType.ImmediateInt;
					changes = true;
				}
			}
		}
		return changes;
	}
}
