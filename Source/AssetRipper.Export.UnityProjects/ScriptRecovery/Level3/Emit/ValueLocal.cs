using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// An IL local that keeps one value, or a variable whose address is used.
/// </summary>
/// <param name="Index">The number of the local.</param>
/// <param name="Type">Its type.</param>
/// <param name="Variable">The local as the operand of an instruction.</param>
internal sealed record ValueLocal(int Index, ManagedType Type, CilLocalVariable Variable)
{
	/// <summary>
	/// Creates a local.
	/// </summary>
	public static ValueLocal Create(int index, ManagedType type)
	{
		return new ValueLocal(index, type, new CilLocalVariable(type.Signature));
	}

	/// <summary>
	/// The shortest instruction that puts the value on the stack.
	/// </summary>
	public CilInstruction Load()
	{
		return Index switch
		{
			0 => new CilInstruction(CilOpCodes.Ldloc_0),
			1 => new CilInstruction(CilOpCodes.Ldloc_1),
			2 => new CilInstruction(CilOpCodes.Ldloc_2),
			3 => new CilInstruction(CilOpCodes.Ldloc_3),
			<= byte.MaxValue => new CilInstruction(CilOpCodes.Ldloc_S, Variable),
			_ => new CilInstruction(CilOpCodes.Ldloc, Variable),
		};
	}

	/// <summary>
	/// The shortest instruction that puts the address of the local on the stack.
	/// </summary>
	public CilInstruction LoadAddress()
	{
		return new CilInstruction(Index <= byte.MaxValue ? CilOpCodes.Ldloca_S : CilOpCodes.Ldloca, Variable);
	}

	/// <summary>
	/// The shortest instruction that takes the value from the stack.
	/// </summary>
	public CilInstruction Store()
	{
		return Index switch
		{
			0 => new CilInstruction(CilOpCodes.Stloc_0),
			1 => new CilInstruction(CilOpCodes.Stloc_1),
			2 => new CilInstruction(CilOpCodes.Stloc_2),
			3 => new CilInstruction(CilOpCodes.Stloc_3),
			<= byte.MaxValue => new CilInstruction(CilOpCodes.Stloc_S, Variable),
			_ => new CilInstruction(CilOpCodes.Stloc, Variable),
		};
	}
}
