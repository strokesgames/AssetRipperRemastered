using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Splits the temporary registers of a program into variables, one per group of values that are written or read together.
/// </summary>
/// <remarks>
/// <para>
/// Compilers reuse a register for unrelated values once the previous value is dead. Every read is linked to the writes that
/// can reach it (<see cref="UsilReachingDefinitions"/>); a read and those writes must share a variable, and so must the
/// components of one operand, because the operand names them together. Each group that results is a web of values that
/// never meets another group of the same register, so giving it its own variable keeps every read reading exactly the
/// value it read before.
/// </para>
/// <para>
/// A write that computes a new value of a register from its old value in the same components, as an accumulation or an
/// in-place normalization does, keeps the old value's variable, so <c>v = v * s</c> stays one variable as a person would
/// write it. That is always correct, because the two values shared the register in the original program.
/// </para>
/// </remarks>
internal sealed class HlslTemporaryWebs
{
	private const int FirstOrphanNode = -1;

	private readonly Dictionary<int, int> parents = [];
	private readonly Dictionary<(UsilOperand Operand, int Lane), int> orphans = new(OperandLaneComparer.Instance);
	private readonly List<(UsilOperand Operand, int Instruction, bool IsDestination)> occurrences = [];
	private readonly Dictionary<UsilOperand, int> useNodes = new(ReferenceEqualityComparer.Instance);

	private HlslTemporaryWebs()
	{
	}

	/// <summary>
	/// The variables, in the order of their first reference.
	/// </summary>
	public List<HlslTemporaryVariable> Variables { get; } = [];

