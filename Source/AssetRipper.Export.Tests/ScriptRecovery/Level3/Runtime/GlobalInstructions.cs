using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Instructions that reach a global variable relative to themselves, as all code for x86-64 does.
/// </summary>
internal static class GlobalInstructions
{
	/// <summary>
	/// Loads the content of a variable.
	/// </summary>
	public static void LoadGlobal(this Assembler assembler, AssemblerRegister64 register, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Mov_r64_rm64, register, Global(address)));
	}

	/// <summary>
	/// Loads the address of a variable.
	/// </summary>
	public static void LoadAddress(this Assembler assembler, AssemblerRegister64 register, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Lea_r64_m, register, Global(address)));
	}

	/// <summary>
	/// Compares a byte with zero.
	/// </summary>
	public static void TestGlobal(this Assembler assembler, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, Global(address), 0));
	}

	/// <summary>
	/// Compares a variable of 32 bits with a small number.
	/// </summary>
	public static void CompareGlobal(this Assembler assembler, ulong address, int number)
	{
		assembler.AddInstruction(Instruction.Create(Code.Cmp_rm32_imm8, Global(address), number));
	}

	/// <summary>
	/// Adds a constant of 64 bits to a floating-point number.
	/// </summary>
	public static void AddGlobal(this Assembler assembler, AssemblerRegisterXMM register, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Addsd_xmm_xmmm64, register, Global(address)));
	}

	/// <summary>
	/// Calls the function that a variable points to.
	/// </summary>
	public static void CallThrough(this Assembler assembler, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Call_rm64, Global(address)));
	}

	/// <summary>
	/// Jumps to the function that a variable points to.
	/// </summary>
	public static void JumpThrough(this Assembler assembler, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Jmp_rm64, Global(address)));
	}

	private static MemoryOperand Global(ulong address)
	{
		return new MemoryOperand(Register.RIP, (long)address, 8);
	}
}
