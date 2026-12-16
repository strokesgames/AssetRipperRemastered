using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes the structs and entry functions of a variant whose pipeline has geometry, or hull and domain, programs.
/// </summary>
/// <remarks>
/// <para>
/// Every interface between two stages is a struct built from the signatures: the producer's outputs, and the consumer's
/// inputs when they differ from them, so that each stage keeps exactly its original signature. A struct the fragment
/// program reads takes its interpolation modifiers. The structs are named after the stages they connect: <c>v2h</c>
/// (vertex to hull), <c>h2d</c> (hull control points), <c>patchconstants</c>, <c>v2g</c> or <c>d2g</c> (to geometry),
/// <c>v2f</c>, <c>d2f</c> or <c>g2f</c> (to fragment), with the consumer's name added for a consumer's own struct.
/// </para>
/// <para>
/// The functions work on register variables like <see cref="HlslVariantWriter"/>'s. Inputs that are arrays of vertices
/// or control points are read through one accessor macro per register, such as <c>geom_icp0(i, k)</c>, which builds the
/// register from the members of vertex <c>k</c>; the compiler turns it back into an indexed input read. A geometry
/// shader emit copies the output registers into the stream's struct and appends it. A hull program's fork and join phases
/// become one function each, called by the patch constant function in program order and, for phases with several
/// instances, in an unrolled loop; they write the patch constants into one array, <c>pc</c>, which the patch constant
/// function copies into its struct. The compiler splits that function back into the same phases.
/// </para>
/// </remarks>
internal sealed partial class HlslStageChainWriter
{
	/// <summary>
	/// The name of the geometry entry function.
	/// </summary>
	public const string GeometryFunctionName = "geom";

	/// <summary>
	/// The name of the hull entry function, the control point function.
	/// </summary>
	public const string HullFunctionName = "hull";

	/// <summary>
	/// The name of the hull shader's patch constant function.
	/// </summary>
	public const string PatchConstantFunctionName = "hull_patchconstants";

	/// <summary>
	/// The name of the domain entry function.
	/// </summary>
	public const string DomainFunctionName = "domain";

	private const string VertexInput = "v";
	private const string FragmentInput = "i";
	private const string GeometryInput = "i";
	private const string InputPatchName = "ip";
	private const string OutputPatchName = "op";
	private const string PatchConstantInput = "patch";
	private const string PatchConstantArray = "pc";
	private const string ResultName = "o";

	private readonly UShaderProgram? vertex;
	private readonly UShaderProgram? hull;
	private readonly UShaderProgram? domain;
	private readonly UShaderProgram? geometry;
	private readonly UShaderProgram? fragment;
	private readonly List<HlslStageStruct> structs = [];
	private readonly List<HlslStageMember> fragmentParameters = [];
	private readonly List<HlslStageStruct> geometryOutputs = [];
	private readonly List<int> geometryStreams = [];

	private HlslStageStruct appData = new("appdata", []);
	private HlslStageStruct vertexOutput = new("v2f", []);
	private HlslStageStruct? hullInput;
	private HlslStageStruct? hullOutput;
	private HlslStageStruct? hullPatchConstants;
	private HlslStageStruct? domainInput;
	private HlslStageStruct? domainPatchConstants;
	private HlslStageStruct? domainOutput;
	private HlslStageStruct? geometryInput;
	private HlslStageStruct? fragmentInput;
	private HlslStageStruct fragmentOutput = new("fout", []);

