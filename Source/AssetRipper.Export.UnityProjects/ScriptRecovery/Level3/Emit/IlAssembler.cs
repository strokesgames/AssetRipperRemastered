using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Collects the instructions of a body and connects branches with the instructions they lead to.
/// </summary>
internal sealed class IlAssembler
{
	private readonly List<CilInstruction> instructions = [];
	private readonly List<CilInstructionLabel> pending = [];

	/// <summary>
	/// The number of instructions, which is the index of the next one.
	/// </summary>
	public int Count => instructions.Count;

	/// <summary>
	/// The instructions. Every label that was placed has one behind it.
	/// </summary>
	public IReadOnlyList<CilInstruction> Instructions => pending.Count == 0 ? instructions : throw new InvalidOperationException("A label is at the end of the body.");

	/// <summary>
	/// Adds an instruction.
	/// </summary>
	public void Add(CilInstruction instruction)
	{
		foreach (CilInstructionLabel label in pending)
		{
			label.Instruction = instruction;
		}
		pending.Clear();
		instructions.Add(instruction);
	}

	/// <summary>
	/// Adds an instruction without an operand.
	/// </summary>
	public void Add(CilOpCode opCode)
	{
		Add(new CilInstruction(opCode));
	}

	/// <summary>
	/// Adds a branch.
	/// </summary>
	public void Add(CilOpCode opCode, CilInstructionLabel target)
	{
		Add(new CilInstruction(opCode, target));
	}

	/// <summary>
	/// Adds a jump to the target whose position is the number on the stack.
	/// </summary>
	public void AddSwitch(ImmutableArray<CilInstructionLabel> targets)
	{
		Add(new CilInstruction(CilOpCodes.Switch, targets.ToList<ICilLabel>()));
	}

	/// <summary>
	/// Makes a label lead to the next instruction.
	/// </summary>
	public void Place(CilInstructionLabel label)
	{
		pending.Add(label);
	}
}
