using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A copy of the code of a function that takes the place of a call.
/// </summary>
/// <remarks>
/// <para>
/// Every call gets a copy of its own, with addresses that nothing else has, because the same instruction does something else at each
/// call. The call becomes a jump to the copy, and a return in it a jump behind the call. What a call and a return do with the return address stays,
/// so the function finds its arguments where it expects them.
/// </para>
/// <para>
/// A jump to another function is a call of it, after which this one returns.
/// </para>
/// </remarks>
internal static class InlinedCode
{
	/// <summary>
	/// The number of addresses for each instruction, some of which become three.
	/// </summary>
	private const int Step = 16;

	/// <summary>
	/// The number of addresses that a part of such an instruction gets.
	/// </summary>
	private const int PartLength = 4;

	/// <summary>
	/// Whether a copy of a function can be made.
	/// </summary>
	public static bool CanCopy(ControlFlowGraph function)
	{
		ImmutableArray<NativeInstruction> code = GetInstructions(function);
		for (int i = 0; i < code.Length; i++)
		{
			NativeInstruction instruction = code[i];
			bool isPossible = instruction.FlowControl switch
			{
				FlowControl.Return => instruction.IsPlainReturn,
				FlowControl.ConditionalBranch => function.TryGetInnerTarget(instruction, out _),
				FlowControl.UnconditionalBranch => instruction.HasTarget,
				FlowControl.IndirectBranch => CanBeCall(instruction),
				FlowControl.Next or FlowControl.Call or FlowControl.IndirectCall or FlowControl.Interrupt => true,
				_ => false,
			};
			// Whatever is reached behind an instruction has to be there.
			if (!isPossible || (!function.IsEnd(instruction) && (i + 1 == code.Length || code[i + 1].IP != instruction.NextIP)))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether a jump to a computed address can become a call. The return address is gone then, so it may not be about that.
	/// </summary>
	private static bool CanBeCall(NativeInstruction jump)
	{
		return jump switch
		{
			X86Instruction { Value: Instruction x86 } => x86.Op0Kind is OpKind.Register or OpKind.Memory && x86.Code is Code.Jmp_rm64 && x86.MemoryBase is not Register.RSP && x86.MemoryIndex is not Register.RSP,
			Arm64Instruction arm => NativeRegister.General(arm.Value.Rn) != RegisterFile.Arm64.ReturnAddress,
			_ => false,
		};
	}

	/// <summary>
	/// The instructions that take the place of a call.
	/// </summary>
	/// <param name="call">The call.</param>
	/// <param name="function">The function that it calls.</param>
	/// <param name="start">The first address of the copy.</param>
	public static IEnumerable<NativeInstruction> Enter(NativeInstruction call, ControlFlowGraph function, ulong start)
	{
		int first = GetInstructions(function).Select(i => i.IP).ToList().IndexOf(function.Address);
		yield return FrameInstruction.Enter(call.IP, call.NextIP);
		yield return Jump(call.IP + 1, GetAddress(start, first));
	}

	/// <summary>
	/// The addresses in the copy at which the blocks of the function start.
	/// </summary>
	public static IEnumerable<ulong> GetBlocks(ControlFlowGraph function, ulong start)
	{
		int index = 0;
		foreach (NativeBlock block in function.Blocks)
		{
			yield return GetAddress(start, index);
			index += block.Instructions.Length;
		}
	}

	/// <summary>
	/// The copy of a function, in the order of its addresses.
	/// </summary>
	/// <param name="function">The function.</param>
	/// <param name="start">The first address of the copy.</param>
	/// <param name="returnAddress">The address behind the call.</param>
	public static IEnumerable<NativeInstruction> Copy(ControlFlowGraph function, ulong start, ulong returnAddress)
	{
		ImmutableArray<NativeInstruction> code = GetInstructions(function);
		Dictionary<ulong, ulong> addresses = code.Select((c, i) => (c.IP, Address: GetAddress(start, i))).ToDictionary(p => p.IP, p => p.Address);
		foreach (NativeInstruction instruction in code)
		{
			ulong address = addresses[instruction.IP];
			bool isInner = function.TryGetInnerTarget(instruction, out ulong target);
			switch (instruction.FlowControl)
			{
				case FlowControl.Return:
					yield return FrameInstruction.Leave(address, returnAddress);
					yield return Jump(address + 1, returnAddress);
					break;
				case FlowControl.UnconditionalBranch when !isInner:
				case FlowControl.IndirectBranch:
					yield return FrameInstruction.Leave(address, returnAddress);
					NativeInstruction call = Call(instruction, address + 1);
					yield return call;
					if (!function.IsEnd(call))
					{
						yield return Jump(address + 1 + PartLength, returnAddress);
					}
					break;
				default:
					yield return Move(instruction, address, isInner ? addresses[target] : instruction.NearBranchTarget);
					break;
			}
		}
	}

	private static ulong GetAddress(ulong start, int index)
	{
		return start + ((ulong)index * Step);
	}

	private static ImmutableArray<NativeInstruction> GetInstructions(ControlFlowGraph function)
	{
		return [.. function.Blocks.SelectMany(b => b.Instructions)];
	}

	/// <summary>
	/// The instruction at another address, where a jump inside the function has another target, too.
	/// </summary>
	private static NativeInstruction Move(NativeInstruction instruction, ulong address, ulong target)
	{
		if (instruction is not X86Instruction { Value: Instruction moved })
		{
			return new MovedInstruction(instruction, address, address + Step, target, instruction.FlowControl);
		}
		if (instruction.HasTarget)
		{
			moved.NearBranch64 = target;
		}
		return Move(moved, address, Step);
	}

	/// <summary>
	/// The call that takes the place of a jump to another function.
	/// </summary>
	private static NativeInstruction Call(NativeInstruction jump, ulong address)
	{
		if (jump is not X86Instruction { Value: Instruction moved })
		{
			return new MovedInstruction(jump, address, address + PartLength, jump.NearBranchTarget, jump.HasTarget ? FlowControl.Call : FlowControl.IndirectCall);
		}
		moved.Code = jump.HasTarget ? Code.Call_rel32_64 : Code.Call_rm64;
		return Move(moved, address, PartLength);
	}

	/// <summary>
	/// A jump, which does nothing that depends on the processor.
	/// </summary>
	private static X86Instruction Jump(ulong address, ulong target)
	{
		return Move(Instruction.CreateBranch(Code.Jmp_rel32_64, target), address, 1);
	}

	private static X86Instruction Move(Instruction instruction, ulong address, int length)
	{
		// The address behind an instruction is what the decoder keeps, so the length comes first.
		instruction.Length = length;
		instruction.IP = address;
		return new X86Instruction(instruction);
	}
}
