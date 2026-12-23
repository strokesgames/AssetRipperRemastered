using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the function of the Microsoft C library that makes stack pages available.
/// </summary>
/// <remarks>
/// It has been the same assembly code for many versions. Its size comes in <c>rax</c>, it saves the two registers that it uses, and the
/// limit of the stack is in the memory of the thread.
/// </remarks>
internal static class StackProbe
{
	private static readonly Mnemonic[] Code =
	[
		Mnemonic.Sub, Mnemonic.Mov, Mnemonic.Mov, Mnemonic.Xor, Mnemonic.Lea, Mnemonic.Sub, Mnemonic.Cmovb, Mnemonic.Mov, Mnemonic.Cmp, Mnemonic.Jae,
		Mnemonic.And, Mnemonic.Lea, Mnemonic.Mov, Mnemonic.Cmp, Mnemonic.Jne,
		Mnemonic.Mov, Mnemonic.Mov, Mnemonic.Add, Mnemonic.Ret,
	];

	/// <summary>
	/// Whether the function at an address is the stack probe.
	/// </summary>
	public static bool IsMatch(CodeRunReader code, ulong address)
	{
		int position = 0;
		ulong start = address;
		while (position < Code.Length)
		{
			CodeRun run = code.Read(start);
			foreach (NativeInstruction any in run.Instructions)
			{
				if (any is not X86Instruction { Value: Instruction instruction } || position >= Code.Length || instruction.Mnemonic != Code[position++] || !OnlyUsesOwnRegisters(instruction))
				{
					return false;
				}
			}
			if (run.Instructions.IsEmpty || run.End is not (CodeRunEnd.ConditionalJump or CodeRunEnd.Return))
			{
				return false;
			}
			start = run.Next;
		}
		return code.Read(address).Instructions.Any(i => i is X86Instruction { Value: { Mnemonic: Mnemonic.Mov, SegmentPrefix: Register.GS, MemoryDisplacement64: 0x10 } });
	}

	/// <summary>
	/// Whether an instruction changes only the two registers that the function saves, or the stack pointer.
	/// </summary>
	private static bool OnlyUsesOwnRegisters(in Instruction instruction)
	{
		return instruction.OpCount == 0 || instruction.Op0Kind is not OpKind.Register || instruction.Op0Register.GetFullRegister() is Register.R10 or Register.R11 or Register.RSP;
	}
}
