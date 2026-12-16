using AssetRipper.ShaderDecompiler.Usil.Fixers;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Definition-use chains of the temporary registers of a program, built on <see cref="UsilReachingDefinitions"/>.
/// </summary>
/// <remarks>
/// A definition is one destination component of one instruction (see <see cref="UsilReachingDefinitions.GetDefinition"/>).
/// A use is one component of one operand that reads a temporary register: a source operand of the instruction itself, or
/// an operand nested in a relative index or in the parts of a <see cref="UsilOperandType.Multiple"/> operand. The
/// readability passes only move or remove a definition when they know every read of it, so the analysis refuses programs
/// whose control flow it cannot follow and programs that share one operand object between two reads.
/// </remarks>
internal sealed class UsilDefUse
{
	private readonly List<UsilInstruction> instructions;
	private readonly UsilReachingDefinitions reaching;
	private readonly Dictionary<int, List<UsilUse>> usesByDefinition = [];
	private readonly Dictionary<UsilOperand, UsilUse[]> usesByOperand = new(ReferenceEqualityComparer.Instance);
	private readonly int[] blocks;
	private readonly bool[] compilerChosen;

	private UsilDefUse(List<UsilInstruction> instructions, UsilReachingDefinitions reaching)
	{
		this.instructions = instructions;
		this.reaching = reaching;
		blocks = new int[instructions.Count];
		compilerChosen = new bool[instructions.Count];
	}

	/// <summary>
	/// The analyzed instructions.
	/// </summary>
	public List<UsilInstruction> Instructions => instructions;

	/// <summary>
	/// Analyzes <paramref name="instructions"/>.
	/// </summary>
	/// <returns>The analysis, or null when the program cannot be analyzed safely.</returns>
	public static UsilDefUse? Analyze(List<UsilInstruction> instructions)
	{
		if (!HasDistinctOperands(instructions))
		{
			return null;
		}
		UsilReachingDefinitions? reaching = UsilReachingDefinitions.Analyze(instructions);
		if (reaching is null)
		{
			return null;
		}
		UsilDefUse analysis = new(instructions, reaching);
		analysis.Build();
		return analysis;
	}

	/// <summary>
	/// The reads of destination component <paramref name="component"/> of instruction <paramref name="index"/>.
	/// </summary>
	public IReadOnlyList<UsilUse> GetUses(int index, int component)
	{
		return usesByDefinition.TryGetValue(UsilReachingDefinitions.GetDefinition(index, component), out List<UsilUse>? uses) ? uses : [];
	}

	/// <summary>
	/// The reads of every destination component of instruction <paramref name="index"/>.
	/// </summary>
	public IEnumerable<UsilUse> GetUses(int index)
	{
		UsilOperand? dest = instructions[index].DestOperand;
		if (dest is null || dest.OperandType != UsilOperandType.TempRegister)
		{
			yield break;
		}
		foreach (int component in dest.Mask.Distinct())
		{
			foreach (UsilUse use in GetUses(index, component))
			{
				yield return use;
			}
		}
	}

	/// <summary>
	/// The definitions that reach lane <paramref name="lane"/> of the temporary register read <paramref name="operand"/>,
	/// or null when the operand is not an analyzed read.
	/// </summary>
	public HashSet<int>? GetReachingDefinitions(UsilOperand operand, int lane)
	{
		return reaching.Uses.TryGetValue(operand, out HashSet<int>[]? lanes) && lane < lanes.Length ? lanes[lane] : null;
	}

	/// <summary>
	/// Whether lane <paramref name="lane"/> of <paramref name="operand"/> is reached by exactly the definition of component
	/// <paramref name="component"/> of instruction <paramref name="index"/>.
	/// </summary>
	public bool IsOnlyDefinition(UsilOperand operand, int lane, int index, int component)
	{
		HashSet<int>? definitions = GetReachingDefinitions(operand, lane);
		return definitions is { Count: 1 } && definitions.Contains(UsilReachingDefinitions.GetDefinition(index, component));
	}

