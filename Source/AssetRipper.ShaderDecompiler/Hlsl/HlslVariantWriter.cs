using AssetRipper.ShaderDecompiler.Hlsl.Naming;
using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes the structs and entry functions of one variant: <c>appdata</c>, <c>v2f</c>, <c>fout</c>, <c>vert</c> and <c>frag</c>.
/// </summary>
/// <remarks>
/// <para>
/// The structs follow the signatures of the original programs, member by member in register order, so that the compiler
/// packs them into the same registers. <c>v2f</c> holds the vertex outputs. The fragment function takes <c>v2f</c> too when
/// its inputs are the same members, and otherwise its own <c>v2f_fragment</c> struct (or no struct when it has no inputs),
/// so that both signatures stay exactly as they were. Values the rasterizer generates, such as SV_IsFrontFace, are extra
/// parameters of <c>frag</c>.
/// </para>
/// <para>
/// Members get readable names (see <see cref="HlslInterfaceNames"/>), and so do the program's temporaries (see
/// <see cref="HlslProgramNaming"/>). An input or output register whose every use maps to one member is read or written as
/// that member. Any other register is a register variable (<c>inN</c>, <c>outN</c>): the prologue fills it from the struct
/// members lane by lane, and the epilogue copies it back, so several elements packed into one register are handled the
/// same way as the original program handled them.
/// </para>
/// </remarks>
internal sealed class HlslVariantWriter
{
	/// <summary>
	/// The name of the vertex entry function.
	/// </summary>
	public const string VertexFunctionName = "vert";

	/// <summary>
	/// The name of the fragment entry function.
	/// </summary>
	public const string FragmentFunctionName = "frag";

	private const string VertexInput = "v";
	private const string FragmentInput = "i";
	private const string AppDataName = "appdata";
	private const string VertexToFragmentName = "v2f";
	private const string FragmentInputName = "v2f_fragment";
	private const string FragmentOutputName = "fout";

	private readonly UShaderProgram? vertex;
	private readonly UShaderProgram? fragment;
	private readonly List<Member> appData = [];
	private readonly List<Member> vertexToFragment = [];
	private readonly List<Member> fragmentInput = [];
	private readonly List<Member> fragmentOutput = [];
	private readonly List<Member> fragmentParameters = [];

	/// <summary>
	/// Creates a writer for a variant. Either program may be missing, in which case a stub is written for it.
	/// </summary>
	public HlslVariantWriter(UShaderProgram? vertex, UShaderProgram? fragment)
	{
		this.vertex = vertex;
		this.fragment = fragment;
		BuildStructs();
	}

	/// <summary>
	/// Instructions the vertex function writer had no output for.
	/// </summary>
	public List<string> VertexUnhandled { get; } = [];

	/// <summary>
	/// Instructions the fragment function writer had no output for.
	/// </summary>
	public List<string> FragmentUnhandled { get; } = [];

	/// <summary>
	/// A struct member.
	/// </summary>
	/// <param name="Type">The HLSL type, such as float3.</param>
	/// <param name="Name">The member name.</param>
	/// <param name="Semantic">The semantic with its index.</param>
	/// <param name="Modifier">The interpolation modifier, or empty.</param>
	/// <param name="Kind">The component type.</param>
	/// <param name="Width">The number of components.</param>
	/// <param name="Source">The signature element the member was made from, or null for a stub.</param>
	private sealed record class Member(string Type, string Name, string Semantic, string Modifier, UsilValueKind Kind, int Width, UsilInputOutput? Source);

	/// <summary>
	/// Writes the structs and both entry functions.
	/// </summary>
	public void Write(StringBuilder builder, int indent)
	{
		WriteStruct(builder, indent, AppDataName, appData);
		WriteStruct(builder, indent, VertexToFragmentName, vertexToFragment);
		if (FragmentInputStruct is FragmentInputName)
		{
			WriteStruct(builder, indent, FragmentInputName, fragmentInput);
		}
		if (!HasNoOutputs)
		{
			WriteStruct(builder, indent, FragmentOutputName, fragmentOutput);
		}
		if (NormalMapUnpacking.IsUsedBy(vertex) || NormalMapUnpacking.IsUsedBy(fragment))
		{
			NormalMapUnpacking.Write(builder, indent);
		}
		builder.Append(WriteVertexFunction(indent));
		builder.Append(WriteFragmentFunction(indent));
	}

