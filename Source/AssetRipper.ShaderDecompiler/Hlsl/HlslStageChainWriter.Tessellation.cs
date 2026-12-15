using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The hull and domain functions of <see cref="HlslStageChainWriter"/>.
/// </summary>
internal sealed partial class HlslStageChainWriter
{
	private string WriteHullFunctions(UShaderProgram program, int indent)
	{
		UsilStageInfo info = program.StageInfo ?? new UsilStageInfo();
		HlslStageStruct input = hullInput!;
		HlslStageStruct output = hullOutput!;
		HlslStageStruct constants = hullPatchConstants!;
		int inputCount = Math.Max(info.InputControlPointCount, 1);
		int outputCount = info.OutputControlPointCount > 0 ? info.OutputControlPointCount : inputCount;
		int constantCount = Math.Max(info.PatchConstantRegisterCount, 1);
		string inputPatch = $"InputPatch<{input.Name}, {inputCount.ToString(CultureInfo.InvariantCulture)}> {InputPatchName}";
		string outputPatch = $"OutputPatch<{output.Name}, {outputCount.ToString(CultureInfo.InvariantCulture)}> {OutputPatchName}";
		string constantArray = $"{PatchConstantArray}[{constantCount.ToString(CultureInfo.InvariantCulture)}]";
		List<UShaderProgram> phases = info.Phases.Select(p => p.Program).ToList();
		string primitiveId = HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.InputPrimitiveID);

		StringBuilder text = new();
		text.Append(WriteAccessors(indent, HullFunctionName, [program, .. phases], UsilOperandType.InputControlPointRegister, GetVertexInputs(program), input, InputPatchName));
		text.Append(WriteAccessors(indent, HullFunctionName, phases, UsilOperandType.OutputControlPointRegister, program.Outputs, output, OutputPatchName));

		// Each phase is a function; the patch constant function calls them in program order.
		bool usesOutputPatch = phases.Any(p => UsesOperand(p, UsilOperandType.OutputControlPointRegister));
		bool usesPrimitiveId = phases.Any(p => UsesOperand(p, UsilOperandType.InputPrimitiveID));
		List<string> calls = [];
		int forks = 0;
		int joins = 0;
		foreach (UsilHullPhase phase in info.Phases)
		{
			string name = phase.IsJoin
				? $"{HullFunctionName}_join{(joins++).ToString(CultureInfo.InvariantCulture)}"
				: $"{HullFunctionName}_fork{(forks++).ToString(CultureInfo.InvariantCulture)}";
			UsilOperandType instanceType = phase.IsJoin ? UsilOperandType.InputJoinInstanceID : UsilOperandType.InputForkInstanceID;
			string instanceName = HlslNamingUtils.GetSpecialInputOutputName(instanceType);
			List<string> parameters = [];
			List<string> arguments = [];
			if (UsesOperand(phase.Program, UsilOperandType.InputControlPointRegister))
			{
				parameters.Add(inputPatch);
				arguments.Add(InputPatchName);
			}
			if (UsesOperand(phase.Program, UsilOperandType.OutputControlPointRegister))
			{
				parameters.Add(outputPatch);
				arguments.Add(OutputPatchName);
			}
			if (UsesOperand(phase.Program, UsilOperandType.InputPrimitiveID))
			{
				parameters.Add($"uint {primitiveId}");
				arguments.Add(primitiveId);
			}
			bool usesInstance = UsesOperand(phase.Program, instanceType);
			if (usesInstance)
			{
				parameters.Add($"uint {instanceName}");
				arguments.Add(phase.InstanceCount > 1 ? "f" : "0u");
			}
			parameters.Add($"inout float4 {constantArray}");
			arguments.Add(PatchConstantArray);

			string declaration = $"void {name}({string.Join(", ", parameters)})";
			text.Append(WriteFunction(phase.Program, new HlslFunctionInterface(declaration, string.Empty, [], [], "return;"), indent, HullUnhandled));

			string call = $"{name}({string.Join(", ", arguments)});";
			if (phase.InstanceCount > 1)
			{
				calls.Add($"[unroll] for (uint f = 0u; f < {phase.InstanceCount.ToString(CultureInfo.InvariantCulture)}u; f++)");
				calls.Add("{");
				calls.Add($"\t{call}");
				calls.Add("}");
			}
			else
			{
				calls.Add(call);
			}
		}

