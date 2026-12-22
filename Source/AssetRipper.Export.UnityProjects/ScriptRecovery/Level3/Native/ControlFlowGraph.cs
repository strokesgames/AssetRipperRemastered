using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// All instructions of a method that can be reached from its entry, divided into blocks.
/// </summary>
/// <remarks>
/// Code that cannot be decoded or that lies outside the method is only a problem for a way that leads there, so it is reported when
/// somebody asks for the block at that address. Instructions that overlap are a problem for the whole method.
/// </remarks>
internal sealed class ControlFlowGraph
{
	private readonly SortedDictionary<ulong, NativeBlock> blocks = [];
	private readonly Dictionary<ulong, StubReason> problems = [];
	private readonly MethodCode code;
	private readonly ByteArrayCodeReader[] readers;
	private readonly Decoder[] decoders;
	private readonly Func<ulong, bool> isFunction;
	private readonly Func<ulong, bool> neverReturns;

	/// <summary>
	/// The address of the first instruction of the method.
	/// </summary>
	public ulong Address => code.Address;

	/// <summary>
	/// The blocks by the address of their first instruction, in the order of the addresses.
	/// </summary>
	public IReadOnlyCollection<NativeBlock> Blocks => blocks.Values;

	/// <summary>
	/// Decodes a method.
	/// </summary>
	/// <param name="code">The code.</param>
	/// <param name="limits">The limits.</param>
	/// <param name="isFunction">
	/// Whether another function is known to start at an address. It decides about jumps in code whose end is not known.
	/// </param>
	/// <param name="neverReturns">Whether a called function certainly does not return, so that nothing after the call is reached.</param>
	/// <exception cref="StubException">
	/// The method has too many instructions, or some of them overlap, or it has no unwind information although it needs some.
	/// </exception>
	public ControlFlowGraph(MethodCode code, EngineLimits limits, Func<ulong, bool> isFunction, Func<ulong, bool> neverReturns)
	{
		this.code = code;
		this.isFunction = isFunction;
		this.neverReturns = neverReturns;
		readers = [.. code.Bytes.Select(b => new ByteArrayCodeReader(ImmutableCollectionsMarshal.AsArray(b) ?? []))];
		decoders = [.. readers.Select(r => Decoder.Create(64, r))];
		List<Instruction> instructions = [];
		HashSet<ulong> decoded = [];
		HashSet<ulong> leaders = [code.Address];
		Stack<ulong> pending = new([code.Address]);
		while (pending.TryPop(out ulong address))
		{
			while (!decoded.Contains(address) && TryDecode(address, out Instruction instruction))
			{
				if (instructions.Count >= limits.Instructions)
				{
					throw new StubException(StubReason.CodeSizeLimit);
				}
				if (!code.IsExact && !LeafFunctions.CanContain(instruction))
				{
					// The information is missing, and with it perhaps a handler.
					throw new StubException(StubReason.UnknownUnwindInformation, "not a leaf function");
				}
				instructions.Add(instruction);
				decoded.Add(address);
				address = instruction.NextIP;
				if (TryGetInnerTarget(instruction, out ulong target))
				{
					leaders.Add(target);
					pending.Push(target);
				}
				if (instruction.FlowControl is FlowControl.ConditionalBranch)
				{
					leaders.Add(address);
				}
				if (IsEnd(instruction))
				{
					break;
				}
			}
		}
		instructions.Sort((a, b) => a.IP.CompareTo(b.IP));
		CreateBlocks(instructions, leaders);
	}

	/// <summary>
	/// The block that starts at an address, or the rest of a block from an instruction in the middle of it.
	/// </summary>
	/// <exception cref="StubException">There is no code of this method at the address, or it does not decode.</exception>
	public NativeBlock GetBlock(ulong address)
	{
		if (blocks.TryGetValue(address, out NativeBlock? block))
		{
			return block;
		}
		foreach (NativeBlock other in blocks.Values)
		{
			if (address > other.Address && address < other.End && other.Instructions.Any(i => i.IP == address))
			{
				return new NativeBlock([.. other.Instructions.SkipWhile(i => i.IP != address)]);
			}
		}
		throw new StubException(problems.GetValueOrDefault(address, StubReason.JumpOutOfMethod));
	}

	/// <summary>
	/// The block that starts at an address, or null if there is none.
	/// </summary>
	public NativeBlock? FindBlock(ulong address)
	{
		return blocks.GetValueOrDefault(address);
	}

	/// <summary>
	/// Whether an address is in the method.
	/// </summary>
	public bool Contains(ulong address)
	{
		return FindRange(address) >= 0;
	}

	/// <summary>
	/// The address a jump leads to if that is part of the method. A jump to anywhere else leaves the method.
	/// </summary>
	public bool TryGetInnerTarget(in Instruction jump, out ulong target)
	{
		target = 0;
		if (jump.FlowControl is not (FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch) || jump.Op0Kind is not OpKind.NearBranch64)
		{
			return false;
		}
		target = jump.NearBranchTarget;
		return FindRange(target) >= 0 && (code.IsExact || target == code.Address || !isFunction(target));
	}

	private bool TryDecode(ulong address, out Instruction instruction)
	{
		int range = FindRange(address);
		if (range < 0)
		{
			instruction = default;
			problems[address] = StubReason.JumpOutOfMethod;
			return false;
		}
		readers[range].Position = (int)(address - code.Ranges[range].Start);
		decoders[range].IP = address;
		decoders[range].Decode(out instruction);
		if (instruction.IsInvalid)
		{
			problems[address] = StubReason.UndecodableCode;
			return false;
		}
		return true;
	}

	private int FindRange(ulong address)
	{
		for (int i = 0; i < code.Ranges.Length; i++)
		{
			if (code.Ranges[i].Contains(address))
			{
				return i;
			}
		}
		return -1;
	}

	/// <summary>
	/// Whether the instruction behind another one is not reached from there: after a jump, a return and a call that never comes back.
	/// </summary>
	public bool IsEnd(in Instruction instruction)
	{
		return instruction.FlowControl switch
		{
			FlowControl.Next or FlowControl.ConditionalBranch or FlowControl.IndirectCall => false,
			FlowControl.Call => instruction.Op0Kind is OpKind.NearBranch64 && neverReturns(instruction.NearBranchTarget),
			_ => true,
		};
	}

	private void CreateBlocks(List<Instruction> instructions, HashSet<ulong> leaders)
	{
		ImmutableArray<Instruction>.Builder current = ImmutableArray.CreateBuilder<Instruction>();
		foreach (Instruction instruction in instructions)
		{
			ulong address = instruction.IP;
			if (current.Count > 0)
			{
				ulong end = current[^1].NextIP;
				if (address < end)
				{
					throw new StubException(StubReason.UndecodableCode, "overlapping instructions");
				}
				bool isConnected = address == end && !leaders.Contains(address)
					&& current[^1].FlowControl is FlowControl.Next or FlowControl.Call or FlowControl.IndirectCall;
				if (!isConnected)
				{
					AddBlock(current);
				}
			}
			current.Add(instruction);
		}
		AddBlock(current);
	}

	private void AddBlock(ImmutableArray<Instruction>.Builder instructions)
	{
		if (instructions.Count > 0)
		{
			blocks.Add(instructions[0].IP, new NativeBlock(instructions.ToImmutable()));
			instructions.Clear();
		}
	}
}
