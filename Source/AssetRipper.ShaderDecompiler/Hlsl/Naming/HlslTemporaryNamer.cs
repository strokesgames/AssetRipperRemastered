using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Finds names for the variables of a program whose value is recognizable: texture samples, normalized vectors, dot
/// products of lighting vectors, loop counters and the quantities <see cref="HlslNameRules"/> recognizes.
/// </summary>
/// <remarks>
/// Variables are named in the order of their first reference, so the vectors a normalization or a dot product reads
/// already have their names. A variable without a recognizable value gets no name here; the caller numbers those.
/// </remarks>
internal sealed class HlslTemporaryNamer
{
	private readonly List<UsilInstruction> instructions;
	private readonly HlslTemporaryWebs webs;
	private readonly HlslValueTags tags;
	private readonly IReadOnlyDictionary<(int Register, int Component), string> inputNames;
	private readonly Dictionary<HlslTemporaryVariable, string> names = [];
	private readonly Dictionary<string, int> sampleCounts = new(StringComparer.Ordinal);

	private HlslTemporaryNamer(List<UsilInstruction> instructions, HlslTemporaryWebs webs, HlslValueTags tags, IReadOnlyDictionary<(int Register, int Component), string> inputNames)
	{
		this.instructions = instructions;
		this.webs = webs;
		this.tags = tags;
		this.inputNames = inputNames;
	}

	/// <summary>
	/// Names the variables of a program.
	/// </summary>
	/// <param name="instructions">The instructions.</param>
	/// <param name="webs">The variables.</param>
	/// <param name="tags">What each variable is computed from.</param>
	/// <param name="inputNames">The member name of each input register component, such as <c>normalWS</c>.</param>
	/// <returns>The base name of each variable with a recognizable value; names are not unique yet.</returns>
	public static Dictionary<HlslTemporaryVariable, string> Name(List<UsilInstruction> instructions, HlslTemporaryWebs webs, HlslValueTags tags,
		IReadOnlyDictionary<(int Register, int Component), string> inputNames)
	{
		HlslTemporaryNamer namer = new(instructions, webs, tags, inputNames);
		namer.CountSamples();
		foreach (HlslTemporaryVariable variable in webs.Variables)
		{
			if (namer.FindName(variable) is { Length: > 0 } name)
			{
				namer.names[variable] = name;
			}
		}
		namer.DropIntermediateNames();
		return namer.names;
	}

