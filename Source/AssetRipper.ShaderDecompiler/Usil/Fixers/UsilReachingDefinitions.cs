namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Finds, for every read of a temporary register component, the writes that can reach it.
/// </summary>
/// <remarks>
/// USIL control flow is structured (if, loop, switch), so the analysis walks the instructions in order: branches are
/// analyzed separately and merged at their end, loops are repeated until the state at their head stops changing, and
/// break, continue and return end their path. A definition is identified by its instruction index and component,
/// <c>index * 4 + component</c>.
/// </remarks>
internal sealed class UsilReachingDefinitions
{
	private readonly List<UsilInstruction> instructions;
	private readonly int[] ends;
	private readonly int[] elses;
	private readonly Dictionary<UsilOperand, HashSet<int>[]> uses = new(ReferenceEqualityComparer.Instance);

	private UsilReachingDefinitions(List<UsilInstruction> instructions)
	{
		this.instructions = instructions;
		ends = new int[instructions.Count];
		elses = new int[instructions.Count];
	}

	/// <summary>
	/// The definitions that reach each component of each temporary register read, by operand.
	/// </summary>
	public IReadOnlyDictionary<UsilOperand, HashSet<int>[]> Uses => uses;

	/// <summary>
	/// Analyzes <paramref name="instructions"/>.
	/// </summary>
	/// <returns>The analysis, or null when the control flow is not properly nested.</returns>
	public static UsilReachingDefinitions? Analyze(List<UsilInstruction> instructions)
	{
		UsilReachingDefinitions analysis = new(instructions);
		if (!analysis.MatchBlocks())
		{
			return null;
		}
		analysis.Process(0, instructions.Count, [], []);
		return analysis;
	}

	/// <summary>
	/// The definition ID of a destination component.
	/// </summary>
	public static int GetDefinition(int instructionIndex, int component)
	{
		return instructionIndex * 4 + (component & 3);
	}

	/// <summary>
	/// An enclosing loop or switch, with the states that leave it through break and continue.
	/// </summary>
	private sealed class Frame(bool isLoop, Dictionary<int, HashSet<int>>? entry)
	{
		public bool IsLoop { get; } = isLoop;
		public Dictionary<int, HashSet<int>>? Entry { get; } = entry;
		public bool HasDefault { get; set; }
		public List<Dictionary<int, HashSet<int>>?> Breaks { get; } = [];
		public List<Dictionary<int, HashSet<int>>?> Continues { get; } = [];
	}

	private bool MatchBlocks()
	{
		Stack<int> open = new();
		for (int i = 0; i < instructions.Count; i++)
		{
			elses[i] = -1;
			ends[i] = -1;
			switch (instructions[i].InstructionType)
			{
				case UsilInstructionType.IfTrue:
				case UsilInstructionType.IfFalse:
				case UsilInstructionType.Loop:
				case UsilInstructionType.Switch:
					open.Push(i);
					break;
				case UsilInstructionType.Else:
					if (open.Count == 0 || !IsIf(instructions[open.Peek()].InstructionType) || elses[open.Peek()] >= 0)
					{
						return false;
					}
					elses[open.Peek()] = i;
					break;
				case UsilInstructionType.EndIf:
					if (open.Count == 0 || !IsIf(instructions[open.Peek()].InstructionType))
					{
						return false;
					}
					ends[open.Pop()] = i;
					break;
				case UsilInstructionType.EndLoop:
					if (open.Count == 0 || instructions[open.Peek()].InstructionType != UsilInstructionType.Loop)
					{
						return false;
					}
					ends[open.Pop()] = i;
					break;
				case UsilInstructionType.EndSwitch:
					if (open.Count == 0 || instructions[open.Peek()].InstructionType != UsilInstructionType.Switch)
					{
						return false;
					}
					ends[open.Pop()] = i;
					break;
				case UsilInstructionType.ForLoop:
					return false;
			}
		}
		return open.Count == 0;

		static bool IsIf(UsilInstructionType type)
		{
			return type is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse;
		}
	}

