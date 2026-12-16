using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// What each value of a program is computed from: the inputs, the shader parameters and the textures it depends on.
/// </summary>
/// <remarks>
/// The tags of a variable are the union of the tags of everything its writes read, so a value computed only from the
/// object space position and <c>unity_ObjectToWorld</c> can be recognized as the world space position wherever the
/// compiler put it. Indices are left out: the element of <c>_AdditionalLightsPosition</c> a loop reads is still a light
/// position, whatever the loop counter is. Tags of variables are flow insensitive, which is exact because every variable is
/// one web of values (see <see cref="HlslTemporaryWebs"/>).
/// </remarks>
internal sealed class HlslValueTags
{
	/// <summary>
	/// The prefix of the tag of a texture or buffer that is read.
	/// </summary>
	public const string ResourcePrefix = "resource:";

	private readonly List<UsilInstruction> instructions;
	private readonly HlslTemporaryWebs webs;
	private readonly IReadOnlyDictionary<(int Register, int Component), string> inputTags;
	private readonly Dictionary<HlslTemporaryVariable, HashSet<string>> variableTags = [];
	private readonly Dictionary<(int Register, int Component), HashSet<string>> outputTags = [];

	private HlslValueTags(List<UsilInstruction> instructions, HlslTemporaryWebs webs, IReadOnlyDictionary<(int Register, int Component), string> inputTags)
	{
		this.instructions = instructions;
		this.webs = webs;
		this.inputTags = inputTags;
	}

	/// <summary>
	/// Computes the tags of every variable and output register component of a program.
	/// </summary>
	/// <param name="instructions">The instructions.</param>
	/// <param name="webs">The variables of the program's temporary registers.</param>
	/// <param name="inputTags">The tag of each input register component, such as <c>positionOS</c>.</param>
	public static HlslValueTags Compute(List<UsilInstruction> instructions, HlslTemporaryWebs webs, IReadOnlyDictionary<(int Register, int Component), string> inputTags)
	{
		HlslValueTags tags = new(instructions, webs, inputTags);
		foreach (HlslTemporaryVariable variable in webs.Variables)
		{
			tags.variableTags.Add(variable, new HashSet<string>(StringComparer.Ordinal));
		}
		// Loops carry values backwards, so the union is repeated until nothing changes.
		for (int pass = 0; pass < 64 && tags.Propagate(); pass++)
		{
		}
		return tags;
	}

	/// <summary>
	/// The tags of a variable.
	/// </summary>
	public IReadOnlySet<string> Of(HlslTemporaryVariable variable)
	{
		return variableTags[variable];
	}

	/// <summary>
	/// The tags of the values written to some components of an output register.
	/// </summary>
	public HashSet<string> OfOutput(int register, int firstComponent, int count)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		for (int component = firstComponent; component < firstComponent + count && component < 4; component++)
		{
			if (outputTags.TryGetValue((register, component), out HashSet<string>? tags))
			{
				result.UnionWith(tags);
			}
		}
		return result;
	}

	/// <summary>
	/// The tags of what one instruction reads, which describe the value it writes.
	/// </summary>
	public HashSet<string> OfInstruction(UsilInstruction instruction)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		foreach (UsilOperand source in instruction.SrcOperands)
		{
			Add(result, source);
		}
		return result;
	}

	/// <summary>
	/// The tags of the value an operand reads.
	/// </summary>
	public HashSet<string> OfOperand(UsilOperand operand)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		Add(result, operand);
		return result;
	}

	private bool Propagate()
	{
		bool changed = false;
		foreach (UsilInstruction instruction in instructions)
		{
			UsilOperand? dest = instruction.DestOperand;
			if (dest is null)
			{
				continue;
			}
			HashSet<string>? target = null;
			if (dest.OperandType == UsilOperandType.TempRegister && webs.Operands.TryGetValue(dest, out HlslTemporaryVariable? variable))
			{
				target = variableTags[variable];
			}
			if (target is null && dest.OperandType != UsilOperandType.OutputRegister)
			{
				continue;
			}
			HashSet<string> sources = new(StringComparer.Ordinal);
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				Add(sources, source);
			}
			if (target is not null)
			{
				int before = target.Count;
				target.UnionWith(sources);
				changed |= target.Count != before;
			}
			else
			{
				foreach (int component in dest.Mask)
				{
					if (!outputTags.TryGetValue((dest.RegisterIndex, component), out HashSet<string>? tags))
					{
						tags = new HashSet<string>(StringComparer.Ordinal);
						outputTags.Add((dest.RegisterIndex, component), tags);
					}
					int before = tags.Count;
					tags.UnionWith(sources);
					changed |= tags.Count != before;
				}
			}
		}
		return changed;
	}

	private void Add(HashSet<string> result, UsilOperand operand)
	{
		switch (operand.OperandType)
		{
			case UsilOperandType.TempRegister:
				if (webs.Operands.TryGetValue(operand, out HlslTemporaryVariable? variable))
				{
					result.UnionWith(variableTags[variable]);
				}
				break;
			case UsilOperandType.InputRegister:
				foreach (int component in operand.Mask)
				{
					if (inputTags.TryGetValue((operand.RegisterIndex, component), out string? tag))
					{
						result.Add(tag);
					}
				}
				break;
			case UsilOperandType.ConstantBuffer:
			case UsilOperandType.Matrix:
				if (operand.MetadataNameAssigned && operand.MetadataName is not null)
				{
					result.Add(GetParameterTag(operand.MetadataName));
				}
				break;
			case UsilOperandType.ResourceRegister:
			case UsilOperandType.UavRegister:
				if (operand.MetadataNameAssigned && operand.MetadataName is not null)
				{
					result.Add(ResourcePrefix + operand.MetadataName);
				}
				break;
			case UsilOperandType.Multiple:
				foreach (UsilOperand child in operand.Children)
				{
					Add(result, child);
				}
				break;
		}
	}

	/// <summary>
	/// The tag of a shader parameter: its name without the element index, and for a member of an instanced array its
	/// member name without the <c>Array</c> suffix, so <c>unity_Builtins0Array[i].unity_ObjectToWorldArray</c> is
	/// <c>unity_ObjectToWorld</c>.
	/// </summary>
	public static string GetParameterTag(string name)
	{
		// The last member access outside the element indices, which can contain dots of their own (asuint(tmp0.x)).
		int depth = 0;
		int start = 0;
		bool isMember = false;
		for (int i = 0; i < name.Length; i++)
		{
			switch (name[i])
			{
				case '[' or '(':
					depth++;
					break;
				case ']' or ')':
					depth--;
					break;
				case '.' when depth == 0:
					start = i + 1;
					isMember = true;
					break;
			}
		}
		string member = name[start..];
		int bracket = member.IndexOf('[', StringComparison.Ordinal);
		if (bracket >= 0)
		{
			member = member[..bracket];
		}
		if (isMember && member.EndsWith("Array", StringComparison.Ordinal) && member.Length > "Array".Length)
		{
			member = member[..^"Array".Length];
		}
		return member;
	}
}