	/// <summary>
	/// Whether two temporary register reads see the same definitions in every lane, so they read the same values.
	/// </summary>
	/// <remarks>
	/// Both reads must select the same components. A lane that no definition reaches (a register read before any write)
	/// never counts as the same value.
	/// </remarks>
	public bool ReadSameValues(UsilOperand first, UsilOperand second)
	{
		if (first.Mask.Length != second.Mask.Length)
		{
			return false;
		}
		for (int lane = 0; lane < first.Mask.Length; lane++)
		{
			HashSet<int>? a = GetReachingDefinitions(first, lane);
			HashSet<int>? b = GetReachingDefinitions(second, lane);
			if (a is null || b is null || a.Count == 0 || !a.SetEquals(b))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The index of the straight-line block of instruction <paramref name="index"/>: two instructions are in the same block
	/// when no control flow instruction lies between them.
	/// </summary>
	public int GetBlock(int index)
	{
		return blocks[index];
	}

	/// <summary>
	/// Whether no instruction from <paramref name="start"/> to before <paramref name="end"/> starts a new block, so code at
	/// <paramref name="start"/> can run at <paramref name="end"/> instead.
	/// </summary>
	public bool InSameBlock(int start, int end)
	{
		return blocks[start] == blocks[end];
	}

	/// <summary>
	/// Whether instruction <paramref name="index"/> is inside an <c>if</c> or <c>else</c> that the writer writes without an
	/// attribute, where the compiler decides whether to branch or to compute both sides.
	/// </summary>
	/// <remarks>
	/// The Direct3D compiler decides that from the statements of the branch, so code in such a branch is left as it is:
	/// fewer statements can make it flatten a branch the original program kept. Branches of DXBC programs carry
	/// <c>[branch]</c> and are not affected.
	/// </remarks>
	public bool IsInCompilerChosenBranch(int index)
	{
		return compilerChosen[index];
	}

	/// <summary>
	/// Whether an instruction ends the straight-line block it is in: control flow, discard, stream output and barriers.
	/// </summary>
	public static bool IsBlockBoundary(UsilInstruction instruction)
	{
		return instruction.InstructionType is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Else
			or UsilInstructionType.EndIf or UsilInstructionType.Loop or UsilInstructionType.ForLoop or UsilInstructionType.EndLoop
			or UsilInstructionType.Break or UsilInstructionType.Continue or UsilInstructionType.Switch or UsilInstructionType.Case
			or UsilInstructionType.Default or UsilInstructionType.EndSwitch or UsilInstructionType.Return or UsilInstructionType.Discard
			or UsilInstructionType.EmitVertex or UsilInstructionType.CutPrimitive or UsilInstructionType.EmitVertexThenCut
			or UsilInstructionType.Barrier or UsilInstructionType.Comment;
	}

	private void Build()
	{
		int block = 0;
		// For each open if, loop or switch, whether it is an if the compiler may flatten.
		Stack<bool> open = new();
		int chosen = 0;
		for (int i = 0; i < instructions.Count; i++)
		{
			UsilInstruction instruction = instructions[i];
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.EndIf:
				case UsilInstructionType.EndLoop:
				case UsilInstructionType.EndSwitch:
					if (open.Count > 0 && open.Pop())
					{
						chosen--;
					}
					break;
			}
			compilerChosen[i] = chosen > 0;
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.IfTrue:
				case UsilInstructionType.IfFalse:
					bool flattenable = !instruction.IsBranch && !instruction.IsConditionalJump;
					open.Push(flattenable);
					chosen += flattenable ? 1 : 0;
					break;
				case UsilInstructionType.Loop:
				case UsilInstructionType.ForLoop:
				case UsilInstructionType.Switch:
					open.Push(false);
					break;
			}
			// A condition reads its operand before the branch, so it belongs to the block before it; the block ends after it.
			blocks[i] = block;
			if (IsBlockBoundary(instruction))
			{
				block++;
			}
			if (instruction.DestOperand?.ArrayRelative is { } destRelative)
			{
				AddUses(i, destRelative, true);
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				AddUses(i, source, false);
			}
		}
	}

	private void AddUses(int index, UsilOperand operand, bool nested)
	{
		if (operand.ArrayRelative is { } relative)
		{
			AddUses(index, relative, true);
		}
		foreach (UsilOperand child in operand.Children)
		{
			AddUses(index, child, true);
		}
		if (operand.OperandType != UsilOperandType.TempRegister || !reaching.Uses.TryGetValue(operand, out HashSet<int>[]? lanes))
		{
			return;
		}
		UsilUse[] uses = new UsilUse[operand.Mask.Length];
		for (int lane = 0; lane < operand.Mask.Length; lane++)
		{
			UsilUse use = new(index, operand, lane, nested);
			uses[lane] = use;
			foreach (int definition in lanes[lane])
			{
				if (!usesByDefinition.TryGetValue(definition, out List<UsilUse>? list))
				{
					list = [];
					usesByDefinition.Add(definition, list);
				}
				list.Add(use);
			}
		}
		usesByOperand[operand] = uses;
	}

	/// <summary>
	/// Whether every operand object appears only once in the program, so that a read is identified by its operand.
	/// </summary>
	private static bool HasDistinctOperands(List<UsilInstruction> instructions)
	{
		HashSet<UsilOperand> seen = new(ReferenceEqualityComparer.Instance);
		foreach (UsilInstruction instruction in instructions)
		{
			if (instruction.Commented)
			{
				// A commented instruction is not executed, but the reaching definitions count its write.
				return false;
			}
			if (instruction.DestOperand is { } dest && !AddAll(seen, dest))
			{
				return false;
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				if (!AddAll(seen, source))
				{
					return false;
				}
			}
		}
		return true;

		static bool AddAll(HashSet<UsilOperand> seen, UsilOperand operand)
		{
			if (!seen.Add(operand))
			{
				return false;
			}
			if (operand.ArrayRelative is { } relative && !AddAll(seen, relative))
			{
				return false;
			}
			foreach (UsilOperand child in operand.Children)
			{
				if (!AddAll(seen, child))
				{
					return false;
				}
			}
			return true;
		}
	}
}

/// <summary>
/// One component read of a temporary register.
/// </summary>
/// <param name="InstructionIndex">The instruction that reads it.</param>
/// <param name="Operand">The operand that reads it.</param>
/// <param name="Lane">The position of the component in the operand's selection.</param>
/// <param name="Nested">Whether the operand is part of another operand (a relative index or a part of a combined operand), or the relative index of the destination.</param>
internal sealed record class UsilUse(int InstructionIndex, UsilOperand Operand, int Lane, bool Nested);