	/// <summary>
	/// Analyzes the instructions from <paramref name="start"/> to before <paramref name="end"/>.
	/// </summary>
	/// <param name="start">The first instruction.</param>
	/// <param name="end">The instruction after the last.</param>
	/// <param name="state">The definitions reaching each register component (register * 4 + component), or null when the code is unreachable.</param>
	/// <param name="frames">The enclosing loops and switches, innermost last.</param>
	/// <returns>The state after the last instruction.</returns>
	private Dictionary<int, HashSet<int>>? Process(int start, int end, Dictionary<int, HashSet<int>>? state, List<Frame> frames)
	{
		for (int i = start; i < end; i++)
		{
			UsilInstruction instruction = instructions[i];
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.IfTrue:
				case UsilInstructionType.IfFalse:
					{
						RecordUses(instruction, state);
						int elseIndex = elses[i];
						int endIndex = ends[i];
						Dictionary<int, HashSet<int>>? thenState = Process(i + 1, elseIndex >= 0 ? elseIndex : endIndex, Copy(state), frames);
						Dictionary<int, HashSet<int>>? elseState = elseIndex >= 0 ? Process(elseIndex + 1, endIndex, Copy(state), frames) : state;
						state = Merge(thenState, elseState);
						i = endIndex;
					}
					break;
				case UsilInstructionType.Loop:
					{
						int endIndex = ends[i];
						Dictionary<int, HashSet<int>>? head = Copy(state);
						while (true)
						{
							Frame frame = new(true, null);
							frames.Add(frame);
							Dictionary<int, HashSet<int>>? bodyEnd = Process(i + 1, endIndex, Copy(head), frames);
							frames.RemoveAt(frames.Count - 1);
							Dictionary<int, HashSet<int>>? next = Merge(Copy(head), bodyEnd);
							foreach (Dictionary<int, HashSet<int>>? continued in frame.Continues)
							{
								next = Merge(next, continued);
							}
							if (AreEqual(next, head))
							{
								state = null;
								foreach (Dictionary<int, HashSet<int>>? exit in frame.Breaks)
								{
									state = Merge(state, exit);
								}
								break;
							}
							head = next;
						}
						i = endIndex;
					}
					break;
				case UsilInstructionType.Switch:
					{
						RecordUses(instruction, state);
						int endIndex = ends[i];
						Frame frame = new(false, Copy(state));
						frames.Add(frame);
						Dictionary<int, HashSet<int>>? bodyEnd = Process(i + 1, endIndex, null, frames);
						frames.RemoveAt(frames.Count - 1);
						state = bodyEnd;
						foreach (Dictionary<int, HashSet<int>>? exit in frame.Breaks)
						{
							state = Merge(state, exit);
						}
						if (!frame.HasDefault)
						{
							state = Merge(state, frame.Entry);
						}
						i = endIndex;
					}
					break;
				case UsilInstructionType.Case:
				case UsilInstructionType.Default:
					{
						Frame? frame = frames.LastOrDefault(f => !f.IsLoop);
						if (frame is not null)
						{
							state = Merge(state, Copy(frame.Entry));
							frame.HasDefault |= instruction.InstructionType == UsilInstructionType.Default;
						}
					}
					break;
				case UsilInstructionType.Break:
					if (frames.Count > 0)
					{
						frames[^1].Breaks.Add(state);
					}
					state = null;
					break;
				case UsilInstructionType.Continue:
					{
						Frame? loop = frames.LastOrDefault(f => f.IsLoop);
						loop?.Continues.Add(state);
						state = null;
					}
					break;
				case UsilInstructionType.Return:
					state = null;
					break;
				default:
					RecordUses(instruction, state);
					if (state is not null && instruction.DestOperand is { OperandType: UsilOperandType.TempRegister } dest)
					{
						foreach (int component in dest.Mask)
						{
							state[Key(dest.RegisterIndex, component)] = [GetDefinition(i, component)];
						}
					}
					break;
			}
		}
		return state;
	}

	private void RecordUses(UsilInstruction instruction, Dictionary<int, HashSet<int>>? state)
	{
		if (instruction.DestOperand?.ArrayRelative is { } destRelative)
		{
			RecordUse(destRelative, state);
		}
		foreach (UsilOperand source in instruction.SrcOperands)
		{
			RecordUse(source, state);
		}
	}

	private void RecordUse(UsilOperand operand, Dictionary<int, HashSet<int>>? state)
	{
		if (operand.ArrayRelative is not null)
		{
			RecordUse(operand.ArrayRelative, state);
		}
		foreach (UsilOperand child in operand.Children)
		{
			RecordUse(child, state);
		}
		if (operand.OperandType != UsilOperandType.TempRegister)
		{
			return;
		}
		if (!uses.TryGetValue(operand, out HashSet<int>[]? lanes))
		{
			lanes = new HashSet<int>[operand.Mask.Length];
			for (int i = 0; i < lanes.Length; i++)
			{
				lanes[i] = [];
			}
			uses.Add(operand, lanes);
		}
		if (state is null)
		{
			return;
		}
		for (int i = 0; i < operand.Mask.Length; i++)
		{
			if (state.TryGetValue(Key(operand.RegisterIndex, operand.Mask[i]), out HashSet<int>? definitions))
			{
				lanes[i].UnionWith(definitions);
			}
		}
	}

	private static int Key(int register, int component)
	{
		return register * 4 + (component & 3);
	}

	private static Dictionary<int, HashSet<int>>? Copy(Dictionary<int, HashSet<int>>? state)
	{
		if (state is null)
		{
			return null;
		}
		Dictionary<int, HashSet<int>> copy = new(state.Count);
		foreach ((int key, HashSet<int> definitions) in state)
		{
			copy.Add(key, [.. definitions]);
		}
		return copy;
	}

	/// <summary>
	/// The union of two states; null (unreachable) is the identity. The result may reuse <paramref name="first"/>.
	/// </summary>
	private static Dictionary<int, HashSet<int>>? Merge(Dictionary<int, HashSet<int>>? first, Dictionary<int, HashSet<int>>? second)
	{
		if (first is null)
		{
			return Copy(second);
		}
		if (second is null)
		{
			return first;
		}
		foreach ((int key, HashSet<int> definitions) in second)
		{
			if (first.TryGetValue(key, out HashSet<int>? existing))
			{
				existing.UnionWith(definitions);
			}
			else
			{
				first.Add(key, [.. definitions]);
			}
		}
		return first;
	}

	private static bool AreEqual(Dictionary<int, HashSet<int>>? first, Dictionary<int, HashSet<int>>? second)
	{
		if (first is null || second is null)
		{
			return first is null && second is null;
		}
		if (first.Count != second.Count)
		{
			return false;
		}
		foreach ((int key, HashSet<int> definitions) in first)
		{
			if (!second.TryGetValue(key, out HashSet<int>? other) || !definitions.SetEquals(other))
			{
				return false;
			}
		}
		return true;
	}
}
