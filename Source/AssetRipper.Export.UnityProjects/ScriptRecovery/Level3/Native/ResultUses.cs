using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Looks ahead in the machine code for the first use of the result of a call.
/// </summary>
/// <remarks>
/// This only helps to choose between methods that do the same. What the result means is found out later, when the instructions behind the
/// call are followed.
/// </remarks>
internal static class ResultUses
{
	private const int MaximumInstructions = 24;

	/// <summary>
	/// The first use of the result of a call.
	/// </summary>
	/// <param name="method">The method that contains the call.</param>
	/// <param name="graph">Its code.</param>
	/// <param name="call">The address of the call.</param>
	/// <param name="isTailCall">Whether the result of the call is that of the method.</param>
	/// <returns>The use, or null if the code after the call does not show one.</returns>
	public static ResultUse? Find(ManagedMethod method, ControlFlowGraph graph, ulong call, bool isTailCall)
	{
		if (isTailCall)
		{
			return FromReturn(method.ReturnType);
		}
		if (graph.Blocks.FirstOrDefault(b => b.Address <= call && call < b.End) is not { } block)
		{
			return null;
		}
		InstructionInfoFactory informationFactory = new();
		HashSet<ulong> visited = [block.Address];
		IEnumerable<Instruction> instructions = block.Instructions.SkipWhile(i => i.IP <= call);
		for (int count = 0; count < MaximumInstructions;)
		{
			foreach (Instruction instruction in instructions)
			{
				if (Find(informationFactory, instruction) is { } use)
				{
					return use;
				}
				if (instruction.FlowControl is FlowControl.Return)
				{
					return FromReturn(method.ReturnType);
				}
				if (instruction.FlowControl is not (FlowControl.Next or FlowControl.UnconditionalBranch) || IsOverwritten(informationFactory, instruction))
				{
					return null;
				}
				count++;
			}
			Instruction last = block.Last;
			ulong next = graph.TryGetInnerTarget(last, out ulong target) ? target : block.End;
			if (graph.FindBlock(next) is not { } following || !visited.Add(next))
			{
				return null;
			}
			block = following;
			instructions = block.Instructions;
		}
		return null;
	}

	private static ResultUse? FromReturn(ManagedType type)
	{
		return type.Kind is ManagedTypeKind.Void or ManagedTypeKind.Struct ? null : new ResultUse(type.Width, type.Kind is ManagedTypeKind.Float, null);
	}

	private static ResultUse? Find(InstructionInfoFactory informationFactory, in Instruction instruction)
	{
		foreach (UsedRegister used in informationFactory.GetInfo(instruction).GetUsedRegisters())
		{
			if (used.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.ReadWrite or OpAccess.ReadCondWrite))
			{
				continue;
			}
			if (used.Register is Register.XMM0)
			{
				return new ResultUse(GetFloatWidth(instruction.Mnemonic), true, null);
			}
			if (used.Register is Register.AL or Register.AX or Register.EAX or Register.RAX)
			{
				// Clang copies 32 bits even if only some of them have a meaning.
				bool isCopy = instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Register && used.Register is Register.EAX;
				return isCopy ? null : new ResultUse(used.Register.GetSize() * 8, false, instruction.Mnemonic switch
				{
					Mnemonic.Movsx or Mnemonic.Movsxd or Mnemonic.Cdqe or Mnemonic.Cwde => true,
					Mnemonic.Movzx => false,
					_ => null,
				});
			}
		}
		return null;
	}

	/// <summary>
	/// Whether the register for results has another value after an instruction.
	/// </summary>
	private static bool IsOverwritten(InstructionInfoFactory informationFactory, in Instruction instruction)
	{
		foreach (UsedRegister used in informationFactory.GetInfo(instruction).GetUsedRegisters())
		{
			if (used.Register.GetFullRegister() is Register.RAX && used.Access is OpAccess.Write or OpAccess.CondWrite)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The size of the number that an instruction reads, or zero if it could be any.
	/// </summary>
	private static int GetFloatWidth(Mnemonic mnemonic)
	{
		string name = mnemonic.ToString();
		if (name.StartsWith("Cvt", StringComparison.Ordinal))
		{
			// The type that a conversion reads comes first.
			return name.StartsWith("Cvtss", StringComparison.Ordinal) || name.StartsWith("Cvttss", StringComparison.Ordinal) ? 32
				: name.StartsWith("Cvtsd", StringComparison.Ordinal) || name.StartsWith("Cvttsd", StringComparison.Ordinal) ? 64
				: 0;
		}
		return name.EndsWith("ss", StringComparison.OrdinalIgnoreCase) ? 32 : name.EndsWith("sd", StringComparison.OrdinalIgnoreCase) ? 64 : 0;
	}
}
