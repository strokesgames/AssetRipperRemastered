using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What a function without unwind information can do on Windows.
/// </summary>
/// <remarks>
/// Every function that calls another one or changes the stack pointer needs an entry in the exception directory, because an exception
/// could not get through it otherwise. Only a leaf function has none, and it cannot have a handler. If the code of a function without
/// an entry does one of these things, the directory is damaged and says nothing about handlers.
/// </remarks>
internal static class LeafFunctions
{
	/// <summary>
	/// Whether an instruction can be in a leaf function. A jump to another function can: it leaves the stack as it was.
	/// </summary>
	public static bool CanContain(in Instruction instruction)
	{
		if (instruction.FlowControl is FlowControl.Return)
		{
			return true;
		}
		if (instruction.FlowControl is FlowControl.Call or FlowControl.IndirectCall || instruction.IsStackInstruction)
		{
			return false;
		}
		foreach (UsedRegister used in new InstructionInfoFactory().GetInfo(instruction).GetUsedRegisters())
		{
			if (used.Register.GetFullRegister() is Register.RSP && used.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess or OpAccess.None))
			{
				return false;
			}
		}
		return true;
	}
}
