using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Decides which register components hold integers, so that the HLSL writer can keep those in <c>uint</c> variables.
/// </summary>
/// <remarks>
/// <para>
/// DXBC registers are untyped, but HLSL variables are not: the compiler treats a float variable as a float, and when it
/// can prove that the bits stored in one are small, such as after <c>asfloat(x &amp; 2u)</c>, it treats them as a denormal
/// and flushes them to zero. Integer data therefore cannot pass through float variables.
/// </para>
/// <para>
/// A temporary register component is stored as <c>uint</c> when any instruction reads or writes it as an integer. Typeless
/// moves join their source and destination components into one group, so a value copied around keeps one storage, and a
/// move of an integer immediate counts as an integer write. The decision is made per component over the whole program, which
/// may also put a few float values into <c>uint</c> storage; those are read with <c>asfloat</c> and stay exact. Indexable
/// temporary arrays are decided per array, and output registers by the component type of their signature elements.
/// </para>
/// </remarks>
internal sealed class UsilRegisterStorageAnalyzer : IUsilOptimizer
{
	private readonly Dictionary<int, int> parents = [];
	private readonly HashSet<int> integers = [];

	/// <summary>
	/// The prefix of the uint variable that holds the integer components of a temporary register.
	/// </summary>
	public const string IntegerPrefix = "i";

	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		parents.Clear();
		integers.Clear();

		HashSet<int> integerOutputs = [];
		foreach (UsilInputOutput output in shader.Outputs)
		{
			if (output.Register >= 0 && output.Kind != UsilValueKind.Float)
			{
				integerOutputs.Add(output.Register);
			}
		}

		foreach (UsilInstruction instruction in shader.Instructions)
		{
			UsilOperand? dest = instruction.DestOperand;
			UsilValueKind? destKind = UsilInstructionKinds.GetDestinationKind(instruction);
			if (dest is not null)
			{
				Mark(dest, destKind);
			}
			for (int i = 0; i < instruction.SrcOperands.Count; i++)
			{
				UsilOperand source = instruction.SrcOperands[i];
				UsilValueKind? sourceKind = UsilInstructionKinds.GetSourceKind(instruction, i);
				Mark(source, sourceKind);
				if (sourceKind is null && dest is not null)
				{
					Join(dest, source, integerOutputs);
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
		foreach (UsilInstruction instruction in shader.Instructions)
		{
			if (instruction.DestOperand is not null)
			{
				Annotate(instruction.DestOperand, integerArrays, integerOutputs, integerRegisters);
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				Annotate(source, integerArrays, integerOutputs, integerRegisters);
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

	private void Mark(UsilOperand operand, UsilValueKind? kind)
	{
		if (operand.ArrayRelative is not null)
		{
			// Relative indices are unsigned integers.
			Mark(operand.ArrayRelative, UsilValueKind.UInt);
		}
		if (kind is not (UsilValueKind.Int or UsilValueKind.UInt))
		{
			return;
		}
		switch (operand.OperandType)
		{
			case UsilOperandType.TempRegister:
				foreach (int lane in operand.Mask)
				{
					integers.Add(Find(Key(operand.RegisterIndex, lane)));
				}
				break;
			case UsilOperandType.IndexableTempRegister:
				integers.Add(Find(ArrayKey(operand.RegisterIndex)));
				break;
		}
	}

	/// <summary>
	/// Joins the components a typeless instruction copies, and marks components that receive integer immediates or feed integer outputs.
	/// </summary>
	private void Join(UsilOperand dest, UsilOperand source, HashSet<int> integerOutputs)
	{
		if (dest.OperandType == UsilOperandType.OutputRegister)
		{
			if (integerOutputs.Contains(dest.RegisterIndex))
			{
				Mark(source, UsilValueKind.UInt);
			}
			return;
		}
		if (dest.OperandType is not (UsilOperandType.TempRegister or UsilOperandType.IndexableTempRegister))
		{
			return;
		}
		if (source.OperandType == UsilOperandType.ImmediateInt)
		{
			Mark(dest, UsilValueKind.UInt);
			return;
		}
		if (source.OperandType is not (UsilOperandType.TempRegister or UsilOperandType.IndexableTempRegister) || source.Mask.Length != dest.Mask.Length)
		{
			return;
		}
		for (int i = 0; i < dest.Mask.Length; i++)
		{
			Union(NodeKey(dest, i), NodeKey(source, i));
		}
	}

	private static int NodeKey(UsilOperand operand, int lane)
	{
		return operand.OperandType == UsilOperandType.IndexableTempRegister ? ArrayKey(operand.RegisterIndex) : Key(operand.RegisterIndex, operand.Mask[lane]);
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
	private static int ArrayKey(int register) => -1 - register;

	private void Annotate(UsilOperand operand, HashSet<int> integerArrays, HashSet<int> integerOutputs, HashSet<int> integerRegisters)
	{
		if (operand.ArrayRelative is not null)
		{
			Annotate(operand.ArrayRelative, integerArrays, integerOutputs, integerRegisters);
		}
		switch (operand.OperandType)
		{
			case UsilOperandType.TempRegister:
				{
					UsilValueKind[] lanes = new UsilValueKind[operand.Mask.Length];
					for (int i = 0; i < lanes.Length; i++)
					{
						lanes[i] = integers.Contains(Find(Key(operand.RegisterIndex, operand.Mask[i]))) ? UsilValueKind.UInt : UsilValueKind.Float;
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

	private static int Key(int register, int lane) => register * 4 + (lane & 3);

	private int Find(int key)
	{
		while (parents.TryGetValue(key, out int parent) && parent != key)
		{
			key = parent;
		}
		return key;
	}
}