	/// <summary>
	/// Creates a writer for one variant. The vertex and fragment programs may be missing, in which case stubs are written;
	/// a hull program needs a domain program and the reverse.
	/// </summary>
	/// <exception cref="InvalidOperationException">
	/// Only one of the hull and domain programs is given, or a geometry, hull or domain program lacks a stage declaration
	/// (see <see cref="FindMissingDeclaration"/>).
	/// </exception>
	public HlslStageChainWriter(UShaderProgram? vertex, UShaderProgram? hull, UShaderProgram? domain, UShaderProgram? geometry, UShaderProgram? fragment)
	{
		if ((hull is null) != (domain is null))
		{
			throw new InvalidOperationException("A hull program needs a domain program, and a domain program a hull program.");
		}
		ThrowIfIncomplete(hull, UShaderFunctionType.Hull);
		ThrowIfIncomplete(domain, UShaderFunctionType.Domain);
		ThrowIfIncomplete(geometry, UShaderFunctionType.Geometry);
		this.vertex = vertex;
		this.hull = hull;
		this.domain = domain;
		this.geometry = geometry;
		this.fragment = fragment;
		BuildStructs();
	}

	/// <summary>
	/// Instructions the vertex function writer had no output for.
	/// </summary>
	public List<string> VertexUnhandled { get; } = [];

	/// <summary>
	/// Instructions the hull function writers had no output for.
	/// </summary>
	public List<string> HullUnhandled { get; } = [];

	/// <summary>
	/// Instructions the domain function writer had no output for.
	/// </summary>
	public List<string> DomainUnhandled { get; } = [];

	/// <summary>
	/// Instructions the geometry function writer had no output for.
	/// </summary>
	public List<string> GeometryUnhandled { get; } = [];

	/// <summary>
	/// Instructions the fragment function writer had no output for.
	/// </summary>
	public List<string> FragmentUnhandled { get; } = [];

	/// <summary>
	/// Writes the structs and every entry function.
	/// </summary>
	public void Write(StringBuilder builder, int indent)
	{
		foreach (HlslStageStruct type in structs)
		{
			HlslStageStructs.WriteStruct(builder, indent, type);
		}
		if (AllPrograms().Any(NormalMapUnpacking.IsUsedBy))
		{
			NormalMapUnpacking.Write(builder, indent);
		}
		builder.Append(WriteVertexFunction(indent));
		if (hull is not null && domain is not null)
		{
			builder.Append(WriteHullFunctions(hull, indent));
			builder.Append(WriteDomainFunction(domain, indent));
		}
		if (geometry is not null)
		{
			builder.Append(WriteGeometryFunction(geometry, indent));
		}
		builder.Append(WriteFragmentFunction(indent));
	}

	private IEnumerable<UShaderProgram> AllPrograms()
	{
		UShaderProgram?[] programs = [vertex, hull, domain, geometry, fragment];
		foreach (UShaderProgram? program in programs)
		{
			if (program is null)
			{
				continue;
			}
			yield return program;
			foreach (UsilHullPhase phase in program.StageInfo?.Phases ?? [])
			{
				yield return phase.Program;
			}
		}
	}

	private void BuildStructs()
	{
		appData = vertex is null
			? new HlslStageStruct("appdata", [new HlslStageMember("float4", Naming.HlslNameRules.PositionOS, "POSITION", string.Empty, UsilValueKind.Float, 4, null)])
			: new HlslStageStruct("appdata", HlslStageStructs.CreateMembers(vertex.Inputs, _ => string.Empty, Naming.HlslInterfaceNames.VertexInput));
		structs.Add(appData);

		// The fragment program's inputs that the rasterizer generates are parameters, not struct members.
		List<UsilInputOutput>? fragmentInputs = null;
		if (fragment is not null)
		{
			fragmentInputs = [];
			HashSet<string> parameterNames = new(StringComparer.Ordinal) { FragmentInput };
			foreach (UsilInputOutput input in fragment.Inputs)
			{
				if (IsRasterizerGenerated(input))
				{
					fragmentParameters.Add(HlslStageStructs.CreateMember(input, parameterNames, string.Empty));
				}
				else
				{
					fragmentInputs.Add(input);
				}
			}
			if (UsesOperand(fragment, UsilOperandType.InputCoverageMask))
			{
				fragmentParameters.Add(new HlslStageMember("uint", HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.InputCoverageMask), "SV_Coverage", string.Empty, UsilValueKind.UInt, 1, null));
			}
		}

