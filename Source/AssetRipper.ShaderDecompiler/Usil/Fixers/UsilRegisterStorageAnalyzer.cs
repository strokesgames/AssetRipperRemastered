using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Decides which register values hold integers, so that the HLSL writer can keep those in <c>uint</c> variables.
/// </summary>
/// <remarks>
/// <para>
/// DXBC registers are untyped, but HLSL variables are not: the compiler treats a float variable as a float, and when it
/// can prove that the bits stored in one are small, such as after <c>asfloat(x &amp; 2u)</c>, it treats them as a denormal
/// and flushes them to zero. Integer data therefore cannot pass through float variables.
/// </para>
/// <para>
/// Each temporary register is written as two variables, <c>tmpN</c> (float4) and <c>itmpN</c> (uint4). The decision is made
/// per value: <see cref="UsilReachingDefinitions"/> links every read to the writes that reach it, and a write together with
/// its reads forms one value that lives in one variable. A value is an integer when any instruction writes or reads it as
/// one. Typeless moves join their source and destination values, and a move of an integer immediate counts as an integer
/// write. When the control flow cannot be analyzed, the decision is made per register component over the whole program.
/// Indexable temporary arrays are decided per array, and output registers by the component type of their signature elements.
/// </para>
/// </remarks>
internal sealed class UsilRegisterStorageAnalyzer : IUsilOptimizer
{
	private const int FirstOrphanNode = -1_000_000;

	private readonly Dictionary<int, int> parents = [];
	private readonly HashSet<int> integers = [];
	private readonly Dictionary<(UsilOperand Operand, int Lane), int> orphans = [];
	private UsilReachingDefinitions? definitions;

	/// <summary>
	/// The prefix of the uint variable that holds the integer values of a temporary register.
	/// </summary>
	public const string IntegerPrefix = "i";

	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		parents.Clear();
		integers.Clear();
		orphans.Clear();
		definitions = UsilReachingDefinitions.Analyze(shader.Instructions);
		if (definitions is not null)
		{
			foreach (HashSet<int>[] lanes in definitions.Uses.Values)
			{
				foreach (HashSet<int> reaching in lanes)
				{
					int first = reaching.FirstOrDefault(int.MinValue);
					foreach (int definition in reaching)
					{
						Union(definition, first);
					}
				}
			}
		}

		HashSet<int> integerOutputs = [];
		foreach (UsilInputOutput output in shader.Outputs)
		{
			if (output.Register >= 0 && output.Kind != UsilValueKind.Float)
			{
				integerOutputs.Add(output.Register);
			}
		}

		List<UsilInstruction> instructions = shader.Instructions;
		for (int index = 0; index < instructions.Count; index++)
		{
			UsilInstruction instruction = instructions[index];
			UsilOperand? dest = instruction.DestOperand;
			if (dest is not null)
			{
				Mark(dest, UsilInstructionKinds.GetDestinationKind(instruction), index, true);
			}
			for (int i = 0; i < instruction.SrcOperands.Count; i++)
			{
				UsilOperand source = instruction.SrcOperands[i];
				UsilValueKind? sourceKind = UsilInstructionKinds.GetSourceKind(instruction, i);
				Mark(source, sourceKind, index, false);
				if (sourceKind is null && dest is not null)
				{
					Join(dest, source, index, integerOutputs);
				}
			}
		}

		HashSet<int> integerArrays = [];
		foreach (UsilLocal local in shader.Locals)
		{
			int register = GetArrayRegister(local.Name);
			if (local.IsArray && register >= 0 && integers.Contains(Find(ArrayKey(register))))
			{
				integerArrays.Add(register);
			}
		}

		HashSet<int> integerRegisters = [];
		for (int index = 0; index < instructions.Count; index++)
		{
			UsilInstruction instruction = instructions[index];
			if (instruction.DestOperand is not null)
			{
				Annotate(instruction.DestOperand, index, true, integerArrays, integerOutputs, integerRegisters);
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				Annotate(source, index, false, integerArrays, integerOutputs, integerRegisters);
			}
		}

