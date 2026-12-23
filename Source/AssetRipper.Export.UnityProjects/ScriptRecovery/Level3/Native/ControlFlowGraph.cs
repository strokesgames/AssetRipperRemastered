using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;
using System.Collections.Immutable;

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
	/// <summary>
	/// The address of the first copy of another function. No binary has code there.
	/// </summary>
	private const ulong FirstCopy = 0x4000_0000_0000_0000;
	private const ulong CopyDistance = 0x1_0000_0000;
	private const int MaximumDepth = 4;

	private readonly SortedDictionary<ulong, NativeBlock> blocks = [];
	private readonly Dictionary<ulong, StubReason> problems = [];
	private readonly MethodCode code;
	private readonly IReadOnlyDictionary<ulong, ImmutableArray<ulong>> jumpTables;
	private readonly InstructionReader[] readers;
	private readonly ImmutableArray<CodeRange> ranges;
	private readonly Func<ulong, bool> isFunction;
	private readonly Func<ulong, bool> neverReturns;
	private readonly Func<ulong, ControlFlowGraph?>? findInlined;
	private readonly HashSet<ulong> copied = [];
	private readonly List<NativeInstruction> inlinedCalls = [];

	/// <summary>
	/// The address of the first instruction of the method.
	/// </summary>
	public ulong Address => code.Address;

	/// <summary>
	/// The blocks by the address of their first instruction, in the order of the addresses.
	/// </summary>
	public IReadOnlyCollection<NativeBlock> Blocks => blocks.Values;

	/// <summary>
	/// Where the exceptions go that are thrown in the method, or null if all of them leave it.
	/// </summary>
	public FunctionHandlers? Handlers => code.Handlers;

	/// <summary>
	/// The calls that can throw in the code that the last branch has left out, if the method has handlers.
	/// </summary>
	public List<ThrowSite> ThrowSites { get; } = [];

	/// <summary>
	/// Decodes a method.
	/// </summary>
	/// <param name="code">The code.</param>
	/// <param name="limits">The limits.</param>
	/// <param name="isFunction">
	/// Whether another function is known to start at an address. It decides about jumps in code whose end is not known.
	/// </param>
	/// <param name="neverReturns">Whether a called function certainly does not return, so that nothing after the call is reached.</param>
	/// <param name="jumpTables">The targets of computed jumps, by the address of the jump.</param>
	/// <param name="findInlined">The code that takes the place of a call of a function, or null if the call stays.</param>
	/// <exception cref="StubException">
	/// The method has too many instructions, or some of them overlap, or it has no unwind information although it needs some.
	/// </exception>
	public ControlFlowGraph(MethodCode code, EngineLimits limits, Func<ulong, bool> isFunction, Func<ulong, bool> neverReturns,
		IReadOnlyDictionary<ulong, ImmutableArray<ulong>>? jumpTables = null, Func<ulong, ControlFlowGraph?>? findInlined = null)
	{
		this.jumpTables = jumpTables ?? ImmutableDictionary<ulong, ImmutableArray<ulong>>.Empty;
		this.code = code;
		this.isFunction = isFunction;
		this.neverReturns = neverReturns;
		this.findInlined = findInlined;
		ImmutableArray<HandlerPart> parts = code.Handlers?.Parts ?? [];
		readers = [.. code.Bytes.Select((b, i) => InstructionReader.Create(code.Processor, b, code.Ranges[i].Start)), .. parts.Select(p => new MovedInstructionReader(code.Processor, p))];
		ranges = [.. code.Ranges, .. parts.Select(p => new CodeRange(p.Range.Start + p.Distance, p.Range.Length))];
		int size = 0;
		foreach (ImmutableArray<byte> bytes in code.Bytes)
		{
			size += bytes.Length;
		}
		// An instruction has four bytes on average.
		int capacity = int.Min(size, limits.Instructions * 4) / 4;
		List<NativeInstruction> instructions = new(capacity);
		HashSet<ulong> decoded = new(capacity);
		HashSet<ulong> leaders = [code.Address];
		Stack<ulong> pending = new([code.Address]);
		foreach (NativeHandler handler in code.Handlers?.GetUsed() ?? [])
		{
			foreach (ulong start in handler.Frame is { } frame ? frame.Continuations.Append(handler.Address) : [handler.Address])
			{
				leaders.Add(start);
				pending.Push(start);
			}
		}
		while (pending.TryPop(out ulong address))
		{
			while (!decoded.Contains(address) && TryDecode(address, out NativeInstruction? instruction))
			{
				if (instructions.Count >= limits.Instructions)
				{
					throw new StubException(StubReason.CodeSizeLimit);
				}
				if (!code.IsExact && !instruction.CanBeInLeaf)
				{
					// The information is missing, and with it perhaps a handler.
					throw new StubException(StubReason.UnknownUnwindInformation, "not a leaf function");
				}
				decoded.Add(address);
				address = instruction.NextIP;
				if (TryInline(instruction, instructions, leaders, limits, 0))
				{
					pending.Push(address);
					break;
				}
				instructions.Add(instruction);
				if (TryGetInnerTarget(instruction, out ulong target))
				{
					leaders.Add(target);
					pending.Push(target);
				}
				foreach (ulong tableTarget in GetTableTargets(instruction))
				{
					leaders.Add(tableTarget);
					pending.Push(tableTarget);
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
	/// Notes a call that can throw in code that is left out.
	/// </summary>
	/// <param name="call">The call.</param>
	/// <param name="state">The state right before it, which is copied.</param>
	public void NoteThrow(NativeInstruction call, NativeState state)
	{
		if (Handlers is not null)
		{
			ThrowSites.Add(new ThrowSite(call, state.Clone()));
		}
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
		return FindRange(address) >= 0 || copied.Contains(address);
	}

	/// <summary>
	/// The address a jump leads to if that is part of the method. A jump to anywhere else leaves the method.
	/// </summary>
	public bool TryGetInnerTarget(NativeInstruction jump, out ulong target)
	{
		target = 0;
		if (jump.FlowControl is not (FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch) || !jump.HasTarget)
		{
			return false;
		}
		target = jump.NearBranchTarget;
		return copied.Contains(target) || FindRange(target) >= 0 && (code.IsExact || target == code.Address || !isFunction(target));
	}

	/// <summary>
	/// The instruction of the method itself that has led to an instruction: the call that was replaced if the instruction is in the copy of a
	/// function, otherwise the instruction.
	/// </summary>
	public NativeInstruction FindOuterCall(NativeInstruction instruction)
	{
		while (instruction.IP >= FirstCopy && (instruction.IP - FirstCopy) / CopyDistance is var number && number < (ulong)inlinedCalls.Count)
		{
			instruction = inlinedCalls[(int)number];
		}
		return instruction;
	}

	/// <summary>
	/// Puts the code of a function in the place of its call, or returns false if the call stays.
	/// </summary>
	private bool TryInline(NativeInstruction call, List<NativeInstruction> instructions, HashSet<ulong> leaders, EngineLimits limits, int depth)
	{
		if (depth == MaximumDepth || call.FlowControl is not FlowControl.Call || !call.HasTarget || findInlined?.Invoke(call.NearBranchTarget) is not { } function)
		{
			return false;
		}
		ulong start = FirstCopy + ((ulong)inlinedCalls.Count * CopyDistance);
		inlinedCalls.Add(call);
		instructions.AddRange(InlinedCode.Enter(call, function, start));
		leaders.Add(call.NextIP);
		leaders.UnionWith(InlinedCode.GetBlocks(function, start));
		foreach (NativeInstruction instruction in InlinedCode.Copy(function, start, call.NextIP))
		{
			copied.Add(instruction.IP);
			if (TryInline(instruction, instructions, leaders, limits, depth + 1))
			{
				continue;
			}
			instructions.Add(instruction);
			if (instructions.Count >= limits.Instructions)
			{
				throw new StubException(StubReason.CodeSizeLimit);
			}
		}
		return true;
	}

	private bool TryDecode(ulong address, [NotNullWhen(true)] out NativeInstruction? instruction)
	{
		int range = FindRange(address);
		if (range < 0)
		{
			instruction = null;
			problems[address] = StubReason.JumpOutOfMethod;
			return false;
		}
		instruction = readers[range].Read(address);
		if (instruction is null)
		{
			problems[address] = StubReason.UndecodableCode;
			return false;
		}
		return true;
	}

	private int FindRange(ulong address)
	{
		for (int i = 0; i < ranges.Length; i++)
		{
			if (ranges[i].Contains(address))
			{
				return i;
			}
		}
		return -1;
	}

	/// <summary>
	/// The targets of a computed jump, or an empty array if they are not known or if the instruction is something else.
	/// </summary>
	public ImmutableArray<ulong> GetTableTargets(NativeInstruction jump)
	{
		return jump.FlowControl is FlowControl.IndirectBranch && jumpTables.TryGetValue(jump.IP, out ImmutableArray<ulong> targets) ? targets : [];
	}

	/// <summary>
	/// Whether the instruction behind another one is not reached from there: after a jump, a return and a call that never comes back.
	/// </summary>
	public bool IsEnd(NativeInstruction instruction)
	{
		return instruction.FlowControl switch
		{
			FlowControl.Next or FlowControl.ConditionalBranch or FlowControl.IndirectCall => false,
			FlowControl.Call => instruction.HasTarget && neverReturns(instruction.NearBranchTarget),
			_ => true,
		};
	}

	private void CreateBlocks(List<NativeInstruction> instructions, HashSet<ulong> leaders)
	{
		ImmutableArray<NativeInstruction>.Builder current = ImmutableArray.CreateBuilder<NativeInstruction>();
		foreach (NativeInstruction instruction in instructions)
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

	private void AddBlock(ImmutableArray<NativeInstruction>.Builder instructions)
	{
		if (instructions.Count > 0)
		{
			blocks.Add(instructions[0].IP, new NativeBlock(instructions.ToImmutable()));
			instructions.Clear();
		}
	}
}