		IReadOnlyList<UsilInputOutput>? previousOutputs = vertex?.Outputs;
		string previousName = hull is not null ? "v2h" : geometry is not null ? "v2g" : "v2f";
		if (hull is not null && domain is not null)
		{
			(vertexOutput, hullInput) = Link(previousName, previousOutputs, GetVertexInputs(hull), "hull", false);
			// Control points that keep the input layout share its struct, so that a pass-through returns the input control point.
			// A domain program that reads no control points has no struct of its own.
			List<UsilInputOutput>? controlPoints = GetStageInfo(domain).InputControlPointCount > 0 ? GetVertexInputs(domain) : null;
			(hullOutput, domainInput) = Link("h2d", hull.Outputs, controlPoints, "domain", false, hullInput);
			(hullPatchConstants, domainPatchConstants) = Link("patchconstants", hull.StageInfo?.PatchConstants, domain.StageInfo?.PatchConstants, "domain", false);
			previousOutputs = domain.Outputs;
			previousName = geometry is not null ? "d2g" : "d2f";
		}
		if (geometry is not null)
		{
			HlslStageStruct producer;
			(producer, geometryInput) = Link(previousName, previousOutputs, GetVertexInputs(geometry), "geometry", false);
			AssignProducer(producer);
			UsilStageInfo info = GetStageInfo(geometry);
			geometryStreams.AddRange(info.Streams.Count > 0 ? info.Streams.Distinct().Order() : [0]);
			foreach (int stream in geometryStreams)
			{
				List<UsilInputOutput> outputs = GetStreamOutputs(geometry, stream);
				if (stream == geometryStreams[0])
				{
					HlslStageStruct streamOutput;
					(streamOutput, fragmentInput) = Link("g2f", outputs, fragmentInputs, "fragment", true);
					geometryOutputs.Add(streamOutput);
				}
				else
				{
					HlslStageStruct streamOutput = new($"g2f_stream{stream.ToString(CultureInfo.InvariantCulture)}", HlslStageStructs.CreateMembers(outputs, _ => string.Empty));
					AddStruct(streamOutput);
					geometryOutputs.Add(streamOutput);
				}
			}
		}
		else
		{
			HlslStageStruct producer;
			(producer, fragmentInput) = Link(previousName, previousOutputs, fragmentInputs, "fragment", true);
			AssignProducer(producer);
		}
		if (fragmentInput is not null && fragmentInput.Members.Count == 0)
		{
			fragmentInput = null;
		}