	private void BuildStructs()
	{
		// Members are named the way Unity's shaders name them (see HlslInterfaceNames): vertex inputs after their semantic,
		// interpolators after what the vertex program writes into them, and the fragment program's inputs like the
		// interpolators of the same semantic, so both stages use one name for one value.
		HashSet<string> names = new(StringComparer.Ordinal);
		Dictionary<(int Register, int Component), string> inputNames = [];
		if (vertex is not null)
		{
			foreach (UsilInputOutput input in vertex.Inputs)
			{
				Member member = CreateMember(input, names, string.Empty, HlslInterfaceNames.VertexInput(input));
				appData.Add(member);
				for (int k = 0; k < input.ComponentCount && input.Register >= 0; k++)
				{
					inputNames[(input.Register, input.FirstComponent + k)] = member.Name;
				}
			}
		}
		else
		{
			appData.Add(new Member("float4", HlslNameRules.PositionOS, "POSITION", string.Empty, UsilValueKind.Float, 4, null));
		}

		names.Clear();
		if (vertex is not null)
		{
			Dictionary<UsilInputOutput, string> varyings = HlslInterfaceNames.ClassifyOutputs(vertex, inputNames);
			foreach (UsilInputOutput output in vertex.Outputs)
			{
				string name = varyings.GetValueOrDefault(output) ?? HlslInterfaceNames.BySemantic(output);
				vertexToFragment.Add(CreateMember(output, names, GetInterpolation(output), name));
			}
		}

		if (fragment is not null)
		{
			HashSet<string> inputMemberNames = new(StringComparer.Ordinal);
			HashSet<string> parameterNames = new(StringComparer.Ordinal) { FragmentInput };
			foreach (UsilInputOutput input in fragment.Inputs)
			{
				if (IsRasterizerGenerated(input))
				{
					fragmentParameters.Add(CreateMember(input, parameterNames, string.Empty, HlslInterfaceNames.BySemantic(input)));
				}
				else
				{
					string name = vertexToFragment.FirstOrDefault(m => m.Source is not null && m.Source.HasSameSemantic(input))?.Name
						?? HlslInterfaceNames.BySemantic(input);
					fragmentInput.Add(CreateMember(input, inputMemberNames, GetInterpolation(input), name));
				}
			}
			if (UsesOperand(fragment, UsilOperandType.InputCoverageMask))
			{
				fragmentParameters.Add(new Member("uint", HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.InputCoverageMask), "SV_Coverage", string.Empty, UsilValueKind.UInt, 1, null));
			}
		}

		if (vertex is null)
		{
			vertexToFragment.AddRange(fragmentInput);
			foreach (Member member in fragmentInput)
			{
				names.Add(member.Name);
			}
		}
		if (!vertexToFragment.Any(m => m.Semantic.StartsWith("SV_Position", StringComparison.OrdinalIgnoreCase)))
		{
			vertexToFragment.Insert(0, new Member("float4", UniqueName("positionCS", names), "SV_POSITION", string.Empty, UsilValueKind.Float, 4, null));
		}
		FragmentInputStruct = fragmentInput.Count == 0 ? null : SameMembers(vertexToFragment, fragmentInput) ? VertexToFragmentName : FragmentInputName;

