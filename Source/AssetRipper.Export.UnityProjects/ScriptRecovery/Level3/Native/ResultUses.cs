using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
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
	/// The register in which functions return integers and addresses. It has the same number on both processors.
	/// </summary>
	private static readonly NativeRegister Result = NativeRegister.General(0);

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
		HashSet<ulong> visited = [block.Address];
		IEnumerable<NativeInstruction> instructions = block.Instructions.SkipWhile(i => i.IP <= call);
		for (int count = 0; count < MaximumInstructions;)
		{
			foreach (NativeInstruction instruction in instructions)
			{
				if (instruction.GetResultUse() is { } use)
				{
					return use;
				}
				if (instruction.FlowControl is FlowControl.Return)
				{
					return FromReturn(method.ReturnType);
				}
				if (instruction.FlowControl is not (FlowControl.Next or FlowControl.UnconditionalBranch) || instruction.Writes(Result))
				{
					return null;
				}
				count++;
			}
			NativeInstruction last = block.Last;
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
}