	/// <summary>
	/// Takes the name away from parts of a value that only feed the value itself, such as the partial products of a matrix
	/// multiplication that SSA programs keep in separate variables, so that only the finished value has the name.
	/// </summary>
	private void DropIntermediateNames()
	{
		Dictionary<HlslTemporaryVariable, HashSet<string>> consumers = [];
		foreach (UsilInstruction instruction in instructions)
		{
			HlslTemporaryVariable? destination = instruction.DestOperand is { OperandType: UsilOperandType.TempRegister } dest
				? webs.Operands.GetValueOrDefault(dest)
				: null;
			// Anything but a named temporary destination is a use of the value itself; the empty name stands for it.
			string consumer = destination is not null ? names.GetValueOrDefault(destination, string.Empty) : string.Empty;
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				if (source.OperandType == UsilOperandType.TempRegister && webs.Operands.TryGetValue(source, out HlslTemporaryVariable? variable)
					&& !ReferenceEquals(variable, destination))
				{
					if (!consumers.TryGetValue(variable, out HashSet<string>? set))
					{
						set = new HashSet<string>(StringComparer.Ordinal);
						consumers.Add(variable, set);
					}
					set.Add(consumer);
				}
			}
		}
		foreach ((HlslTemporaryVariable variable, string name) in names.ToList())
		{
			if (consumers.TryGetValue(variable, out HashSet<string>? set) && set.Count == 1 && set.Contains(name))
			{
				names.Remove(variable);
			}
		}
	}

	private void CountSamples()
	{
		foreach (UsilInstruction instruction in instructions)
		{
			if (GetResource(instruction) is { } resource && GetResourceSuffix(instruction) == "Sample")
			{
				sampleCounts[resource] = sampleCounts.GetValueOrDefault(resource) + 1;
			}
		}
	}

	private string? FindName(HlslTemporaryVariable variable)
	{
		if (variable.Definitions.Count == 0)
		{
			return null;
		}
		UsilInstruction first = instructions[variable.Definitions[0]];
		if (IsReplacedLater(variable))
		{
			return null;
		}
		if (GetResource(first) is { } resource && GetResourceSuffix(first) is { } suffix)
		{
			return HlslNameRules.ResourceValue(resource, suffix, sampleCounts.GetValueOrDefault(resource) == 1);
		}
		if (IsLoopCounter(variable))
		{
			return "index";
		}
		if (TryGetNormalizedName(first) is { } normalized)
		{
			return normalized;
		}
		if (first.InstructionType is UsilInstructionType.DotProduct2 or UsilInstructionType.DotProduct3 or UsilInstructionType.DotProduct4
			&& GetRole(first.SrcOperands[0]) is { } a && GetRole(first.SrcOperands[1]) is { } b && HlslNameRules.DotProduct(a, b) is { } dot)
		{
			return dot;
		}
		if (first.InstructionType == UsilInstructionType.Add && first.SrcOperands.Count == 2 && GetRole(first.SrcOperands[0]) is { } c
			&& GetRole(first.SrcOperands[1]) is { } d && ((c == 'L' && d == 'V') || (c == 'V' && d == 'L')))
		{
			return "halfDirWS";
		}
		// Integers and masks are counters, indices or test results, never the quantities the rules name. The value is the one
		// the variable is first given: a later update, such as the scale that turns a clip space position into a screen
		// position, does not rename what the variable held before it.
		if (variable.UsesIntegerStorage || HlslNameRules.Classify(tags.OfInstruction(first)) is not { } quantity
			|| variable.Width < HlslNameRules.MinimumWidth(quantity))
		{
			return null;
		}
		foreach (string origin in HlslNameRules.GetDirectionOrigins(quantity))
		{
			if (first.SrcOperands.Where((o, i) => HlslNameRules.IsSubtracted(first, i)).Any(o => GetName(o) == origin))
			{
				return null;
			}
		}
		return quantity;
	}

	/// <summary>
	/// Whether a later write puts a new value into components an earlier write already gave a value, without reading
	/// the variable: the variable then holds two different values, and a name of the first would describe the second wrong.
	/// </summary>
	/// <remarks>
	/// Writes of other components, as in <c>n.x = ...; n.y = ...; n.z = ...</c>, and updates that read the variable, as in
	/// <c>v = v * s</c>, keep the value what it was.
	/// </remarks>
	private bool IsReplacedLater(HlslTemporaryVariable variable)
	{
		int written = 0;
		foreach (int definition in variable.Definitions)
		{
			UsilInstruction instruction = instructions[definition];
			int lanes = 0;
			foreach (int component in instruction.DestOperand!.Mask)
			{
				lanes |= 1 << (component & 3);
			}
			bool readsItself = instruction.SrcOperands.Any(o => o.OperandType == UsilOperandType.TempRegister
				&& ReferenceEquals(webs.Operands.GetValueOrDefault(o), variable));
			if ((written & lanes) != 0 && !readsItself)
			{
				return true;
			}
			written |= lanes;
		}
		return false;
	}

	/// <summary>
	/// The name of a value that is the normalization of a named vector: <c>v * rsqrt(dot(v, v))</c>, or the
	/// <c>normalize(v)</c> call the readable forms rebuild from it (see <see cref="Usil.Readability.UsilFunctionIdioms"/>).
	/// </summary>
	private string? TryGetNormalizedName(UsilInstruction instruction)
	{
		if (instruction is { InstructionType: UsilInstructionType.Intrinsic, Intrinsic.Name: "normalize", SrcOperands.Count: 1 })
		{
			return GetName(instruction.SrcOperands[0]) is { } normalized ? HlslNameRules.Normalized(normalized) : null;
		}
		if (instruction.InstructionType != UsilInstructionType.Multiply || instruction.SrcOperands.Count != 2)
		{
			return null;
		}
		for (int i = 0; i < 2; i++)
		{
			UsilOperand scale = instruction.SrcOperands[i];
			UsilOperand vector = instruction.SrcOperands[1 - i];
			if (scale.OperandType == UsilOperandType.TempRegister && webs.Operands.TryGetValue(scale, out HlslTemporaryVariable? scaleVariable)
				&& FindNormalizedVector(scaleVariable) is { } normalizedVector && SameValue(normalizedVector, vector)
				&& GetName(vector) is { } name)
			{
				return HlslNameRules.Normalized(name);
			}
		}
		return null;
	}

	/// <summary>
	/// The vector whose inverse length a variable holds (<c>rsqrt(dot(v, v))</c>, possibly clamped first), or null.
	/// </summary>
	private UsilOperand? FindNormalizedVector(HlslTemporaryVariable variable)
	{
		UsilInstruction? reciprocal = variable.Definitions.Select(d => instructions[d]).LastOrDefault(i => i.InstructionType == UsilInstructionType.SquareRootReciprocal);
		if (reciprocal is null || reciprocal.SrcOperands[0].OperandType != UsilOperandType.TempRegister
			|| !webs.Operands.TryGetValue(reciprocal.SrcOperands[0], out HlslTemporaryVariable? lengthSquared))
		{
			return null;
		}
		foreach (int definition in lengthSquared.Definitions)
		{
			UsilInstruction instruction = instructions[definition];
			if (instruction.InstructionType is UsilInstructionType.DotProduct2 or UsilInstructionType.DotProduct3 or UsilInstructionType.DotProduct4
				&& SameValue(instruction.SrcOperands[0], instruction.SrcOperands[1]))
			{
				return instruction.SrcOperands[0];
			}
		}
		return null;
	}

	/// <summary>
	/// Whether two operands read the same components of the same value.
	/// </summary>
	private bool SameValue(UsilOperand a, UsilOperand b)
	{
		if (a.OperandType != b.OperandType || a.RegisterIndex != b.RegisterIndex || a.Negative || b.Negative || a.AbsoluteValue || b.AbsoluteValue
			|| !a.Mask.AsSpan().SequenceEqual(b.Mask))
		{
			return false;
		}
		return a.OperandType switch
		{
			UsilOperandType.TempRegister => webs.Operands.TryGetValue(a, out HlslTemporaryVariable? first) && webs.Operands.TryGetValue(b, out HlslTemporaryVariable? second)
				&& ReferenceEquals(first, second),
			UsilOperandType.InputRegister => true,
			_ => false,
		};
	}

	/// <summary>
	/// The name of what an operand reads: a named variable, an input member or a shader parameter.
	/// </summary>
	private string? GetName(UsilOperand operand)
	{
		switch (operand.OperandType)
		{
			case UsilOperandType.TempRegister:
				return webs.Operands.TryGetValue(operand, out HlslTemporaryVariable? variable) ? names.GetValueOrDefault(variable) : null;
			case UsilOperandType.InputRegister:
				{
					string? name = null;
					foreach (int component in operand.Mask)
					{
						string? laneName = inputNames.GetValueOrDefault((operand.RegisterIndex, component));
						if (laneName is null || (name is not null && name != laneName))
						{
							return null;
						}
						name = laneName;
					}
					return name;
				}
			case UsilOperandType.ConstantBuffer:
				return operand.MetadataNameAssigned && operand.MetadataName is not null ? HlslValueTags.GetParameterTag(operand.MetadataName) : null;
			default:
				return null;
		}
	}

	private char? GetRole(UsilOperand operand)
	{
		return operand.Negative || operand.AbsoluteValue || GetName(operand) is not { } name ? null : HlslNameRules.GetLightingRole(name);
	}

	/// <summary>
	/// Whether a variable is an integer that starts at a constant and is incremented by one, the counter of a loop.
	/// </summary>
	private bool IsLoopCounter(HlslTemporaryVariable variable)
	{
		if (variable.Width != 1 || variable.Definitions.Count < 2 || variable.UsesFloatStorage)
		{
			return false;
		}
		bool start = false;
		bool increment = false;
		foreach (int definition in variable.Definitions)
		{
			UsilInstruction instruction = instructions[definition];
			if (instruction.InstructionType == UsilInstructionType.Move && instruction.SrcOperands[0].IsImmediate)
			{
				start = true;
			}
			else if (instruction.InstructionType == UsilInstructionType.Add && instruction.SrcOperands.Count == 2
				&& instruction.SrcOperands.Any(o => o.OperandType == UsilOperandType.TempRegister && webs.Operands.GetValueOrDefault(o) == variable)
				&& instruction.SrcOperands.Any(o => o.OperandType == UsilOperandType.ImmediateInt && o.ImmInt.Length == 1 && o.ImmInt[0] == 1))
			{
				increment = true;
			}
			else
			{
				return false;
			}
		}
		return start && increment;
	}

	/// <summary>
	/// The name of the texture or buffer an instruction reads, or null.
	/// </summary>
	private static string? GetResource(UsilInstruction instruction)
	{
		foreach (UsilOperand operand in instruction.SrcOperands)
		{
			if (operand.OperandType is UsilOperandType.ResourceRegister or UsilOperandType.UavRegister)
			{
				return operand.MetadataNameAssigned && operand.MetadataName is { Length: > 0 } name ? name : null;
			}
		}
		return null;
	}

	/// <summary>
	/// What an instruction reads from its resource, as the suffix of the name of the value, or null for instructions whose
	/// result is not a value of the resource.
	/// </summary>
	private static string? GetResourceSuffix(UsilInstruction instruction)
	{
		return instruction.InstructionType switch
		{
			UsilInstructionType.Sample or UsilInstructionType.SampleLODBias or UsilInstructionType.SampleLOD or UsilInstructionType.SampleComparison
				or UsilInstructionType.SampleComparisonLODZero or UsilInstructionType.SampleDerivative or UsilInstructionType.Gather
				or UsilInstructionType.GatherComparison => "Sample",
			UsilInstructionType.LoadResource or UsilInstructionType.LoadResourceMultisampled => "Texel",
			UsilInstructionType.LoadResourceRaw or UsilInstructionType.LoadResourceStructured or UsilInstructionType.LoadUavTyped => "Value",
			UsilInstructionType.LevelOfDetail => "Lod",
			UsilInstructionType.ResourceDimensionInfo => "Size",
			_ => null,
		};
	}
}