		for (int i = 0; i < shader.Locals.Count; i++)
		{
			UsilLocal local = shader.Locals[i];
			if (local.IsArray && local.DefaultValues.Count == 0 && integerArrays.Contains(GetArrayRegister(local.Name)))
			{
				UsilLocal integerLocal = new("uint4", local.Name, local.UsilType, true);
				integerLocal.ArrayLength = local.ArrayLength;
				shader.Locals[i] = integerLocal;
			}
		}
		string tempPrefix = UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister);
		foreach (int register in integerRegisters.Order())
		{
			shader.Locals.Add(new UsilLocal("uint4", $"{IntegerPrefix}{tempPrefix}{register}", UsilLocalType.Vector4));
		}
		return true;
	}

	private static int GetArrayRegister(string name)
	{
		string prefix = UsilOperand.GetTypeShortForm(UsilOperandType.IndexableTempRegister);
		return name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(prefix.Length), out int register) ? register : -1;
	}

	/// <summary>
	/// The value node of one component of a register operand: the write it makes, the writes that reach its read, the
	/// register component when the control flow could not be analyzed, or the whole array for indexable temporaries.
	/// </summary>
	private int GetNode(UsilOperand operand, int lane, int instructionIndex, bool isDestination)
	{
		if (operand.OperandType == UsilOperandType.IndexableTempRegister)
		{
			return ArrayKey(operand.RegisterIndex);
		}
		int component = operand.Mask[lane];
		if (definitions is null)
		{
			return Key(operand.RegisterIndex, component);
		}
		if (isDestination)
		{
			return UsilReachingDefinitions.GetDefinition(instructionIndex, component);
		}
		if (definitions.Uses.TryGetValue(operand, out HashSet<int>[]? lanes) && lanes[lane].Count > 0)
		{
			return lanes[lane].First();
		}
		// A read nothing writes before: its own value.
		if (!orphans.TryGetValue((operand, lane), out int orphan))
		{
			orphan = FirstOrphanNode - orphans.Count;
			orphans.Add((operand, lane), orphan);
		}
		return orphan;
	}

	private static bool IsRegister(UsilOperand operand)
	{
		return operand.OperandType is UsilOperandType.TempRegister or UsilOperandType.IndexableTempRegister;
	}

	private void Mark(UsilOperand operand, UsilValueKind? kind, int instructionIndex, bool isDestination)
	{
		if (operand.ArrayRelative is not null)
		{
			// Relative indices are unsigned integers.
			Mark(operand.ArrayRelative, UsilValueKind.UInt, instructionIndex, false);
		}
		if (kind is not (UsilValueKind.Int or UsilValueKind.UInt) || !IsRegister(operand))
		{
			return;
		}
		for (int lane = 0; lane < operand.Mask.Length; lane++)
		{
			integers.Add(Find(GetNode(operand, lane, instructionIndex, isDestination)));
		}
	}

	/// <summary>
	/// Joins the values a typeless instruction copies, and marks values that receive integer immediates or feed integer outputs.
	/// </summary>
	private void Join(UsilOperand dest, UsilOperand source, int instructionIndex, HashSet<int> integerOutputs)
	{
		if (dest.OperandType == UsilOperandType.OutputRegister)
		{
			if (integerOutputs.Contains(dest.RegisterIndex))
			{
				Mark(source, UsilValueKind.UInt, instructionIndex, false);
			}
			return;
		}
		if (!IsRegister(dest))
		{
			return;
		}
		if (source.OperandType == UsilOperandType.ImmediateInt)
		{
			Mark(dest, UsilValueKind.UInt, instructionIndex, true);
			return;
		}
		if (!IsRegister(source) || source.Mask.Length != dest.Mask.Length)
		{
			return;
		}
		for (int lane = 0; lane < dest.Mask.Length; lane++)
		{
			Union(GetNode(dest, lane, instructionIndex, true), GetNode(source, lane, instructionIndex, false));
		}
	}

	private void Union(int first, int second)
	{
		int a = Find(first);
		int b = Find(second);
		if (a != b)
		{
			parents[a] = b;
			if (integers.Remove(a))
			{
				integers.Add(b);
			}
		}
	}

	/// <summary>
	/// The node of an indexable temporary array; the whole array has one storage.
	/// </summary>
	private static int ArrayKey(int register)
	{
		return -1 - register;
	}

	private void Annotate(UsilOperand operand, int instructionIndex, bool isDestination, HashSet<int> integerArrays, HashSet<int> integerOutputs, HashSet<int> integerRegisters)
	{
		if (operand.ArrayRelative is not null)
		{
			Annotate(operand.ArrayRelative, instructionIndex, false, integerArrays, integerOutputs, integerRegisters);
		}
		switch (operand.OperandType)
		{
			case UsilOperandType.TempRegister:
				{
					UsilValueKind[] lanes = new UsilValueKind[operand.Mask.Length];
					for (int i = 0; i < lanes.Length; i++)
					{
						lanes[i] = integers.Contains(Find(GetNode(operand, i, instructionIndex, isDestination))) ? UsilValueKind.UInt : UsilValueKind.Float;
					}
					if (lanes.Any(l => l == UsilValueKind.UInt))
					{
						integerRegisters.Add(operand.RegisterIndex);
					}
					if (lanes.Length > 0 && lanes.All(l => l == UsilValueKind.UInt))
					{
						operand.ValueKind = UsilValueKind.UInt;
						operand.IntegerStorage = true;
					}
					else if (lanes.Any(l => l == UsilValueKind.UInt))
					{
						operand.LaneStorage = lanes;
					}
				}
				break;
			case UsilOperandType.IndexableTempRegister when integerArrays.Contains(operand.RegisterIndex):
				operand.ValueKind = UsilValueKind.UInt;
				break;
			case UsilOperandType.OutputRegister when integerOutputs.Contains(operand.RegisterIndex):
				operand.ValueKind = UsilValueKind.UInt;
				operand.IntegerStorage = true;
				break;
		}
	}

	private static int Key(int register, int lane)
	{
		return register * 4 + (lane & 3);
	}

	private int Find(int key)
	{
		while (parents.TryGetValue(key, out int parent) && parent != key)
		{
			key = parent;
		}
		return key;
	}
}
