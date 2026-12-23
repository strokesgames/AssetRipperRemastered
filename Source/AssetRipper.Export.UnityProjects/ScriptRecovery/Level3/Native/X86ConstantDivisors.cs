using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Divisions of x86-64 whose divisor is a constant. Compilers write them if a function is meant to be small.
/// </summary>
internal static class X86ConstantDivisors
{
	/// <summary>
	/// Whether the code before a division sets the divisor to a constant for which it never fails.
	/// </summary>
	/// <param name="instructions">The code around the division, in the order of the addresses.</param>
	/// <param name="index">The position of the division.</param>
	/// <param name="targets">The addresses that something jumps to.</param>
	public static bool Contains(IReadOnlyList<NativeInstruction> instructions, int index, IReadOnlySet<ulong> targets)
	{
		if (instructions[index] is not X86Instruction { Value: { Op0Kind: OpKind.Register } division })
		{
			return false;
		}
		Register divisor = division.Op0Register.GetFullRegister();
		InstructionInfoFactory informationFactory = new();
		// A jump into the code between the two could bring another value.
		for (int i = index - 1; i >= 0 && !targets.Contains(instructions[i + 1].IP); i--)
		{
			Instruction instruction = ((X86Instruction)instructions[i]).Value;
			if (instruction.FlowControl is not FlowControl.Next)
			{
				return false;
			}
			if (informationFactory.GetInfo(instruction).GetUsedRegisters().Any(r => r.Register.GetFullRegister() == divisor && r.Access is not (OpAccess.Read or OpAccess.CondRead)))
			{
				// Small constants are often pushed and popped.
				bool isPopped = instruction.Mnemonic is Mnemonic.Pop && i > 0 && ((X86Instruction)instructions[i - 1]).Value.Mnemonic is Mnemonic.Push;
				Instruction source = isPopped ? ((X86Instruction)instructions[i - 1]).Value : instruction;
				int operand = isPopped ? 0 : 1;
				bool isConstant = source.Mnemonic is Mnemonic.Mov or Mnemonic.Push && source.OpCount > operand
					&& source.GetOpKind(operand) is >= OpKind.Immediate8 and <= OpKind.Immediate32to64;
				return isConstant && unchecked((int)source.GetImmediate(operand)) is not (0 or -1);
			}
		}
		return false;
	}
}