		string tabs = new('\t', indent);
		List<string> patchParameters = [inputPatch];
		if (usesOutputPatch)
		{
			patchParameters.Add(outputPatch);
		}
		if (usesPrimitiveId)
		{
			patchParameters.Add($"uint {primitiveId} : SV_PrimitiveID");
		}
		text.Append(tabs).Append(constants.Name).Append(' ').Append(PatchConstantFunctionName).Append('(').Append(string.Join(", ", patchParameters)).Append(")\n");
		text.Append(tabs).Append("{\n");
		text.Append(tabs).Append('\t').Append(constants.Name).Append(' ').Append(ResultName).Append(";\n");
		text.Append(tabs).Append("\tfloat4 ").Append(constantArray).Append(";\n");
		text.Append(tabs).Append("\t[unroll] for (uint k = 0u; k < ").Append(constantCount.ToString(CultureInfo.InvariantCulture)).Append("u; k++)\n");
		text.Append(tabs).Append("\t{\n");
		text.Append(tabs).Append("\t\t").Append(PatchConstantArray).Append("[k] = 0.0;\n");
		text.Append(tabs).Append("\t}\n");
		foreach (string call in calls)
		{
			text.Append(tabs).Append('\t').Append(call).Append('\n');
		}
		foreach (HlslStageMember member in constants.Members)
		{
			string value = member.Source is { Register: >= 0 } element
				? HlslStageStructs.ReadLanes($"{PatchConstantArray}[{element.Register.ToString(CultureInfo.InvariantCulture)}]", element, member, UsilValueKind.Float)
				: "0";
			text.Append(tabs).Append('\t').Append(ResultName).Append('.').Append(member.Name).Append(" = ").Append(value).Append(";\n");
		}
		text.Append(tabs).Append("\treturn ").Append(ResultName).Append(";\n");
		text.Append(tabs).Append("}\n");

