using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the code that a failed check jumps to: a call of a helper that throws, with nothing before it that anybody could notice.
/// </summary>
/// <remarks>
/// <para>
/// Only <see cref="RuntimeHelper.NeverReturns"/> makes it safe to say that the method ends there.
/// </para>
/// <para>
/// The check of an object that is stored in an array has no helper that throws. The generated code calls a helper that creates the
/// exception, and throws that.
/// </para>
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
		HashSet<Register> created = [];
		while (visited.Add(address) && graph.FindBlock(address) is { } block)
		{
			Instruction last = block.Last;
			foreach (Instruction instruction in block.Instructions)
			{
				// A call that returns does not end a block, so there can be others before the last instruction.
				bool isEnd = instruction.IP == last.IP && last.FlowControl is not FlowControl.Next;
				if (isEnd)
				{
					break;
				}
				if (created.Count == 0 && IsCreation(instruction))
				{
					created.Add(Register.RAX);
				}
				else if (instruction.FlowControl is not FlowControl.Next || HasEffect(instruction))
				{
					return null;
				}
				else if (created.Count > 0)
				{
					FollowMove(instruction, created);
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
					return services.Helpers.Find(last.NearBranchTarget) is { NeverReturns: true } helper && IsThrow(helper.Role) ? GetThrown(helper, created) : null;
				default:
					return null;
			}
		}
		return null;
	}

	/// <summary>
	/// What a call at the end throws: what its helper says, or the exception that was created before.
	/// </summary>
	private RuntimeHelper? GetThrown(RuntimeHelper helper, HashSet<Register> created)
	{
		return created.Count == 0 ? helper
			: helper.Role is HelperRole.Throw && created.Any(r => r == services.GetHelperRegister(0)) ? helper with { Role = HelperRole.ThrowArrayTypeMismatch }
			: null;
	}

	/// <summary>
	/// Whether an instruction creates the exception for an object that does not fit into an array.
	/// </summary>
	private bool IsCreation(in Instruction instruction)
	{
		return instruction.FlowControl is FlowControl.Call && instruction.Op0Kind is OpKind.NearBranch64
			&& services.Helpers.Find(instruction.NearBranchTarget) is { Role: HelperRole.CreateArrayTypeMismatch, NeverReturns: false };
	}

	/// <summary>
	/// Keeps track of the registers that hold the new exception.
	/// </summary>
	private void FollowMove(in Instruction instruction, HashSet<Register> created)
	{
		bool isCopy = instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Register && instruction.Op1Kind is OpKind.Register && created.Contains(instruction.Op1Register);
		foreach (UsedRegister register in informationFactory.GetInfo(instruction).GetUsedRegisters())
		{
			if (register.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess))
			{
				created.Remove(register.Register.GetFullRegister());
			}
		}
		if (isCopy)
		{
			created.Add(instruction.Op0Register);
		}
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