		// A fragment program without outputs (a depth-only or shadow caster pass, or one that only writes views) returns
		// nothing, as in HlslVariantWriter, so that it does not write a color target the original left untouched.
		List<HlslStageMember> outputMembers = fragment is null ? [] : HlslStageStructs.CreateMembers(fragment.Outputs, _ => string.Empty, Naming.HlslInterfaceNames.FragmentOutput);
		if (fragment is null)
		{
			outputMembers.Add(new HlslStageMember("float4", "color", "SV_Target", string.Empty, UsilValueKind.Float, 4, null));
		}
		fragmentOutput = new HlslStageStruct("fout", outputMembers);
		if (!FragmentReturnsNothing)
		{
			AddStruct(fragmentOutput);
		}
	}

	/// <summary>
	/// Whether the fragment program writes no outputs, so that the fragment function returns nothing.
	/// </summary>
	private bool FragmentReturnsNothing => fragment is not null && fragmentOutput.Members.Count == 0;

	/// <summary>
	/// Records the struct the stage before geometry or fragment writes: the vertex output, or the domain output.
	/// </summary>
	private void AssignProducer(HlslStageStruct producer)
	{
		if (domain is not null)
		{
			domainOutput = producer;
		}
		else
		{
			vertexOutput = producer;
		}
	}

	/// <summary>
	/// Builds the structs of one interface: the producer's, and the consumer's when its inputs differ.
	/// </summary>
	/// <param name="name">The producer struct's name.</param>
	/// <param name="outputs">The producer's outputs, or null when there is no producer program.</param>
	/// <param name="inputs">The consumer's inputs, or null when there is no consumer program.</param>
	/// <param name="consumer">The suffix of the consumer's own struct.</param>
	/// <param name="toFragment">Whether the consumer is the fragment program, whose interpolation modifiers the structs take.</param>
	/// <param name="existing">A struct the producer uses when its outputs have the same members, or null.</param>
	private (HlslStageStruct Producer, HlslStageStruct Consumer) Link(string name, IReadOnlyList<UsilInputOutput>? outputs, IReadOnlyList<UsilInputOutput>? inputs, string consumer, bool toFragment, HlslStageStruct? existing = null)
	{
		List<HlslStageMember>? produced = outputs is null ? null : HlslStageStructs.CreateMembers(outputs, toFragment ? e => GetFragmentModifier(e, outputs) : _ => string.Empty);
		List<HlslStageMember>? consumed = inputs is null ? null : HlslStageStructs.CreateMembers(inputs, toFragment ? e => GetFragmentModifier(e, fragment?.Inputs ?? inputs) : _ => string.Empty);
		if (produced is null)
		{
			HlslStageStruct only = new(name, consumed ?? [new HlslStageMember("float4", "positionCS", "SV_POSITION", string.Empty, UsilValueKind.Float, 4, null)]);
			AddStruct(only);
			return (only, only);
		}
		HlslStageStruct producer = existing is not null && HlslStageStructs.SameMembers(produced, existing.Members, toFragment) ? existing : new(name, produced);
		AddStruct(producer);
		if (consumed is null || HlslStageStructs.SameMembers(produced, consumed, toFragment))
		{
			return (producer, producer);
		}
		HlslStageStruct own = new($"{name}_{consumer}", consumed);
		AddStruct(own);
		return (producer, own);
	}

	private void AddStruct(HlslStageStruct type)
	{
		if (!structs.Contains(type))
		{
			structs.Add(type);
		}
	}

	/// <summary>
	/// The interpolation modifier of an element the fragment program reads: from its input declaration, or nointerpolation
	/// for integers, which cannot be interpolated, and for a float that shares its register with an integer.
	/// </summary>
	/// <param name="element">The element.</param>
	/// <param name="signature">The signature <paramref name="element"/> belongs to.</param>
	/// <remarks>
	/// The compiler packs only elements with the same interpolation mode into one register, so a float next to an integer
	/// was declared nointerpolation; without the modifier it would be packed elsewhere (see <see cref="HlslVariantWriter"/>).
	/// </remarks>
	private string GetFragmentModifier(UsilInputOutput element, IReadOnlyList<UsilInputOutput> signature)
	{
		UsilInputOutput? input = element.IsOutput ? fragment?.Inputs.FirstOrDefault(i => i.HasSameSemantic(element)) : element;
		string modifier = input is not null && fragment is not null ? fragment.InputInterpolation.GetValueOrDefault(input.Register, string.Empty) : string.Empty;
		if (modifier.Length == 0 && (element.Kind != UsilValueKind.Float || SharesRegisterWithInteger(element, signature)))
		{
			modifier = "nointerpolation";
		}
		return modifier;
	}

	/// <summary>
	/// Whether another element of the same signature register holds integers.
	/// </summary>
	private static bool SharesRegisterWithInteger(UsilInputOutput element, IReadOnlyList<UsilInputOutput> signature)
	{
		return element.Register >= 0 && signature.Any(other => other.Register == element.Register && other.Kind != UsilValueKind.Float);
	}

	/// <summary>
	/// The inputs of a geometry, hull or domain program that come from each vertex or control point, without the values the
	/// pipeline generates per primitive, which are parameters of their own.
	/// </summary>
	private static List<UsilInputOutput> GetVertexInputs(UShaderProgram program)
	{
		return program.Inputs.Where(i => i.SemanticName.ToUpperInvariant() is not ("SV_PRIMITIVEID" or "SV_GSINSTANCEID" or "SV_OUTPUTCONTROLPOINTID" or "SV_DOMAINLOCATION")).ToList();
	}

	/// <summary>
	/// Whether a fragment input is generated by the rasterizer instead of coming from the stage before.
	/// </summary>
	private static bool IsRasterizerGenerated(UsilInputOutput input)
	{
		return input.SemanticName.ToUpperInvariant() is "SV_ISFRONTFACE" or "SV_SAMPLEINDEX" or "SV_PRIMITIVEID" or "SV_COVERAGE" or "SV_INNERCOVERAGE";
	}

	private static List<UsilInputOutput> GetStreamOutputs(UShaderProgram program, int stream)
	{
		List<UsilInputOutput> outputs = [];
		for (int i = 0; i < program.Outputs.Count; i++)
		{
			if ((program.StageInfo?.GetOutputStream(i) ?? 0) == stream)
			{
				outputs.Add(program.Outputs[i]);
			}
		}
		return outputs;
	}

	private string WriteVertexFunction(int indent)
	{
		string declaration = $"{vertexOutput.Name} {HlslVariantWriter.VertexFunctionName}({appData.Name} {VertexInput})";
		if (vertex is null)
		{
			return WriteStub(indent, declaration, vertexOutput.Name);
		}
		List<string> prologue = [];
		foreach ((int register, string value) in HlslStageStructs.BuildRegisters(vertex.Inputs, input => FindSource(appData, input, $"{VertexInput}.")))
		{
			prologue.Add($"float4 {UsilOperand.GetTypeShortForm(UsilOperandType.InputRegister)}{register.ToString(CultureInfo.InvariantCulture)} = {value};");
		}
		HlslStageStructs.AddOutputRegisters(prologue, vertex);
		List<string> epilogue = HlslStageStructs.CopyOutputs(vertex, vertex.Outputs, vertexOutput.Members, ResultName);
		return WriteFunction(vertex, new HlslFunctionInterface(declaration, vertexOutput.Name, prologue, epilogue), indent, VertexUnhandled);
	}

	private string WriteFragmentFunction(int indent)
	{
		List<string> parameters = [];
		if (fragmentInput is not null)
		{
			parameters.Add($"{fragmentInput.Name} {FragmentInput}");
		}
		foreach (HlslStageMember parameter in fragmentParameters)
		{
			parameters.Add($"{parameter.Type} {parameter.Name} : {parameter.Semantic}");
		}
		string functionAttributes = fragment?.ForceEarlyDepthStencil == true ? "[earlydepthstencil] " : string.Empty;
		string returnType = FragmentReturnsNothing ? "void" : fragmentOutput.Name;
		string declaration = $"{functionAttributes}{returnType} {HlslVariantWriter.FragmentFunctionName}({string.Join(", ", parameters)})";
		if (fragment is null)
		{
			return WriteStub(indent, declaration, fragmentOutput.Name);
		}

		List<string> prologue = [];
		IEnumerable<(int Register, string Value)> registers = HlslStageStructs.BuildRegisters(fragment.Inputs, input => IsRasterizerGenerated(input)
			? FindSource(fragmentParameters, input, string.Empty)
			: fragmentInput is null ? null : FindSource(fragmentInput, input, $"{FragmentInput}."));
		foreach ((int register, string value) in registers)
		{
			prologue.Add($"float4 {UsilOperand.GetTypeShortForm(UsilOperandType.InputRegister)}{register.ToString(CultureInfo.InvariantCulture)} = {value};");
		}
		HlslStageStructs.AddOutputRegisters(prologue, fragment);
		List<string> epilogue = HlslStageStructs.CopyOutputs(fragment, fragment.Outputs, fragmentOutput.Members, ResultName);
		return WriteFunction(fragment, new HlslFunctionInterface(declaration, returnType, prologue, epilogue), indent, FragmentUnhandled);
	}

	private string WriteGeometryFunction(UShaderProgram program, int indent)
	{
		UsilStageInfo info = GetStageInfo(program);
		HlslStageStruct input = geometryInput!;
		string count = info.InputVertexCount.ToString(CultureInfo.InvariantCulture);
		string inputParameter = info.InputPrimitive.Length > 0
			? $"{input.Name} {GeometryInput}[{count}]"
			: $"InputPatch<{input.Name}, {count}> {GeometryInput}";

		StringBuilder text = new();
		text.Append(WriteAccessors(indent, GeometryFunctionName, [program], UsilOperandType.InputControlPointRegister, GetVertexInputs(program), input, GeometryInput));

		List<string> parameters = [info.InputPrimitive.Length > 0 ? $"{info.InputPrimitive} {inputParameter}" : inputParameter];
		if (UsesOperand(program, UsilOperandType.InputPrimitiveID))
		{
			parameters.Add($"uint {HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.InputPrimitiveID)} : SV_PrimitiveID");
		}
		if (UsesOperand(program, UsilOperandType.InputGSInstanceID))
		{
			parameters.Add($"uint {HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.InputGSInstanceID)} : SV_GSInstanceID");
		}

		List<string> prologue = [];
		List<HlslStreamOutput> streams = [];
		// Only a program that never emits has no output topology (see FindMissingDeclaration); any stream type compiles to the same program.
		string streamType = info.OutputStreamType.Length > 0 ? info.OutputStreamType : "TriangleStream";
		for (int i = 0; i < geometryStreams.Count; i++)
		{
			int stream = geometryStreams[i];
			HlslStageStruct output = geometryOutputs[i];
			string suffix = i == 0 ? string.Empty : stream.ToString(CultureInfo.InvariantCulture);
			string streamName = $"stream{suffix}";
			string variable = $"{ResultName}{suffix}";
			parameters.Add($"inout {streamType}<{output.Name}> {streamName}");
			prologue.Add($"{output.Name} {variable};");
			List<string> emit = HlslStageStructs.CopyOutputs(program, GetStreamOutputs(program, stream), output.Members, variable);
			emit.Add($"{streamName}.Append({variable});");
			streams.Add(new HlslStreamOutput(stream, emit, $"{streamName}.RestartStrip();"));
		}
		HlslStageStructs.AddOutputRegisters(prologue, program);

		string tabs = new('\t', indent);
		text.Append(tabs).Append("[maxvertexcount(").Append(info.MaxVertexCount.ToString(CultureInfo.InvariantCulture)).Append(")]\n");
		if (info.InstanceCount > 0)
		{
			text.Append(tabs).Append("[instance(").Append(info.InstanceCount.ToString(CultureInfo.InvariantCulture)).Append(")]\n");
		}
		string declaration = $"void {GeometryFunctionName}({string.Join(", ", parameters)})";
		text.Append(WriteFunction(program, new HlslFunctionInterface(declaration, string.Empty, prologue, [], "return;", streams), indent, GeometryUnhandled));
		return text.ToString();
	}

	/// <summary>
	/// Writes one accessor macro per register of <paramref name="elements"/> that operands of <paramref name="type"/> read,
	/// and names those operands after the call.
	/// </summary>
	/// <param name="indent">The indentation.</param>
	/// <param name="prefix">The prefix of the function names, the entry function's name.</param>
	/// <param name="programs">The programs whose operands read the array.</param>
	/// <param name="type">The operand type of the array.</param>
	/// <param name="elements">The signature of one vertex or control point.</param>
	/// <param name="source">The struct of one vertex or control point.</param>
	/// <param name="parameterName">The name of the array parameter.</param>
	private static string WriteAccessors(int indent, string prefix, IReadOnlyList<UShaderProgram> programs, UsilOperandType type, IReadOnlyList<UsilInputOutput> elements, HlslStageStruct source, string parameterName)
	{
		SortedSet<int> registers = [];
		foreach (UsilOperand operand in programs.SelectMany(GetOperands).Where(o => o.OperandType == type))
		{
			registers.Add(operand.RegisterIndex);
			string name = GetAccessorName(prefix, type, operand.RegisterIndex);
			operand.MetadataName = $"{name}({parameterName}, {GetIndexText(operand)})";
			operand.MetadataNameAssigned = true;
			operand.MetadataNameWithArray = false;
		}

		StringBuilder text = new();
		string tabs = new('\t', indent);
		Dictionary<int, string> values = HlslStageStructs.BuildRegisters(elements, element => FindSource(source, element, $"{parameterName}[(k)]."))
			.ToDictionary(r => r.Register, r => r.Value);
		foreach (int register in registers)
		{
			// A macro and not a function: an array passed to a function is copied, which turns an indexed read into a copy of every vertex.
			string value = values.GetValueOrDefault(register, "float4(0.0, 0.0, 0.0, 0.0)");
			text.Append(tabs).Append("#define ").Append(GetAccessorName(prefix, type, register)).Append('(').Append(parameterName).Append(", k) ").Append(value).Append('\n');
		}
		return text.ToString();
	}

	private static string GetAccessorName(string prefix, UsilOperandType type, int register)
	{
		return $"{prefix}_{UsilOperand.GetTypeShortForm(type)}{register.ToString(CultureInfo.InvariantCulture)}";
	}

	/// <summary>
	/// The array index of an operand as an unsigned integer expression.
	/// </summary>
	private static string GetIndexText(UsilOperand operand)
	{
		string constant = operand.ArrayIndex.ToString(CultureInfo.InvariantCulture);
		if (operand.ArrayRelative is null)
		{
			return constant;
		}
		string relative = operand.ArrayRelative.ToIndexString();
		return operand.ArrayIndex == 0 ? relative : $"{relative} + {constant}";
	}

	private static (string Expression, HlslStageMember Member)? FindSource(HlslStageStruct type, UsilInputOutput element, string prefix)
	{
		return FindSource(type.Members, element, prefix);
	}

	private static (string Expression, HlslStageMember Member)? FindSource(IReadOnlyList<HlslStageMember> members, UsilInputOutput element, string prefix)
	{
		HlslStageMember? member = HlslStageStructs.FindMember(members, element);
		return member is null ? null : ($"{prefix}{member.Name}", member);
	}

	private static string WriteFunction(UShaderProgram program, HlslFunctionInterface functionInterface, int indent, List<string> unhandled)
	{
		return Naming.HlslProgramNaming.WriteFunction(program, functionInterface, indent, unhandled);
	}

	private static string WriteStub(int indent, string declaration, string returnType)
	{
		string tabs = new('\t', indent);
		return $"{tabs}{declaration}\n{tabs}{{\n{tabs}\t{returnType} o = ({returnType})0;\n{tabs}\treturn o;\n{tabs}}}\n";
	}

	/// <summary>
	/// Every operand of a program's instructions, including relative indices.
	/// </summary>
	private static IEnumerable<UsilOperand> GetOperands(UShaderProgram program)
	{
		foreach (UsilInstruction instruction in program.Instructions)
		{
			if (instruction.DestOperand is { } dest)
			{
				foreach (UsilOperand operand in Flatten(dest))
				{
					yield return operand;
				}
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				foreach (UsilOperand operand in Flatten(source))
				{
					yield return operand;
				}
			}
		}
	}

	private static IEnumerable<UsilOperand> Flatten(UsilOperand operand)
	{
		yield return operand;
		if (operand.ArrayRelative is { } relative)
		{
			foreach (UsilOperand nested in Flatten(relative))
			{
				yield return nested;
			}
		}
		foreach (UsilOperand child in operand.Children)
		{
			foreach (UsilOperand nested in Flatten(child))
			{
				yield return nested;
			}
		}
	}

	/// <summary>
	/// Whether any instruction of <paramref name="program"/> reads or writes an operand of <paramref name="type"/>.
	/// </summary>
	private static bool UsesOperand(UShaderProgram program, UsilOperandType type)
	{
		return GetOperands(program).Any(o => o.OperandType == type);
	}
}
