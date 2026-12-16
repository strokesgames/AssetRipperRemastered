namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Writes the loop exits of a program converted from structured control flow the way the Direct3D compiler builds them again
/// into one conditional jump.
/// </summary>
/// <remarks>
/// <para>
/// Structured control flow, such as SPIR-V's, has no conditional break: a loop exit is a selection whose only statement is
/// <c>break</c>, and every path through the loop body ends with a branch back to the loop's start, which the converter writes
/// as <c>continue</c>. DXBC has <c>breakc</c> and <c>continuec</c>, which the HLSL writer writes as <c>[flatten] if (c) { break; }</c>
/// (see <see cref="UsilInstruction.IsConditionalJump"/>), and the compiler builds such an <c>if</c> back into one instruction;
/// without the attribute it keeps <c>if</c>, <c>break</c> and <c>endif</c>. A <c>continue</c> that ends the loop body does what the end
/// of the loop does, and the compiler keeps it as an instruction.
/// </para>
/// <para>
/// Both changes keep the program's behavior: the attribute does not change what a jump does, and the removed <c>continue</c> is
/// the last statement of the loop body.
/// </para>
/// </remarks>
internal static class UsilConditionalJumpFixer
{
	/// <summary>
	/// Marks the selections that only break or continue as conditional jumps and removes the continues that end a loop body.
	/// </summary>
	public static void Apply(UShaderProgram program)
	{
		List<UsilInstruction> instructions = program.Instructions;
		for (int i = instructions.Count - 2; i >= 0; i--)
		{
			if (instructions[i].InstructionType == UsilInstructionType.Continue && instructions[i + 1].InstructionType == UsilInstructionType.EndLoop)
			{
				instructions.RemoveAt(i);
			}
		}
		for (int i = 0; i + 2 < instructions.Count; i++)
		{
			UsilInstruction condition = instructions[i];
			if (condition.InstructionType is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse
				&& instructions[i + 1].InstructionType is UsilInstructionType.Break or UsilInstructionType.Continue
				&& instructions[i + 2].InstructionType == UsilInstructionType.EndIf)
			{
				condition.IsConditionalJump = true;
			}
		}
	}
}
