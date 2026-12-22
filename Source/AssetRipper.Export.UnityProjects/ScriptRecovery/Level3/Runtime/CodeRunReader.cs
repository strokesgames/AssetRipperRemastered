using Iced.Intel;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Decodes the code of runtime functions run by run and keeps the result.
/// </summary>
/// <remarks>
/// Safe to share between threads.
/// </remarks>
internal sealed class CodeRunReader
{
	private const int MaximumInstructions = 64;
	private const int MaximumInstructionLength = 15;

	/// <summary>
	/// The number of bytes that are read at first. Nearly all runs are shorter.
	/// </summary>
	private const int UsualLength = 112;

	private readonly ConcurrentDictionary<ulong, CodeRun> runs = new();
	private readonly INativeImage image;

	public CodeRunReader(INativeImage image)
	{
		this.image = image;
	}

	/// <summary>
	/// The run that starts at an address.
	/// </summary>
	public CodeRun Read(ulong address)
	{
		return runs.GetOrAdd(address, Decode);
	}

	private CodeRun Decode(ulong address)
	{
		if (!image.IsExecutable(address))
		{
			return new CodeRun([], CodeRunEnd.Unreadable, address);
		}
		return Decode(address, UsualLength) ?? Decode(address, MaximumInstructions * MaximumInstructionLength)!;
	}

	/// <summary>
	/// Decodes a run in a number of bytes, or returns null if they may not be enough.
	/// </summary>
	private CodeRun? Decode(ulong address, int length)
	{
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(image.ReadAvailable(address, length)));
		decoder.IP = address;
		ImmutableArray<Instruction>.Builder instructions = ImmutableArray.CreateBuilder<Instruction>();
		while (instructions.Count < MaximumInstructions)
		{
			if (length < MaximumInstructions * MaximumInstructionLength && decoder.IP - address > (ulong)(length - MaximumInstructionLength))
			{
				return null;
			}
			decoder.Decode(out Instruction instruction);
			if (instruction.IsInvalid)
			{
				return new CodeRun(instructions.ToImmutable(), CodeRunEnd.Unreadable, instruction.IP);
			}
			instructions.Add(instruction);
			CodeRunEnd end = GetEnd(instruction);
			if (end is not CodeRunEnd.Continues)
			{
				return new CodeRun(instructions.ToImmutable(), end, instruction.NextIP);
			}
		}
		return new CodeRun(instructions.ToImmutable(), CodeRunEnd.Continues, decoder.IP);
	}

	private static CodeRunEnd GetEnd(in Instruction instruction)
	{
		switch (instruction.FlowControl)
		{
			case FlowControl.Next:
				return CodeRunEnd.Continues;
			case FlowControl.Return:
				return CodeRunEnd.Return;
			case FlowControl.UnconditionalBranch:
				return instruction.Op0Kind is OpKind.NearBranch64 ? CodeRunEnd.Jump : CodeRunEnd.ComputedJump;
			case FlowControl.IndirectBranch:
				return instruction.IsIPRelativeMemoryOperand ? CodeRunEnd.JumpThroughPointer : CodeRunEnd.ComputedJump;
			case FlowControl.ConditionalBranch:
				return CodeRunEnd.ConditionalJump;
			case FlowControl.Call:
				return instruction.Op0Kind is OpKind.NearBranch64 ? CodeRunEnd.Call : CodeRunEnd.ComputedCall;
			case FlowControl.IndirectCall:
				return instruction.IsIPRelativeMemoryOperand ? CodeRunEnd.CallThroughPointer : CodeRunEnd.ComputedCall;
			case FlowControl.Interrupt:
				// Interrupt 0x29 is the instant end of a Windows program. Others, such as system calls, come back.
				return instruction.Mnemonic is Mnemonic.Int3 || (instruction.Mnemonic is Mnemonic.Int && instruction.Immediate8 == 0x29)
					? CodeRunEnd.Trap
					: CodeRunEnd.ComputedCall;
			case FlowControl.Exception:
				return CodeRunEnd.Trap;
			default:
				return CodeRunEnd.ComputedCall;
		}
	}
}
