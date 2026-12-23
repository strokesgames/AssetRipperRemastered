using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using Iced.Intel;
using System.Buffers.Binary;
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

	/// <summary>
	/// How many runs are kept. Most are read a few times in a row while somebody finds out what a function does.
	/// </summary>
	private const int MaximumRuns = 8192;

	private const int MaximumInstructionLength = 15;

	/// <summary>
	/// The number of bytes that are read at first. Nearly all runs are shorter.
	/// </summary>
	private const int UsualLength = 112;

	private readonly RecentAnswers<ulong, CodeRun> runs = new(MaximumRuns);
	private readonly INativeImage image;

	/// <summary>
	/// The image that contains the code.
	/// </summary>
	public INativeImage Image => image;

	public CodeRunReader(INativeImage image)
	{
		this.image = image;
	}

	/// <summary>
	/// The run that starts at an address.
	/// </summary>
	public CodeRun Read(ulong address)
	{
		return runs.TryGet(address, out CodeRun? run) ? run : runs.Add(address, Decode(address));
	}

	private CodeRun Decode(ulong address)
	{
		if (!image.IsExecutable(address))
		{
			return new CodeRun([], CodeRunEnd.Unreadable, address);
		}
		if (image.Platform.GetProcessor() is NativeProcessor.Arm64)
		{
			return DecodeArm64(address);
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
		ImmutableArray<NativeInstruction>.Builder instructions = ImmutableArray.CreateBuilder<NativeInstruction>();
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
			instructions.Add(new X86Instruction(instruction));
			CodeRunEnd end = GetEnd(instruction);
			if (end is not CodeRunEnd.Continues)
			{
				return new CodeRun(instructions.ToImmutable(), end, instruction.NextIP, instruction.IsIPRelativeMemoryOperand ? instruction.IPRelativeMemoryAddress : 0);
			}
		}
		return new CodeRun(instructions.ToImmutable(), CodeRunEnd.Continues, decoder.IP);
	}

	/// <summary>
	/// Decodes a run of ARM64 code.
	/// </summary>
	private CodeRun DecodeArm64(ulong address)
	{
		byte[] bytes = image.ReadAvailable(address, MaximumInstructions * Arm64Code.Size);
		ImmutableArray<NativeInstruction>.Builder instructions = ImmutableArray.CreateBuilder<NativeInstruction>();
		for (int offset = 0; offset + Arm64Code.Size <= bytes.Length; offset += Arm64Code.Size)
		{
			Arm64Instruction instruction = new(Arm64Code.Decode(address + (ulong)offset, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset))));
			instructions.Add(instruction);
			CodeRunEnd? end = instruction.FlowControl switch
			{
				FlowControl.Next => null,
				FlowControl.Return => instruction.IsPlainReturn ? CodeRunEnd.Return : CodeRunEnd.ComputedJump,
				FlowControl.UnconditionalBranch => CodeRunEnd.Jump,
				FlowControl.ConditionalBranch => CodeRunEnd.ConditionalJump,
				FlowControl.IndirectBranch => CodeRunEnd.ComputedJump,
				FlowControl.Call => CodeRunEnd.Call,
				FlowControl.Exception => CodeRunEnd.Trap,
				_ => CodeRunEnd.ComputedCall,
			};
			if (end is { } found)
			{
				ulong? pointer = found is CodeRunEnd.ComputedJump ? Arm64ImportStub.FindPointer(instructions) : null;
				return new CodeRun(instructions.ToImmutable(), pointer is null ? found : CodeRunEnd.JumpThroughPointer, instruction.NextIP, pointer ?? 0);
			}
		}
		CodeRunEnd cut = instructions.Count == MaximumInstructions ? CodeRunEnd.Continues : CodeRunEnd.Unreadable;
		return new CodeRun(instructions.ToImmutable(), cut, address + (ulong)(instructions.Count * Arm64Code.Size));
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
