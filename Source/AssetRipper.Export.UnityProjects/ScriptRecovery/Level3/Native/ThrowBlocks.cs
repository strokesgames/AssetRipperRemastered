using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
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
/// exception, and throws that. Unity 2019 does the same for an index.
/// </para>
/// </remarks>
internal sealed class ThrowBlocks
{
	private readonly LifterServices services;
	private readonly ControlFlowGraph graph;

	/// <summary>
	/// The answers so far. Every pass over the method asks for the same blocks.
	/// </summary>
	private readonly Dictionary<ulong, (RuntimeHelper? Helper, NativeInstruction? Call)> known = [];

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
		return Find(address, out _);
	}

	/// <summary>
	/// Notes the call that throws, with the state right before it, for whoever wants to know where the exception goes.
	/// </summary>
	/// <param name="address">Where the code starts that throws, see <see cref="Find(ulong)"/>.</param>
	/// <param name="state">The state there. It is not changed.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="terms">The factory of the method.</param>
	public void Note(ulong address, NativeState state, INativeMemory memory, TermFactory terms)
	{
		if (graph.Handlers is null || Find(address, out NativeInstruction? call) is null)
		{
			return;
		}
		NativeState inner = state.Clone();
		while (graph.FindBlock(address) is { } block)
		{
			foreach (NativeInstruction instruction in block.Instructions.TakeWhile(i => i.IP != call!.IP))
			{
				if (instruction.FlowControl is FlowControl.Next)
				{
					instruction.Execute(terms, inner, memory);
				}
				else if (instruction.FlowControl is FlowControl.Call)
				{
					services.Clobber(terms, inner, 0);
				}
			}
			if (block.Last.IP == call!.IP)
			{
				break;
			}
			address = graph.TryGetInnerTarget(block.Last, out ulong target) ? target : block.End;
		}
		graph.NoteThrow(call!, inner);
	}

	/// <param name="address">The address.</param>
	/// <param name="call">The call or jump that throws, if there is one.</param>
	private RuntimeHelper? Find(ulong address, out NativeInstruction? call)
	{
		if (!known.TryGetValue(address, out (RuntimeHelper? Helper, NativeInstruction? Call) answer))
		{
			answer.Helper = Follow(address, out answer.Call);
			known.Add(address, answer);
		}
		call = answer.Call;
		return answer.Helper;
	}

	/// <param name="address">The address.</param>
	/// <param name="call">The call or jump that throws, if there is one.</param>
	private RuntimeHelper? Follow(ulong address, out NativeInstruction? call)
	{
		call = null;
		HashSet<ulong> visited = [];
		HashSet<NativeRegister> created = [];
		HelperRole? thrown = null;
		while (visited.Add(address) && graph.FindBlock(address) is { } block)
		{
			NativeInstruction last = block.Last;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				// A call that returns does not end a block, so there can be others before the last instruction.
				bool isEnd = instruction.IP == last.IP && last.FlowControl is not FlowControl.Next;
				if (isEnd)
				{
					break;
				}
				if (thrown is null && FindCreated(instruction) is { } role)
				{
					thrown = role;
					created.Add(services.Convention.Registers.Result);
				}
				else if (instruction.FlowControl is not FlowControl.Next || instruction.HasEffect)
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
				case FlowControl.Call or FlowControl.UnconditionalBranch when last.HasTarget:
					call = last;
					return services.Helpers.Find(last.NearBranchTarget) is { NeverReturns: true } helper && IsThrow(helper.Role) ? GetThrown(helper, created, thrown) : null;
				default:
					return null;
			}
		}
		return null;
	}

	/// <summary>
	/// What a call at the end throws: what its helper says, or the exception that was created before.
	/// </summary>
	private RuntimeHelper? GetThrown(RuntimeHelper helper, HashSet<NativeRegister> created, HelperRole? thrown)
	{
		return thrown is not { } role ? helper
			: helper.Role is HelperRole.Throw && created.Contains(services.GetHelperRegister(0)) ? helper with { Role = role }
			: null;
	}

	/// <summary>
	/// What is thrown if the code throws the exception that an instruction creates, or null if it creates none.
	/// </summary>
	private HelperRole? FindCreated(NativeInstruction instruction)
	{
		if (instruction.FlowControl is not FlowControl.Call || !instruction.HasTarget || services.Helpers.Find(instruction.NearBranchTarget) is not { NeverReturns: false } helper)
		{
			return null;
		}
		return helper.Role switch
		{
			HelperRole.CreateArrayTypeMismatch => HelperRole.ThrowArrayTypeMismatch,
			HelperRole.CreateIndexOutOfRange => HelperRole.ThrowIndexOutOfRange,
			_ => null,
		};
	}

	/// <summary>
	/// Keeps track of the registers that hold the new exception.
	/// </summary>
	private static void FollowMove(NativeInstruction instruction, HashSet<NativeRegister> created)
	{
		bool isCopy = instruction.TryGetCopy(out NativeRegister target, out NativeRegister source) && created.Contains(source);
		created.RemoveWhere(instruction.Writes);
		if (isCopy)
		{
			created.Add(target);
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
}