	/// <summary>
	/// The variable of each temporary register operand, by reference.
	/// </summary>
	public Dictionary<UsilOperand, HlslTemporaryVariable> Operands { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The variables that hold several values because <see cref="JoinRegisters"/> joined them.
	/// </summary>
	public HashSet<HlslTemporaryVariable> JoinedVariables { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// Joins the variables <paramref name="join"/> selects back into one variable per register, the register as the original
	/// program had it.
	/// </summary>
	public void JoinRegisters(Func<HlslTemporaryVariable, bool> join)
	{
		Dictionary<int, HlslTemporaryVariable> joined = [];
		Dictionary<HlslTemporaryVariable, HlslTemporaryVariable> replaced = new(ReferenceEqualityComparer.Instance);
		foreach (HlslTemporaryVariable variable in Variables)
		{
			if (!join(variable))
			{
				continue;
			}
			if (!joined.TryGetValue(variable.Register, out HlslTemporaryVariable? target))
			{
				joined.Add(variable.Register, variable);
				continue;
			}
			target.Lanes |= variable.Lanes;
			target.FirstReference = Math.Min(target.FirstReference, variable.FirstReference);
			target.LastReference = Math.Max(target.LastReference, variable.LastReference);
			target.Definitions.AddRange(variable.Definitions);
			target.Definitions.Sort();
			target.UsesFloatStorage |= variable.UsesFloatStorage;
			target.UsesIntegerStorage |= variable.UsesIntegerStorage;
			replaced.Add(variable, target);
			JoinedVariables.Add(target);
		}
		if (replaced.Count == 0)
		{
			return;
		}
		Variables.RemoveAll(replaced.ContainsKey);
		foreach (UsilOperand operand in Operands.Keys.ToList())
		{
			if (replaced.TryGetValue(Operands[operand], out HlslTemporaryVariable? target))
			{
				Operands[operand] = target;
			}
		}
	}

	/// <summary>
	/// Splits the temporary registers of <paramref name="instructions"/>.
	/// </summary>
	/// <returns>The variables, or null when the control flow or an operand cannot be analyzed; the registers then keep their names.</returns>
	public static HlslTemporaryWebs? Analyze(List<UsilInstruction> instructions)
	{
		UsilReachingDefinitions? definitions = UsilReachingDefinitions.Analyze(instructions);
		if (definitions is null)
		{
			return null;
		}
		HlslTemporaryWebs webs = new();
		return webs.Build(instructions, definitions) ? webs : null;
	}

	private bool Build(List<UsilInstruction> instructions, UsilReachingDefinitions definitions)
	{
		for (int index = 0; index < instructions.Count; index++)
		{
			UsilInstruction instruction = instructions[index];
			if (instruction.DestOperand is { } dest && !Collect(dest, index, true))
			{
				return false;
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				if (!Collect(source, index, false))
				{
					return false;
				}
			}
		}

		foreach ((UsilOperand operand, int instruction, bool isDestination) in occurrences)
		{
			int first = int.MinValue;
			for (int lane = 0; lane < operand.Mask.Length; lane++)
			{
				int node;
				if (isDestination)
				{
					node = UsilReachingDefinitions.GetDefinition(instruction, operand.Mask[lane]);
				}
				else if (definitions.Uses.TryGetValue(operand, out HashSet<int>[]? lanes) && lanes[lane].Count > 0)
				{
					node = lanes[lane].First();
					foreach (int definition in lanes[lane])
					{
						Union(definition, node);
					}
				}
				else
				{
					node = GetOrphan(operand, lane);
				}
				if (first == int.MinValue)
				{
					first = node;
				}
				else
				{
					Union(node, first);
				}
			}
			if (!isDestination)
			{
				useNodes[operand] = first;
			}
		}

		MergeUpdates(instructions);
		return CreateVariables();
	}

	/// <summary>
	/// Records every temporary register operand in <paramref name="operand"/>, including indices and parts.
	/// </summary>
	/// <returns>False when a temporary register is used in a way the variables cannot express.</returns>
	private bool Collect(UsilOperand operand, int instruction, bool isDestination)
	{
		if (operand.ArrayRelative is not null && !Collect(operand.ArrayRelative, instruction, false))
		{
			return false;
		}
		foreach (UsilOperand child in operand.Children)
		{
			// The parts of a destination are written, but the reaching definitions only know whole temporary destinations.
			if ((isDestination && ContainsTemporary(child)) || !Collect(child, instruction, false))
			{
				return false;
			}
		}
		if (operand.OperandType != UsilOperandType.TempRegister)
		{
			return true;
		}
		if (operand.Mask.Length == 0 || operand.Mask.Any(c => c is < 0 or > 3) || operand.ArrayRelative is not null
			|| !operand.DisplayMask || operand.MetadataNameAssigned || operand.Variable is not null)
		{
			return false;
		}
		occurrences.Add((operand, instruction, isDestination));
		return true;
	}

	/// <summary>
	/// Joins a write that updates the same components of a register from their old value with that value's variable, when
	/// the update keeps what the value stands for: a sum that is accumulated, a value that is scaled or clamped.
	/// </summary>
	/// <remarks>
	/// Other writes that read the old value compute something new from it, such as <c>1 - x</c> or <c>rsqrt(x)</c>, and get a
	/// variable of their own, so that a name given to the old value does not describe the new one.
	/// </remarks>
	private void MergeUpdates(List<UsilInstruction> instructions)
	{
		for (int index = 0; index < instructions.Count; index++)
		{
			UsilInstruction instruction = instructions[index];
			if (instruction.DestOperand is not { OperandType: UsilOperandType.TempRegister } dest)
			{
				continue;
			}
			int destLanes = GetLanes(dest);
			foreach (UsilOperand source in GetUpdatedOperands(instruction))
			{
				if (source.OperandType != UsilOperandType.TempRegister || source.RegisterIndex != dest.RegisterIndex
					|| GetLanes(source) != destLanes || source.Negative || source.AbsoluteValue)
				{
					continue;
				}
				int sourceNode = Find(useNodes[source]);
				int destNode = Find(UsilReachingDefinitions.GetDefinition(index, dest.Mask[0]));
				if (sourceNode != destNode)
				{
					Union(sourceNode, destNode);
				}
			}
		}
	}

	/// <summary>
	/// The operands whose value an instruction updates without changing what it stands for: the addend of an addition or
	/// multiply-add, either factor of a product or quotient's dividend, the value a minimum or maximum clamps, and the value
	/// of a saturating move.
	/// </summary>
	private static IEnumerable<UsilOperand> GetUpdatedOperands(UsilInstruction instruction)
	{
		List<UsilOperand> s = instruction.SrcOperands;
		switch (instruction.InstructionType)
		{
			case UsilInstructionType.Add when s.Count == 2 && !IsSameRegisterValue(s[0], s[1]):
			case UsilInstructionType.Multiply when s.Count == 2 && !IsSameRegisterValue(s[0], s[1]):
			case UsilInstructionType.Minimum when s.Count == 2:
			case UsilInstructionType.Maximum when s.Count == 2:
				return [s[0], s[1]];
			case UsilInstructionType.Subtract when s.Count == 2:
			case UsilInstructionType.Divide when s.Count == 2:
				return [s[0]];
			case UsilInstructionType.MultiplyAdd when s.Count == 3:
				return [s[2]];
			case UsilInstructionType.Move when s.Count == 1 && instruction.Saturate:
				return [s[0]];
			default:
				return [];
		}
	}

	/// <summary>
	/// Whether two operands read the same register, as in <c>x * x</c>, which computes a new value instead of scaling one.
	/// </summary>
	private static bool IsSameRegisterValue(UsilOperand a, UsilOperand b)
	{
		return a.OperandType == b.OperandType && a.RegisterIndex == b.RegisterIndex && a.OperandType == UsilOperandType.TempRegister;
	}

	private static bool ContainsTemporary(UsilOperand operand)
	{
		return operand.OperandType == UsilOperandType.TempRegister
			|| (operand.ArrayRelative is not null && ContainsTemporary(operand.ArrayRelative))
			|| operand.Children.Any(ContainsTemporary);
	}

	private int GetOrphan(UsilOperand operand, int lane)
	{
		if (!orphans.TryGetValue((operand, lane), out int node))
		{
			node = FirstOrphanNode - orphans.Count;
			orphans.Add((operand, lane), node);
		}
		return node;
	}

	/// <returns>False when one operand object belongs to two variables, which its one name cannot express.</returns>
	private bool CreateVariables()
	{
		Dictionary<int, HlslTemporaryVariable> byRoot = [];
		foreach ((UsilOperand operand, int instruction, bool isDestination) in occurrences)
		{
			int root = Find(GetNode(operand, instruction, isDestination));
			if (!byRoot.TryGetValue(root, out HlslTemporaryVariable? variable))
			{
				variable = new HlslTemporaryVariable(operand.RegisterIndex);
				byRoot.Add(root, variable);
			}
			variable.Lanes |= GetLanes(operand);
			variable.FirstReference = Math.Min(variable.FirstReference, instruction);
			variable.LastReference = Math.Max(variable.LastReference, instruction);
			if (isDestination && (variable.Definitions.Count == 0 || variable.Definitions[^1] != instruction))
			{
				variable.Definitions.Add(instruction);
			}
			for (int lane = 0; lane < operand.Mask.Length; lane++)
			{
				UsilValueKind storage = operand.LaneStorage?[lane] ?? (operand.IntegerStorage ? UsilValueKind.UInt : UsilValueKind.Float);
				if (storage == UsilValueKind.Float)
				{
					variable.UsesFloatStorage = true;
				}
				else
				{
					variable.UsesIntegerStorage = true;
				}
			}
			if (Operands.TryGetValue(operand, out HlslTemporaryVariable? existing) && !ReferenceEquals(existing, variable))
			{
				return false;
			}
			Operands[operand] = variable;
		}
		Variables.AddRange(byRoot.Values.OrderBy(v => v.FirstReference).ThenBy(v => v.Register));
		foreach (HlslTemporaryVariable variable in Variables)
		{
			variable.Definitions.Sort();
		}
		return true;
	}

	private int GetNode(UsilOperand operand, int instruction, bool isDestination)
	{
		return isDestination ? UsilReachingDefinitions.GetDefinition(instruction, operand.Mask[0]) : useNodes[operand];
	}

	private static int GetLanes(UsilOperand operand)
	{
		int lanes = 0;
		foreach (int component in operand.Mask)
		{
			lanes |= 1 << component;
		}
		return lanes;
	}

	private void Union(int first, int second)
	{
		int a = Find(first);
		int b = Find(second);
		if (a != b)
		{
			parents[a] = b;
		}
	}

	private int Find(int node)
	{
		int root = node;
		while (parents.TryGetValue(root, out int parent) && parent != root)
		{
			root = parent;
		}
		// Path compression keeps long accumulation chains cheap.
		while (parents.TryGetValue(node, out int parent) && parent != root)
		{
			parents[node] = root;
			node = parent;
		}
		return root;
	}

	/// <summary>
	/// Compares operand lanes by operand reference.
	/// </summary>
	private sealed class OperandLaneComparer : IEqualityComparer<(UsilOperand Operand, int Lane)>
	{
		public static OperandLaneComparer Instance { get; } = new();

		public bool Equals((UsilOperand Operand, int Lane) x, (UsilOperand Operand, int Lane) y)
		{
			return ReferenceEquals(x.Operand, y.Operand) && x.Lane == y.Lane;
		}

		public int GetHashCode((UsilOperand Operand, int Lane) obj)
		{
			return HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Operand), obj.Lane);
		}
	}
}