		// The control point function, with the attributes that describe the whole hull program.
		text.Append(tabs).Append("[domain(\"").Append(info.Domain.Length > 0 ? info.Domain : "tri").Append("\")]\n");
		text.Append(tabs).Append("[partitioning(\"").Append(info.Partitioning.Length > 0 ? info.Partitioning : "integer").Append("\")]\n");
		text.Append(tabs).Append("[outputtopology(\"").Append(info.OutputTopology.Length > 0 ? info.OutputTopology : "triangle_cw").Append("\")]\n");
		text.Append(tabs).Append("[outputcontrolpoints(").Append(outputCount.ToString(CultureInfo.InvariantCulture)).Append(")]\n");
		text.Append(tabs).Append("[patchconstantfunc(\"").Append(PatchConstantFunctionName).Append("\")]\n");
		if (info.MaxTessFactor is { } maxTessFactor)
		{
			text.Append(tabs).Append("[maxtessfactor(").Append(UsilOperand.FormatFloat(maxTessFactor)).Append(")]\n");
		}
		string controlPointId = HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.OutputControlPointID);
		List<string> controlPointParameters = [inputPatch, $"uint {controlPointId} : SV_OutputControlPointID"];
		if (UsesOperand(program, UsilOperandType.InputPrimitiveID))
		{
			controlPointParameters.Add($"uint {primitiveId} : SV_PrimitiveID");
		}
		string controlPointDeclaration = $"{output.Name} {HullFunctionName}({string.Join(", ", controlPointParameters)})";
		if (info.HasControlPointPhase)
		{
			List<string> prologue = [];
			HlslStageStructs.AddOutputRegisters(prologue, program);
			List<string> epilogue = HlslStageStructs.CopyOutputs(program, program.Outputs, output.Members, ResultName);
			text.Append(WriteFunction(program, new HlslFunctionInterface(controlPointDeclaration, output.Name, prologue, epilogue), indent, HullUnhandled));
		}
		else
		{
			// Without a control point phase the program passes its input control points through.
			text.Append(tabs).Append(controlPointDeclaration).Append('\n');
			text.Append(tabs).Append("{\n");
			if (ReferenceEquals(input, output))
			{
				text.Append(tabs).Append("\treturn ").Append(InputPatchName).Append('[').Append(controlPointId).Append("];\n");
			}
			else
			{
				text.Append(tabs).Append('\t').Append(output.Name).Append(' ').Append(ResultName).Append(";\n");
				foreach (HlslStageMember member in output.Members)
				{
					HlslStageMember? source = member.Source is null ? null : HlslStageStructs.FindMember(input.Members, member.Source);
					string value = source is not null && string.Equals(source.Type, member.Type, StringComparison.Ordinal)
						? $"{InputPatchName}[{controlPointId}].{source.Name}"
						: "0";
					text.Append(tabs).Append('\t').Append(ResultName).Append('.').Append(member.Name).Append(" = ").Append(value).Append(";\n");
				}
				text.Append(tabs).Append("\treturn ").Append(ResultName).Append(";\n");
			}
			text.Append(tabs).Append("}\n");
		}
		return text.ToString();
	}

	private string WriteDomainFunction(UShaderProgram program, int indent)
	{
		UsilStageInfo info = program.StageInfo ?? new UsilStageInfo();
		HlslStageStruct input = domainInput!;
		HlslStageStruct output = domainOutput!;
		HlslStageStruct? constants = domainPatchConstants;
		int count = Math.Max(info.InputControlPointCount, 1);
		string outputPatch = $"OutputPatch<{input.Name}, {count.ToString(CultureInfo.InvariantCulture)}> {OutputPatchName}";
		string domainName = info.Domain.Length > 0 ? info.Domain : "tri";

		StringBuilder text = new();
		text.Append(WriteAccessors(indent, DomainFunctionName, [program], UsilOperandType.InputControlPointRegister, GetVertexInputs(program), input, OutputPatchName));

		List<string> parameters = [];
		List<string> prologue = [];
		if (constants is not null && info.PatchConstants.Count > 0)
		{
			parameters.Add($"{constants.Name} {PatchConstantInput}");
			int constantCount = Math.Max(info.PatchConstantRegisterCount, 1);
			prologue.Add($"float4 {PatchConstantArray}[{constantCount.ToString(CultureInfo.InvariantCulture)}];");
			HashSet<int> filled = [];
			foreach ((int register, string value) in HlslStageStructs.BuildRegisters(info.PatchConstants, element => FindSource(constants, element, $"{PatchConstantInput}.")))
			{
				prologue.Add($"{PatchConstantArray}[{register.ToString(CultureInfo.InvariantCulture)}] = {value};");
				filled.Add(register);
			}
			for (int register = 0; register < constantCount; register++)
			{
				if (!filled.Contains(register))
				{
					prologue.Add($"{PatchConstantArray}[{register.ToString(CultureInfo.InvariantCulture)}] = 0.0;");
				}
			}
		}
		parameters.Add(outputPatch);
		string locationType = string.Equals(domainName, "tri", StringComparison.Ordinal) ? "float3" : "float2";
		parameters.Add($"{locationType} {UsilOperand.GetTypeShortForm(UsilOperandType.InputDomainPoint)} : SV_DomainLocation");
		if (UsesOperand(program, UsilOperandType.InputPrimitiveID))
		{
			parameters.Add($"uint {HlslNamingUtils.GetSpecialInputOutputName(UsilOperandType.InputPrimitiveID)} : SV_PrimitiveID");
		}
		HlslStageStructs.AddOutputRegisters(prologue, program);
		List<string> epilogue = HlslStageStructs.CopyOutputs(program, program.Outputs, output.Members, ResultName);

		string tabs = new('\t', indent);
		text.Append(tabs).Append("[domain(\"").Append(domainName).Append("\")]\n");
		string declaration = $"{output.Name} {DomainFunctionName}({string.Join(", ", parameters)})";
		text.Append(WriteFunction(program, new HlslFunctionInterface(declaration, output.Name, prologue, epilogue), indent, DomainUnhandled));
		return text.ToString();
	}
}