		names.Clear();
		if (fragment is not null)
		{
			foreach (UsilInputOutput output in fragment.Outputs)
			{
				fragmentOutput.Add(CreateMember(output, names, string.Empty, HlslInterfaceNames.FragmentOutput(output)));
			}
		}
		// A fragment program without outputs (depth-only, stencil-only or side-effect passes) gets no output struct and
		// returns nothing (see HasNoOutputs), so that it does not write a color target the original left untouched.
		if (fragmentOutput.Count == 0 && fragment is null)
		{
			fragmentOutput.Add(new Member("float4", "color", "SV_Target", string.Empty, UsilValueKind.Float, 4, null));
		}
	}

	private string GetInterpolation(UsilInputOutput element)
	{
		// The fragment program's input declaration has the interpolation mode; the vertex outputs do not record it.
		UsilInputOutput? input = element.IsOutput
			? fragment?.Inputs.FirstOrDefault(i => i.HasSameSemantic(element))
			: element;
		string modifier = input is not null && fragment is not null ? fragment.InputInterpolation.GetValueOrDefault(input.Register, string.Empty) : string.Empty;
		if (modifier.Length == 0 && (element.Kind != UsilValueKind.Float || SharesRegisterWithInteger(element)))
		{
			modifier = "nointerpolation";
		}
		return modifier;
	}

	/// <summary>
	/// Whether another element of the same signature register holds integers.
	/// </summary>
	/// <remarks>
	/// Integers are never interpolated, and the compiler packs only elements with the same interpolation mode into one
	/// register, so a float element next to an integer one was declared <c>nointerpolation</c>. The fragment program declares
	/// no mode for a register it does not read, and without the modifier the float would be packed elsewhere.
	/// </remarks>
	private bool SharesRegisterWithInteger(UsilInputOutput element)
	{
		IEnumerable<UsilInputOutput> signature = element.IsOutput ? vertex?.Outputs ?? [] : fragment?.Inputs ?? [];
		return element.Register >= 0 && signature.Any(other => other.Register == element.Register && other.Kind != UsilValueKind.Float);
	}

	/// <summary>
	/// Whether the fragment program writes no outputs, so that the fragment function returns nothing.
	/// </summary>
	private bool HasNoOutputs => fragment is not null && fragmentOutput.Count == 0;

	/// <summary>
	/// The struct the fragment function takes, or null when it has no interpolated inputs.
	/// </summary>
	private string? FragmentInputStruct { get; set; }

	private static bool SameMembers(List<Member> a, List<Member> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; i++)
		{
			if (!string.Equals(a[i].Semantic, b[i].Semantic, StringComparison.OrdinalIgnoreCase)
				|| !string.Equals(a[i].Type, b[i].Type, StringComparison.Ordinal)
				|| !string.Equals(a[i].Modifier, b[i].Modifier, StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether a fragment input is generated by the rasterizer instead of coming from the vertex program.
	/// </summary>
	private static bool IsRasterizerGenerated(UsilInputOutput input)
	{
		return input.SemanticName.ToUpperInvariant() is "SV_ISFRONTFACE" or "SV_SAMPLEINDEX" or "SV_PRIMITIVEID" or "SV_COVERAGE" or "SV_INNERCOVERAGE";
	}

	private static Member CreateMember(UsilInputOutput element, HashSet<string> names, string modifier, string baseName)
	{
		string type = string.Equals(element.SemanticName, "SV_IsFrontFace", StringComparison.OrdinalIgnoreCase)
			? "bool"
			: GetTypeName(element.Kind, element.ComponentCount);
		if (HlslIdentifiers.IsReserved(baseName))
		{
			baseName += "_";
		}
		return new Member(type, UniqueName(baseName, names), element.Type, modifier, element.Kind, Math.Max(element.ComponentCount, 1), element);
	}

	/// <summary>
	/// The member name for a signature element: the semantic in lower case without SV_, plus its index.
	/// </summary>
	public static string GetMemberName(UsilInputOutput element)
	{
		string name = element.SemanticName.ToUpperInvariant() switch
		{
			"SV_POSITION" => "position",
			"POSITION" => "vertex",
			"SV_ISFRONTFACE" => "facing",
			_ => element.SemanticName.StartsWith("SV_", StringComparison.OrdinalIgnoreCase)
				? element.SemanticName[3..].ToLowerInvariant()
				: element.SemanticName.ToLowerInvariant(),
		};
		return element.SemanticIndex > 0 ? string.Create(CultureInfo.InvariantCulture, $"{name}{element.SemanticIndex}") : name;
	}

	private static string UniqueName(string name, HashSet<string> names)
	{
		string result = name;
		for (int i = 1; !names.Add(result); i++)
		{
			result = string.Create(CultureInfo.InvariantCulture, $"{name}_{i}");
		}
		return result;
	}

	private static string GetTypeName(UsilValueKind kind, int width)
	{
		string baseName = kind switch
		{
			UsilValueKind.Int => "int",
			UsilValueKind.UInt => "uint",
			_ => "float",
		};
		return width <= 1 ? baseName : string.Create(CultureInfo.InvariantCulture, $"{baseName}{width}");
	}

	private static void WriteStruct(StringBuilder builder, int indent, string name, List<Member> members)
	{
		string tabs = new('\t', indent);
		builder.Append(tabs).Append("struct ").Append(name).Append('\n');
		builder.Append(tabs).Append("{\n");
		foreach (Member member in members)
		{
			builder.Append(tabs).Append('\t');
			if (member.Modifier.Length > 0)
			{
				builder.Append(member.Modifier).Append(' ');
			}
			builder.Append(member.Type).Append(' ').Append(member.Name).Append(" : ").Append(member.Semantic).Append(";\n");
		}
		builder.Append(tabs).Append("};\n");
	}

	private string WriteVertexFunction(int indent)
	{
		string declaration = $"{VertexToFragmentName} {VertexFunctionName}({AppDataName} {VertexInput})";
		if (vertex is null)
		{
			return WriteStub(indent, declaration, VertexToFragmentName);
		}

		Dictionary<(int Register, int Component), HlslMemberLane> inputLanes = BuildLanes(appData.Where(m => m.Source is { IsOutput: false }), $"{VertexInput}.");
		Dictionary<(int Register, int Component), HlslMemberLane> outputLanes = BuildLanes(vertexToFragment.Where(m => m.Source is { IsOutput: true }), "o.");
		HlslProgramNaming naming = HlslProgramNaming.Apply(vertex, inputLanes, outputLanes);
		try
		{
			List<string> prologue = [];
			AddInputRegisters(prologue, vertex, input => FindSource(appData, input, VertexInput), null, naming.DirectInputs);
			AddOutputRegisters(prologue, vertex, naming.DirectOutputs);
			List<string> epilogue = [];
			foreach (Member member in vertexToFragment)
			{
				UsilInputOutput? output = member.Source is not null && member.Source.IsOutput ? member.Source : null;
				if (output is not null && naming.DirectOutputs.Contains(output.Register))
				{
					continue;
				}
				epilogue.Add(output is null
					? $"o.{member.Name} = 0;"
					: $"o.{member.Name} = {ReadOutput(output, member)};");
			}

			HlslFunctionInterface functionInterface = new(declaration, VertexToFragmentName, prologue, epilogue, Naming: naming.Naming);
			UShaderFunctionToHlsl writer = new(vertex, functionInterface, indent);
			string text = writer.WriteFunction();
			VertexUnhandled.AddRange(writer.UnhandledInstructions);
			return text;
		}
		finally
		{
			naming.Restore();
		}
	}

	/// <summary>
	/// The member of each register component of <paramref name="members"/>, for reading or writing them in place of registers.
	/// </summary>
	/// <param name="members">The members made from signature elements.</param>
	/// <param name="prefix">What a member is accessed through, such as <c>i.</c>, or empty for parameters.</param>
	private static Dictionary<(int Register, int Component), HlslMemberLane> BuildLanes(IEnumerable<Member> members, string prefix)
	{
		Dictionary<(int Register, int Component), HlslMemberLane> lanes = [];
		foreach (Member member in members)
		{
			if (member.Source is not { Register: >= 0 } source)
			{
				continue;
			}
			// A bool member holds a mask that the register keeps as bits, so it is still copied through the register. So is an
			// integer interpolator: the compiler derives value ranges from integer inputs it reads directly and drops
			// arithmetic they make redundant, such as a remainder of a quotient that a branch keeps small, which the original
			// program, compiled from other code, kept.
			bool direct = !string.Equals(member.Type, "bool", StringComparison.Ordinal)
				&& (member.Kind == UsilValueKind.Float || !string.Equals(prefix, $"{FragmentInput}.", StringComparison.Ordinal));
			for (int k = 0; k < source.ComponentCount && k < member.Width; k++)
			{
				lanes[(source.Register, source.FirstComponent + k)] = new HlslMemberLane($"{prefix}{member.Name}", member.Name, k, member.Width, member.Kind, direct);
			}
		}
		return lanes;
	}

	private string WriteFragmentFunction(int indent)
	{
		List<string> parameters = [];
		if (FragmentInputStruct is not null)
		{
			parameters.Add($"{FragmentInputStruct} {FragmentInput}");
		}
		foreach (Member parameter in fragmentParameters)
		{
			parameters.Add($"{parameter.Type} {parameter.Name} : {parameter.Semantic}");
		}
		string functionAttributes = fragment?.ForceEarlyDepthStencil == true ? "[earlydepthstencil] " : string.Empty;
		// A fragment program without outputs, such as a depth-only pass or one that only writes views, returns nothing.
		string returnType = HasNoOutputs ? "void" : FragmentOutputName;
		string declaration = $"{functionAttributes}{returnType} {FragmentFunctionName}({string.Join(", ", parameters)})";
		if (fragment is null)
		{
			return WriteStub(indent, declaration, FragmentOutputName);
		}

		Dictionary<(int Register, int Component), HlslMemberLane> inputLanes = BuildLanes(fragmentInput, $"{FragmentInput}.");
		foreach (((int Register, int Component) key, HlslMemberLane lane) in BuildLanes(fragmentParameters, string.Empty))
		{
			inputLanes[key] = lane;
		}
		Dictionary<(int Register, int Component), HlslMemberLane> outputLanes = BuildLanes(fragmentOutput.Where(m => m.Source is not null), "o.");
		HlslProgramNaming naming = HlslProgramNaming.Apply(fragment, inputLanes, outputLanes);
		try
		{
			List<string> prologue = [];
			Dictionary<(int Register, int Component), (string Expression, int Component, int Width)> attributes = [];
			AddInputRegisters(prologue, fragment, input => IsRasterizerGenerated(input)
				? FindSource(fragmentParameters, input, null)
				: FindSource(fragmentInput, input, FragmentInput), attributes, naming.DirectInputs);
			AddOutputRegisters(prologue, fragment, naming.DirectOutputs);
			List<string> epilogue = [];
			foreach (Member member in fragmentOutput)
			{
				if (member.Source is { Register: >= 0 } source && naming.DirectOutputs.Contains(source.Register))
				{
					continue;
				}
				epilogue.Add(member.Source is null
					? $"o.{member.Name} = 0;"
					: $"o.{member.Name} = {ReadOutput(member.Source, member)};");
			}

			HlslFunctionInterface functionInterface = new(declaration, returnType, prologue, epilogue, InputAttributes: attributes, Naming: naming.Naming);
			UShaderFunctionToHlsl writer = new(fragment, functionInterface, indent);
			string text = writer.WriteFunction();
			FragmentUnhandled.AddRange(writer.UnhandledInstructions);
			return text;
		}
		finally
		{
			naming.Restore();
		}
	}

	private static string WriteStub(int indent, string declaration, string returnType)
	{
		string tabs = new('\t', indent);
		return $"{tabs}{declaration}\n{tabs}{{\n{tabs}\t{returnType} o = ({returnType})0;\n{tabs}\treturn o;\n{tabs}}}\n";
	}

	/// <summary>
	/// Where an input element's value comes from: a struct member or parameter, as an expression prefix.
	/// </summary>
	private static (string Expression, Member Member)? FindSource(List<Member> members, UsilInputOutput input, string? prefix)
	{
		foreach (Member member in members)
		{
			if (member.Source is not null && member.Source.HasSameSemantic(input))
			{
				return (prefix is null ? member.Name : $"{prefix}.{member.Name}", member);
			}
		}
		return null;
	}

	private static void AddInputRegisters(List<string> prologue, UShaderProgram program, Func<UsilInputOutput, (string Expression, Member Member)?> findSource,
		Dictionary<(int Register, int Component), (string Expression, int Component, int Width)>? attributes, HashSet<int> direct)
	{
		foreach (IGrouping<int, UsilInputOutput> register in program.Inputs.Where(i => i.Register >= 0).GroupBy(i => i.Register).OrderBy(g => g.Key))
		{
			LaneSource?[] lanes = new LaneSource?[4];
			foreach (UsilInputOutput input in register)
			{
				if (findSource(input) is not { } source)
				{
					continue;
				}
				for (int k = 0; k < input.ComponentCount; k++)
				{
					int lane = input.FirstComponent + k;
					if (lane < 4)
					{
						lanes[lane] = k < source.Member.Width ? new LaneSource(source.Expression, k, source.Member) : null;
						if (attributes is not null && k < source.Member.Width)
						{
							attributes[(register.Key, lane)] = (source.Expression, k, source.Member.Width);
						}
					}
				}
			}
			// A register read only as struct members (see HlslProgramNaming) needs no variable.
			if (!direct.Contains(register.Key))
			{
				prologue.Add($"float4 {UsilOperand.GetTypeShortForm(UsilOperandType.InputRegister)}{register.Key.ToString(CultureInfo.InvariantCulture)} = {BuildVector(lanes)};");
			}
		}
	}

	private static void AddOutputRegisters(List<string> prologue, UShaderProgram program, HashSet<int> direct)
	{
		foreach (int register in program.Outputs.Where(o => o.Register >= 0 && !direct.Contains(o.Register)).Select(o => o.Register).Distinct().Order())
		{
			// Registers with integer elements are kept as uint, see UsilRegisterStorageAnalyzer.
			bool integer = HasIntegerElement(program, register);
			prologue.Add($"{(integer ? "uint4 i" : "float4 ")}{UsilOperand.GetTypeShortForm(UsilOperandType.OutputRegister)}{register.ToString(CultureInfo.InvariantCulture)} = 0;");
		}
		foreach (UsilInputOutput output in program.Outputs.Where(o => o.Register < 0))
		{
			string name = HlslNamingUtils.GetSpecialInputOutputName(output.SemanticName);
			if (name.Length > 0)
			{
				prologue.Add($"{GetTypeName(output.Kind, 1)} {name} = 0;");
			}
		}
	}

	private static bool HasIntegerElement(UShaderProgram program, int register)
	{
		return program.Outputs.Any(o => o.Register == register && o.Kind != UsilValueKind.Float);
	}

	private string ReadOutput(UsilInputOutput output, Member member)
	{
		if (output.Register < 0)
		{
			string name = HlslNamingUtils.GetSpecialInputOutputName(output.SemanticName);
			return name.Length > 0 ? name : "0";
		}
		StringBuilder swizzle = new(".");
		for (int k = 0; k < output.ComponentCount; k++)
		{
			swizzle.Append(UsilConstants.MaskChars[(output.FirstComponent + k) & 3]);
		}
		UShaderProgram program = output.IsOutput && vertex is not null && vertex.Outputs.Contains(output) ? vertex : fragment!;
		bool integer = HasIntegerElement(program, output.Register);
		string value = $"{(integer ? "i" : string.Empty)}{UsilOperand.GetTypeShortForm(UsilOperandType.OutputRegister)}{output.Register.ToString(CultureInfo.InvariantCulture)}{(swizzle.Length == 5 ? string.Empty : swizzle.ToString())}";
		return (member.Kind, integer) switch
		{
			(UsilValueKind.Int, _) => $"asint({value})",
			(UsilValueKind.UInt, false) => $"asuint({value})",
			(UsilValueKind.Float, true) => $"asfloat({value})",
			_ => value,
		};
	}

	/// <summary>
	/// One register lane filled from component <paramref name="Component"/> of a member.
	/// </summary>
	private sealed record class LaneSource(string Expression, int Component, Member Member);

	/// <summary>
	/// Builds a float4 from lane sources, grouping consecutive components of the same member and filling missing lanes with zero.
	/// </summary>
	private static string BuildVector(LaneSource?[] lanes)
	{
		List<string> parts = [];
		int lane = 0;
		while (lane < 4)
		{
			LaneSource? source = lanes[lane];
			if (source is null)
			{
				parts.Add("0.0");
				lane++;
				continue;
			}
			int end = lane + 1;
			while (end < 4 && lanes[end] is { } next && ReferenceEquals(next.Member, source.Member)
				&& string.Equals(next.Expression, source.Expression, StringComparison.Ordinal) && next.Component == source.Component + (end - lane))
			{
				end++;
			}
			int count = end - lane;
			string value = source.Expression;
			if (!(source.Component == 0 && count == source.Member.Width))
			{
				StringBuilder swizzle = new(".");
				for (int k = 0; k < count; k++)
				{
					swizzle.Append(UsilConstants.MaskChars[source.Component + k]);
				}
				value += swizzle.ToString();
			}
			if (string.Equals(source.Member.Type, "bool", StringComparison.Ordinal))
			{
				value = $"asfloat({value} ? 0xFFFFFFFFu : 0u)";
			}
			else if (source.Member.Kind != UsilValueKind.Float)
			{
				value = $"asfloat({value})";
			}
			parts.Add(value);
			lane = end;
		}
		return parts.Count == 1 ? parts[0] : $"float4({string.Join(", ", parts)})";
	}

	private static bool UsesOperand(UShaderProgram program, UsilOperandType type)
	{
		foreach (UsilInstruction instruction in program.Instructions)
		{
			if (instruction.DestOperand?.OperandType == type || instruction.SrcOperands.Any(o => o.OperandType == type))
			{
				return true;
			}
		}
		return false;
	}
}
