namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Collects how an iterator enters and leaves its <c>try</c> blocks, and decides whether they are the ones of a source.
/// </summary>
/// <remarks>
/// <para>
/// The state says in which block the iterator is: -1 outside of all, -3 in the first one, and so on. A block starts where the state gets its
/// number. It ends with the call of its method, and everything between belongs to it. After a value, the iterator goes on in the same
/// block. The state only says so again, which is no new start.
/// </para>
/// <para>
/// The decompiler does not tell a start from going on. If the machine code has one instruction for both, every round of a loop would enter and
/// leave the block. So that is refused.
/// </para>
/// </remarks>
internal sealed class IteratorBlocks
{
	/// <summary>
	/// The state outside of all blocks.
	/// </summary>
	public const int Outside = -1;

	private readonly Dictionary<int, int> outer = [];
	private readonly Dictionary<int, int> places = new() { [0] = Outside };
	private readonly List<(int State, int Block, bool MayEnter, int Instruction)> resumed = [];
	private readonly List<(int State, int Before, int Instruction)> unchanged = [];
	private readonly Dictionary<int, HashSet<int>> starts = [];
	private readonly HashSet<int> continuations = [];
	private readonly Dictionary<int, HashSet<int>> visited = [];
	private string? problem;

	/// <summary>
	/// The states inside of the blocks that the iterator uses, from the first one on.
	/// </summary>
	public IEnumerable<int> Used => starts.Keys.OrderDescending();

	/// <summary>
	/// The instructions that enter a block for the first time.
	/// </summary>
	public IEnumerable<int> Starts => starts.Values.Where(s => s.Count == 1).SelectMany(s => s);

	/// <summary>
	/// The states in which the iterator can wait with a value, and the block of each.
	/// </summary>
	public IReadOnlyDictionary<int, int> Places => places;

	/// <summary>
	/// Notes which block is around another one.
	/// </summary>
	public void SetOuter(int block, int around)
	{
		if (around == Outside || (around <= IteratorClass.FirstInnerState && around > block))
		{
			outer[block] = around;
		}
	}

	/// <summary>
	/// The state outside of a block.
	/// </summary>
	public int GetOuter(int block)
	{
		return outer.GetValueOrDefault(block, Outside);
	}

	/// <summary>
	/// A block and all blocks around it, from the inside to the outside. The state outside of all blocks is not one of them.
	/// </summary>
	public IEnumerable<int> GetAround(int block)
	{
		// Every block has a smaller number than the one around it, so this ends.
		for (int state = block; state != Outside; state = GetOuter(state))
		{
			yield return state;
		}
	}

	/// <summary>
	/// Notes that the iterator enters a block, or says again that it is there.
	/// </summary>
	public void Enter(int instruction, int from, int block)
	{
		if (from == block)
		{
			return;
		}
		if (!outer.TryGetValue(block, out int around) || around != from)
		{
			problem ??= $"instruction {instruction} goes from state {from} to state {block}";
			return;
		}
		AddStart(block, instruction);
	}

	/// <summary>
	/// Notes that the iterator goes on after a value.
	/// </summary>
	/// <param name="instruction">The instruction that says so.</param>
	/// <param name="state">The state in which it has waited.</param>
	/// <param name="block">The state that it has now.</param>
	/// <param name="mayEnter">Whether it can enter the block here, and need not have been in it.</param>
	public void Resume(int instruction, int state, int block, bool mayEnter)
	{
		resumed.Add((state, block, mayEnter, instruction));
	}

	/// <summary>
	/// Notes that the iterator waits with a value in a block.
	/// </summary>
	public void Yield(int instruction, int state, int block)
	{
		if (!places.TryAdd(state, block) && places[state] != block)
		{
			problem ??= $"instruction {instruction} has a value in another block than others with state {state}";
		}
	}

	/// <summary>
	/// Notes that the iterator has its next value without having said that it runs. It is still in the block of the last one.
	/// </summary>
	/// <param name="instruction">The instruction that stores the next state.</param>
	/// <param name="state">The next state.</param>
	/// <param name="before">The state in which it has waited.</param>
	public void YieldAgain(int instruction, int state, int before)
	{
		unchanged.Add((state, before, instruction));
	}

	/// <summary>
	/// Notes that an instruction runs in a block.
	/// </summary>
	public void Visit(int instruction, int block)
	{
		if (!visited.TryGetValue(instruction, out HashSet<int>? blocks))
		{
			blocks = [];
			visited.Add(instruction, blocks);
		}
		blocks.Add(block);
	}

	/// <summary>
	/// Describes the first thing that no source has, or returns null.
	/// </summary>
	public string? FindProblem()
	{
		for (int i = 0; i < unchanged.Count; i++)
		{
			// Each round finds at least the next one.
			foreach ((int state, int before, int instruction) in unchanged)
			{
				if (places.TryGetValue(before, out int block))
				{
					Yield(instruction, state, block);
				}
			}
		}
		foreach ((int state, int block, bool mayEnter, int instruction) in resumed)
		{
			if (!places.TryGetValue(state, out int place))
			{
				// Nothing ever waits in this state.
				continue;
			}
			if (place == block)
			{
				continuations.Add(instruction);
			}
			else if (mayEnter && outer.TryGetValue(block, out int around) && around == place)
			{
				AddStart(block, instruction);
			}
			else
			{
				problem ??= $"instruction {instruction} goes on in state {block} after a value in state {place}";
			}
		}
		foreach ((int block, HashSet<int> instructions) in starts)
		{
			if (instructions.Count > 1)
			{
				problem ??= $"the block with state {block} has several starts";
			}
			if (instructions.Overlaps(continuations))
			{
				problem ??= $"the block with state {block} starts where it goes on after a value";
			}
		}
		return problem ?? (visited.FirstOrDefault(v => v.Value.Count > 1) is { Value: not null } shared ? $"instruction {shared.Key} is inside and outside of a block" : null);
	}

	private void AddStart(int block, int instruction)
	{
		if (!starts.TryGetValue(block, out HashSet<int>? instructions))
		{
			instructions = [];
			starts.Add(block, instructions);
		}
		instructions.Add(instruction);
	}
}
