using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the code that a failed check jumps to: a call of a helper that throws, with nothing before it that anybody could notice.
/// </summary>
/// <remarks>
/// Only <see cref="RuntimeHelper.NeverReturns"/> makes it safe to say that the method ends there.
/// </remarks>
internal sealed class ThrowBlocks
{
	private readonly LifterServices services;
	private readonly ControlFlowGraph graph;
	private readonly InstructionInfoFactory informationFactory = new();

	public ThrowBlocks(LifterServices services, ControlFlowGraph graph)
	{
		this.services = services;
		this.graph = graph;
	}

	/// <summary>
	/// The helper that throws if control reaches an address, or null if anything else can happen.
	/// </summary>
	public RuntimeHelper? Find(ulong address)
	{
		HashSet<ulong> visited = [];
		while (visited.Add(address) && graph.FindBlock(address) is { } block)
		{
			Instruction last = block.Last;
			foreach (Instruction instruction in block.Instructions)
			{
				// A call that returns does not end a block, so there can be others before the last instruction.
				bool isEnd = instruction.IP == last.IP && last.FlowControl is not FlowControl.Next;
				if (!isEnd && (instruction.FlowControl is not FlowControl.Next || HasEffect(instruction)))
				{
					return null;
				}
			}
			switch (last.FlowControl)
			{
				case FlowControl.Next:
					address = block.End;
					break;
				case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(last, out ulong target):
					address = target;
					break;
				case FlowControl.Call or FlowControl.UnconditionalBranch when last.Op0Kind is OpKind.NearBranch64:
					return services.Helpers.Find(last.NearBranchTarget) is { NeverReturns: true } helper && IsThrow(helper.Role) ? helper : null;
				default:
					return null;
			}
		}
		return null;
	}

	/// <summary>
	/// Whether a helper throws an exception.
	/// </summary>
	public static bool IsThrow(HelperRole role)
	{
		return role is HelperRole.Throw or HelperRole.ThrowNullReference or HelperRole.ThrowIndexOutOfRange or HelperRole.ThrowDivideByZero
			or HelperRole.ThrowOverflow or HelperRole.ThrowInvalidCast or HelperRole.ThrowArrayTypeMismatch;
	}

	/// <summary>
	/// Whether an instruction can change memory outside the stack or fail by itself.
	/// </summary>
	private bool HasEffect(in Instruction instruction)
	{
		if (instruction.HasLockPrefix || instruction.Mnemonic is Mnemonic.Div or Mnemonic.Idiv)
		{
			return true;
		}
		foreach (UsedMemory memory in informationFactory.GetInfo(instruction).GetUsedMemory())
		{
			bool isRead = memory.Access is OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess;
			if (!isRead && memory.Base is not Register.RSP)
			{
				return true;
			}
		}
		return false;
	}
}
