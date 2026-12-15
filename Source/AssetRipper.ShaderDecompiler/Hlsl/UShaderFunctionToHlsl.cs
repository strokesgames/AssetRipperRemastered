using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes a <see cref="UShaderProgram"/> as HLSL: the input and output structs and the entry function.
/// </summary>
/// <remarks>
/// Integer values are carried as numbers in float registers, as the converter produces them.
/// Instructions without a writer are emitted as comments and listed in <see cref="UnhandledInstructions"/>.
/// </remarks>
internal sealed class UShaderFunctionToHlsl
{
	private readonly UShaderProgram program;
	private readonly StringBuilder stringBuilder = new();
	private readonly string baseIndent;
	private int indentLevel;

	/// <summary>
	/// Creates a writer for <paramref name="shader"/>.
	/// </summary>
	/// <param name="shader">The program.</param>
	/// <param name="indentDepth">The number of tabs every line starts with.</param>
	public UShaderFunctionToHlsl(UShaderProgram shader, int indentDepth)
	{
		program = shader;
		baseIndent = new string('\t', indentDepth);
	}

	/// <summary>
	/// The instructions that had no HLSL writer, as USIL text.
	/// </summary>
	public List<string> UnhandledInstructions { get; } = [];

	/// <summary>
	/// The name of the vertex entry function.
	/// </summary>
	public string VertexFunctionName { get; set; } = "vert";

	/// <summary>
	/// The name of the fragment entry function.
	/// </summary>
	public string FragmentFunctionName { get; set; } = "frag";

	/// <summary>
	/// Writes the input and output structs.
	/// </summary>
	public string WriteStruct()
	{
		stringBuilder.Clear();
		if (program.ShaderFunctionType == UShaderFunctionType.Vertex)
		{
			WriteStruct("appdata", program.Inputs);
			WriteStruct(UsilConstants.VertexToFragmentStructName, program.Outputs);
		}
		else if (program.ShaderFunctionType == UShaderFunctionType.Fragment)
		{
			WriteStruct(UsilConstants.FragmentOutputStructName, program.Outputs);
		}
		return stringBuilder.ToString();
	}

	private void WriteStruct(string name, List<UsilInputOutput> members)
	{
		AppendLine($"struct {name}");
		AppendLine("{");
		indentLevel++;
		foreach (UsilInputOutput member in members)
		{
			AppendLine($"{member.Format} {member.Name} : {member.Type};");
		}
		indentLevel--;
		AppendLine("};");
	}

	/// <summary>
	/// Writes the entry function.
	/// </summary>
	public string WriteFunction()
	{
		stringBuilder.Clear();
		UnhandledInstructions.Clear();

		WriteFunctionDefinition();
		WriteLocals();
		foreach (UsilInstruction instruction in program.Instructions)
		{
			WriteInstruction(instruction);
		}
		indentLevel--;
		AppendLine("}");

		return stringBuilder.ToString();
	}

	private void WriteFunctionDefinition()
	{
		if (program.ShaderFunctionType == UShaderFunctionType.Vertex)
		{
			AppendLine($"{UsilConstants.VertexToFragmentStructName} {VertexFunctionName}(appdata {UsilConstants.VertexInputName})");
		}
		else
		{
			string arguments = $"{UsilConstants.VertexToFragmentStructName} {UsilConstants.FragmentInputName}";
			UsilInputOutput? frontFace = program.Inputs.FirstOrDefault(i => string.Equals(i.Type, "SV_IsFrontFace", StringComparison.Ordinal));
			if (frontFace is not null)
			{
				// The front face flag is not interpolated, so it is a separate parameter rather than a v2f member.
				arguments += $", bool {frontFace.Name} : SV_IsFrontFace";
			}
			AppendLine($"{UsilConstants.FragmentOutputStructName} {FragmentFunctionName}({arguments})");
		}
		AppendLine("{");
		indentLevel++;
	}

	private void WriteLocals()
	{
		foreach (UsilLocal local in program.Locals)
		{
			if (local.IsArray && local.DefaultValues.Count > 0)
			{
				AppendLine($"{local.Type} {local.Name}[{local.DefaultValues.Count}] = {{");
				indentLevel++;
				for (int i = 0; i < local.DefaultValues.Count; i++)
				{
					string comma = i != local.DefaultValues.Count - 1 ? "," : string.Empty;
					AppendLine($"{local.DefaultValues[i]}{comma}");
				}
				indentLevel--;
				AppendLine("};");
			}
			else if (local.IsArray)
			{
				AppendLine($"{local.Type} {local.Name}[{local.ArrayLength}];");
			}
			else
			{
				AppendLine($"{local.Type} {local.Name};");
			}
		}
	}

	private void WriteInstruction(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		switch (inst.InstructionType)
		{
			case UsilInstructionType.Move:
				Assign(inst, WrapSaturate(inst, $"{s[0]}"));
				break;
			case UsilInstructionType.MoveConditional:
				Assign(inst, WrapSaturate(inst, $"{s[0]} ? {s[1]} : {s[2]}"));
				break;
			case UsilInstructionType.Add:
				Assign(inst, WrapSaturate(inst, $"{s[0]} + {s[1]}"));
				break;
			case UsilInstructionType.Subtract:
				Assign(inst, WrapSaturate(inst, $"{s[0]} - {s[1]}"));
				break;
			case UsilInstructionType.Multiply:
				Assign(inst, WrapSaturate(inst, $"{s[0]} * {s[1]}"));
				break;
			case UsilInstructionType.Divide:
				Assign(inst, inst.IsIntUnsigned
					? $"{AsUInt(s[0])} / {AsUInt(s[1])}"
					: WrapSaturate(inst, $"{s[0]} / {s[1]}"));
				break;
			case UsilInstructionType.Remainder:
				Assign(inst, $"{AsUInt(s[0])} % {AsUInt(s[1])}");
				break;
			case UsilInstructionType.MultiplyAdd:
				Assign(inst, WrapSaturate(inst, $"{s[0]} * {s[1]} + {s[2]}"));
				break;
			case UsilInstructionType.And:
				Assign(inst, $"{AsUInt(s[0])} & {AsUInt(s[1])}");
				break;
			case UsilInstructionType.Or:
				Assign(inst, $"{AsUInt(s[0])} | {AsUInt(s[1])}");
				break;
			case UsilInstructionType.Xor:
				Assign(inst, $"{AsUInt(s[0])} ^ {AsUInt(s[1])}");
				break;
			case UsilInstructionType.Not:
				Assign(inst, $"~{AsUInt(s[0])}");
				break;
			case UsilInstructionType.Minimum:
				Assign(inst, WrapSaturate(inst, $"min({s[0]}, {s[1]})"));
				break;
			case UsilInstructionType.Maximum:
				Assign(inst, WrapSaturate(inst, $"max({s[0]}, {s[1]})"));
				break;
			case UsilInstructionType.SquareRoot:
				Assign(inst, WrapSaturate(inst, $"sqrt({s[0]})"));
				break;
			case UsilInstructionType.SquareRootReciprocal:
				Assign(inst, WrapSaturate(inst, $"rsqrt({s[0]})"));
				break;
			case UsilInstructionType.Logarithm2:
				Assign(inst, WrapSaturate(inst, $"log2({s[0]})"));
				break;
			case UsilInstructionType.Exponent2:
				Assign(inst, WrapSaturate(inst, $"exp2({s[0]})"));
				break;
			case UsilInstructionType.ToThePower:
				Assign(inst, WrapSaturate(inst, $"pow({s[0]}, {s[1]})"));
				break;
			case UsilInstructionType.Reciprocal:
				Assign(inst, WrapSaturate(inst, $"rcp({s[0]})"));
				break;
			case UsilInstructionType.Fractional:
				Assign(inst, WrapSaturate(inst, $"frac({s[0]})"));
				break;
			case UsilInstructionType.Floor:
				Assign(inst, WrapSaturate(inst, $"floor({s[0]})"));
				break;
			case UsilInstructionType.Ceiling:
				Assign(inst, WrapSaturate(inst, $"ceil({s[0]})"));
				break;
			case UsilInstructionType.Round:
				Assign(inst, WrapSaturate(inst, $"round({s[0]})"));
				break;
			case UsilInstructionType.Truncate:
				Assign(inst, WrapSaturate(inst, $"trunc({s[0]})"));
				break;
			case UsilInstructionType.IntToFloat:
				Assign(inst, $"float{Size(s[0])}({AsInt(s[0])})");
				break;
			case UsilInstructionType.UIntToFloat:
				Assign(inst, $"float{Size(s[0])}({AsUInt(s[0])})");
				break;
			case UsilInstructionType.FloatToInt:
				Assign(inst, $"int{Size(s[0])}({s[0]})");
				break;
			case UsilInstructionType.FloatToUInt:
				Assign(inst, $"uint{Size(s[0])}({s[0]})");
				break;
			case UsilInstructionType.Negate:
				Assign(inst, $"-{s[0]}");
				break;
			case UsilInstructionType.Clamp:
				Assign(inst, $"clamp({s[0]}, {s[1]}, {s[2]})");
				break;
			case UsilInstructionType.ClampUInt:
				Assign(inst, $"clamp({AsUInt(s[0])}, {AsUInt(s[1])}, {AsUInt(s[2])})");
				break;
			case UsilInstructionType.Sine:
				Assign(inst, WrapSaturate(inst, $"sin({s[0]})"));
				break;
			case UsilInstructionType.Cosine:
				Assign(inst, WrapSaturate(inst, $"cos({s[0]})"));
				break;
			case UsilInstructionType.ShiftLeft:
				Assign(inst, $"{IntegerOperand(s[0], inst.IsIntUnsigned)} << {IntegerOperand(s[1], true)}");
				break;
			case UsilInstructionType.ShiftRight:
				Assign(inst, $"{IntegerOperand(s[0], inst.IsIntUnsigned)} >> {IntegerOperand(s[1], true)}");
				break;
			case UsilInstructionType.BitFieldExtractUnsigned:
				Assign(inst, $"({AsUInt(s[2])} >> {AsUInt(s[1])}) & ((1u << {AsUInt(s[0])}) - 1u)");
				break;
			case UsilInstructionType.BitFieldExtractSigned:
				Assign(inst, $"({AsInt(s[2])} << (32 - {AsInt(s[0])} - {AsInt(s[1])})) >> (32 - {AsInt(s[0])})");
				break;
			case UsilInstructionType.BitFieldInsert:
				{
					string mask = $"(((1u << {AsUInt(s[0])}) - 1u) << {AsUInt(s[1])})";
					Assign(inst, $"(({AsUInt(s[2])} << {AsUInt(s[1])}) & {mask}) | ({AsUInt(s[3])} & ~{mask})");
				}
				break;
			case UsilInstructionType.BitReverse:
				Assign(inst, $"reversebits({AsUInt(s[0])})");
				break;
			case UsilInstructionType.CountBits:
				Assign(inst, $"countbits({AsUInt(s[0])})");
				break;
			case UsilInstructionType.FirstBitLow:
				Assign(inst, $"firstbitlow({AsUInt(s[0])})");
				break;
			case UsilInstructionType.FirstBitHigh:
				Assign(inst, $"firstbithigh({AsUInt(s[0])})");
				break;
			case UsilInstructionType.FirstBitHighSigned:
				Assign(inst, $"firstbithigh({AsInt(s[0])})");
				break;
			case UsilInstructionType.HalfToFloat:
				Assign(inst, $"f16tof32({AsUInt(s[0])})");
				break;
			case UsilInstructionType.FloatToHalf:
				Assign(inst, $"f32tof16({s[0]})");
				break;
			case UsilInstructionType.DotProduct2:
			case UsilInstructionType.DotProduct3:
			case UsilInstructionType.DotProduct4:
				Assign(inst, WrapSaturate(inst, $"dot({s[0]}, {s[1]})"));
				break;
			case UsilInstructionType.Sample:
			case UsilInstructionType.SampleComparison:
			case UsilInstructionType.SampleComparisonLODZero:
				WriteSample(inst);
				break;
			case UsilInstructionType.SampleLOD:
			case UsilInstructionType.SampleLODBias:
				WriteSampleLod(inst);
				break;
			case UsilInstructionType.SampleDerivative:
				WriteSampleDerivative(inst);
				break;
			case UsilInstructionType.LoadResource:
				Assign(inst, $"{TextureName(s[1], null)}.Load({AsInt(s[0])}){ResultSwizzle(inst, s[1])}");
				break;
			case UsilInstructionType.LoadResourceMultisampled:
				Assign(inst, s.Count > 2
					? $"{TextureName(s[1], null)}.Load({AsInt(s[0])}, {AsInt(s[2])}){ResultSwizzle(inst, s[1])}"
					: $"{TextureName(s[1], null)}.Load({AsInt(s[0])}, 0){ResultSwizzle(inst, s[1])}");
				break;
			case UsilInstructionType.LoadResourceRaw:
				Assign(inst, $"asfloat({TextureName(s[1], null)}.Load4({AsUInt(s[0])}){ResultSwizzle(inst, s[1])})");
				break;
			case UsilInstructionType.LoadResourceStructured:
				WriteLoadStructured(inst);
				break;
			case UsilInstructionType.Discard:
				AppendLine($"{CommentString(inst)}discard;");
				break;
			case UsilInstructionType.ResourceDimensionInfo:
			case UsilInstructionType.GetDimensions:
				WriteResourceDimensionInfo(inst);
				break;
			case UsilInstructionType.SampleCountInfo:
				AppendLine($"{CommentString(inst)}{inst.DestOperand} = GetRenderTargetSampleCount();");
				break;
			case UsilInstructionType.DerivativeRenderTargetX:
				Assign(inst, WrapSaturate(inst, $"ddx({s[0]})"));
				break;
			case UsilInstructionType.DerivativeRenderTargetY:
				Assign(inst, WrapSaturate(inst, $"ddy({s[0]})"));
				break;
			case UsilInstructionType.DerivativeRenderTargetXCoarse:
				Assign(inst, WrapSaturate(inst, $"ddx_coarse({s[0]})"));
				break;
			case UsilInstructionType.DerivativeRenderTargetYCoarse:
				Assign(inst, WrapSaturate(inst, $"ddy_coarse({s[0]})"));
				break;
			case UsilInstructionType.DerivativeRenderTargetXFine:
				Assign(inst, WrapSaturate(inst, $"ddx_fine({s[0]})"));
				break;
			case UsilInstructionType.DerivativeRenderTargetYFine:
				Assign(inst, WrapSaturate(inst, $"ddy_fine({s[0]})"));
				break;
			case UsilInstructionType.IfTrue:
				AppendLine($"{CommentString(inst)}if ({s[0]}) {{");
				indentLevel++;
				break;
			case UsilInstructionType.IfFalse:
				AppendLine($"{CommentString(inst)}if (!({s[0]})) {{");
				indentLevel++;
				break;
			case UsilInstructionType.Else:
				indentLevel--;
				AppendLine($"{CommentString(inst)}}} else {{");
				indentLevel++;
				break;
			case UsilInstructionType.EndIf:
			case UsilInstructionType.EndLoop:
			case UsilInstructionType.EndSwitch:
				indentLevel--;
				AppendLine($"{CommentString(inst)}}}");
				break;
			case UsilInstructionType.Loop:
				AppendLine($"{CommentString(inst)}while (true) {{");
				indentLevel++;
				break;
			case UsilInstructionType.Break:
				AppendLine($"{CommentString(inst)}break;");
				break;
			case UsilInstructionType.Continue:
				AppendLine($"{CommentString(inst)}continue;");
				break;
			case UsilInstructionType.ForLoop:
				WriteForLoop(inst);
				break;
			case UsilInstructionType.Switch:
				AppendLine($"{CommentString(inst)}switch ({IntegerOperand(s[0], false)}) {{");
				indentLevel++;
				break;
			case UsilInstructionType.Case:
				AppendLine($"{CommentString(inst)}case {s[0]}:");
				break;
			case UsilInstructionType.Default:
				AppendLine($"{CommentString(inst)}default:");
				break;
			case UsilInstructionType.Equal:
				Assign(inst, $"{s[0]} == {s[1]}");
				break;
			case UsilInstructionType.NotEqual:
				Assign(inst, $"{s[0]} != {s[1]}");
				break;
			case UsilInstructionType.LessThan:
				Assign(inst, $"{s[0]} < {s[1]}");
				break;
			case UsilInstructionType.LessThanOrEqual:
				Assign(inst, $"{s[0]} <= {s[1]}");
				break;
			case UsilInstructionType.GreaterThan:
				Assign(inst, $"{s[0]} > {s[1]}");
				break;
			case UsilInstructionType.GreaterThanOrEqual:
				Assign(inst, $"{s[0]} >= {s[1]}");
				break;
			case UsilInstructionType.Return:
				{
					string outputName = program.ShaderFunctionType == UShaderFunctionType.Vertex
						? UsilConstants.VertexOutputLocalName
						: UsilConstants.FragmentOutputLocalName;
					AppendLine($"{CommentString(inst)}return {outputName};");
				}
				break;
			case UsilInstructionType.MultiplyMatrixByVector:
				Assign(inst, $"mul({s[0]}, {s[1]})");
				break;
			case UsilInstructionType.Comment:
				AppendLine($"//{inst.DestOperand?.Comment}");
				break;
			default:
				UnhandledInstructions.Add(inst.ToString());
				AppendLine($"// Unhandled: {inst}");
				break;
		}
	}

	private void WriteSample(UsilInstruction inst)
	{
		// Every texture is declared with its own sampler, so samples that borrow another texture's sampler state
		// (sampler type 1) are written like ordinary samples.
		List<UsilOperand> s = inst.SrcOperands;
		UsilOperand samplerOperand = s[2];
		string texture = TextureName(s[1], samplerOperand);
		string arguments = $"{texture}, {s[0]}";
		string value = samplerOperand.OperandType switch
		{
			UsilOperandType.Sampler3D => $"tex3D({arguments})",
			UsilOperandType.SamplerCube => $"texCUBE({arguments})",
			UsilOperandType.Sampler2DArray or UsilOperandType.SamplerCubeArray => $"{texture}.Sample({SamplerStateName(texture)}, {s[0]})",
			_ => $"tex2D({arguments})",
		};
		if (inst.InstructionType is UsilInstructionType.SampleComparison or UsilInstructionType.SampleComparisonLODZero)
		{
			value = $"{value} /* compare with {s[3]} */";
		}
		Assign(inst, $"{value}{ResultSwizzle(inst, s[1])}");
	}

	private void WriteSampleLod(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		UsilOperand samplerOperand = s[2];
		string texture = TextureName(s[1], samplerOperand);
		string coordinates = s[0].Mask.Length switch
		{
			1 => $"float4({s[0]}, 0, 0, {s[3]})",
			2 => $"float4({s[0]}, 0, {s[3]})",
			_ => $"float4({s[0]}, {s[3]})",
		};
		string arguments = $"{texture}, {coordinates}";
		bool isBias = inst.InstructionType == UsilInstructionType.SampleLODBias;
		string value = samplerOperand.OperandType switch
		{
			UsilOperandType.Sampler3D => isBias ? $"tex3Dbias({arguments})" : $"tex3Dlod({arguments})",
			UsilOperandType.SamplerCube => isBias ? $"texCUBEbias({arguments})" : $"texCUBElod({arguments})",
			UsilOperandType.Sampler2DArray or UsilOperandType.SamplerCubeArray => isBias
				? $"{texture}.SampleBias({SamplerStateName(texture)}, {s[0]}, {s[3]})"
				: $"{texture}.SampleLevel({SamplerStateName(texture)}, {s[0]}, {s[3]})",
			_ => isBias ? $"tex2Dbias({arguments})" : $"tex2Dlod({arguments})",
		};
		Assign(inst, $"{value}{ResultSwizzle(inst, s[1])}");
	}

	/// <summary>
	/// The sampler state declared for a texture that is written with object syntax.
	/// </summary>
	public static string SamplerStateName(string texture) => $"sampler{texture}";

	private void WriteSampleDerivative(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		UsilOperand samplerOperand = s[2];
		string arguments = $"{TextureName(s[1], samplerOperand)}, {s[0]}, {s[3]}, {s[4]}";
		string value = samplerOperand.OperandType switch
		{
			UsilOperandType.Sampler3D => $"tex3Dgrad({arguments})",
			UsilOperandType.SamplerCube => $"texCUBEgrad({arguments})",
			_ => $"tex2Dgrad({arguments})",
		};
		Assign(inst, $"{value}{ResultSwizzle(inst, s[1])}");
	}

	private void WriteLoadStructured(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		string offset = s[1].OperandType == UsilOperandType.ImmediateInt && s[1].ImmInt.Length > 0
			? (s[1].ImmInt[0] / 4).ToString(CultureInfo.InvariantCulture)
			: $"{AsUInt(s[1])} / 4";
		Assign(inst, $"asfloat({s[2].ToString(true)}.Load({AsUInt(s[0])}))/* dword {offset} */");
	}

	private void WriteResourceDimensionInfo(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		UsilOperand resource = s[0];
		UsilOperand mipLevel = s[1];
		UsilOperand width = s[2];
		UsilOperand height = s[3];
		UsilOperand depthOrArraySize = s[4];
		UsilOperand mipCount = s[5];

		bool mipIsZero = (mipLevel.OperandType == UsilOperandType.ImmediateFloat && mipLevel.ImmFloat.Length > 0 && mipLevel.ImmFloat[0] == 0)
			|| (mipLevel.OperandType == UsilOperandType.ImmediateInt && mipLevel.ImmInt.Length > 0 && mipLevel.ImmInt[0] == 0);

		List<string> arguments = [];
		if (mipIsZero && mipCount.OperandType == UsilOperandType.Null)
		{
			arguments.Add(width.ToString());
			AddIfPresent(arguments, height);
			AddIfPresent(arguments, depthOrArraySize);
		}
		else
		{
			arguments.Add(AsUInt(mipLevel));
			arguments.Add(width.ToString());
			AddIfPresent(arguments, height);
			AddIfPresent(arguments, depthOrArraySize);
			arguments.Add(mipCount.OperandType != UsilOperandType.Null ? mipCount.ToString() : UsilGetDimensionsFixer.ExtraLocalName);
		}
		AppendLine($"{CommentString(inst)}{resource.ToString(true)}.GetDimensions({string.Join(", ", arguments)});");

		static void AddIfPresent(List<string> list, UsilOperand operand)
		{
			if (operand.OperandType != UsilOperandType.Null)
			{
				list.Add(operand.ToString());
			}
		}
	}

	private void WriteForLoop(UsilInstruction inst)
	{
		UsilOperand iterator = inst.SrcOperands[0];
		UsilOperand comparand = inst.SrcOperands[1];
		UsilInstructionType compareType = (UsilInstructionType)inst.SrcOperands[2].ImmInt[0];
		UsilNumberType numberType = (UsilNumberType)inst.SrcOperands[3].ImmInt[0];
		float step = inst.SrcOperands[4].ImmFloat[0];
		int depth = inst.SrcOperands[5].ImmInt[0];

		string typeName = numberType switch
		{
			UsilNumberType.Int => "int",
			UsilNumberType.UnsignedInt => "uint",
			_ => "float",
		};
		string iteratorName = depth < UsilConstants.IterationChars.Length
			? UsilConstants.IterationChars[depth].ToString()
			: $"iter{depth}";
		string comparison = compareType switch
		{
			UsilInstructionType.Equal => "==",
			UsilInstructionType.NotEqual => "!=",
			UsilInstructionType.GreaterThan => ">",
			UsilInstructionType.GreaterThanOrEqual => ">=",
			UsilInstructionType.LessThan => "<",
			_ => "<=",
		};
		AppendLine($"{CommentString(inst)}for ({typeName} {iteratorName} = {iterator}; {iteratorName} {comparison} {comparand}; {iteratorName} += {UsilOperand.FormatFloat(step)}) {{");
		indentLevel++;
	}

	private static string TextureName(UsilOperand resource, UsilOperand? sampler)
	{
		// The resource register says which texture is read; the sampler may belong to another texture when samplers are shared.
		if (resource.MetadataNameAssigned && resource.MetadataName is not null)
		{
			return resource.MetadataName;
		}
		return sampler?.ToString(true) ?? resource.ToString(true);
	}

	private static string ResultSwizzle(UsilInstruction inst, UsilOperand resource)
	{
		// The resource operand's mask holds the components of the texel that land in the destination lanes.
		if (resource.Mask.Length == 0 || inst.DestOperand is null)
		{
			return string.Empty;
		}
		StringBuilder builder = new(".");
		foreach (int component in resource.Mask)
		{
			if (component is < 0 or > 3)
			{
				return string.Empty;
			}
			builder.Append(UsilConstants.MaskChars[component]);
		}
		string swizzle = builder.ToString();
		return swizzle == ".xyzw" ? string.Empty : swizzle;
	}

	private static string Size(UsilOperand operand)
	{
		int count = operand.GetValueCount();
		return count <= 1 ? string.Empty : count.ToString(CultureInfo.InvariantCulture);
	}

	private static string AsUInt(UsilOperand operand)
	{
		if (operand.OperandType == UsilOperandType.ImmediateInt)
		{
			return operand.ImmInt.Length == 1 ? $"{UsilOperand.FormatInt(operand.ImmInt[0])}u" : $"uint{Size(operand)}({operand})";
		}
		return $"uint{Size(operand)}({operand})";
	}

	private static string AsInt(UsilOperand operand)
	{
		if (operand.OperandType == UsilOperandType.ImmediateInt)
		{
			return operand.ToString();
		}
		return $"int{Size(operand)}({operand})";
	}

	private static string IntegerOperand(UsilOperand operand, bool unsigned)
	{
		return unsigned ? AsUInt(operand) : AsInt(operand);
	}

	private void Assign(UsilInstruction inst, string value)
	{
		if (inst.DestOperand is null || inst.DestOperand.OperandType == UsilOperandType.Null)
		{
			return;
		}
		AppendLine($"{CommentString(inst)}{inst.DestOperand} = {value};");
	}

	private static string WrapSaturate(UsilInstruction inst, string value)
	{
		return inst.Saturate ? $"saturate({value})" : value;
	}

	private static string CommentString(UsilInstruction inst)
	{
		return inst.Commented ? "//" : string.Empty;
	}

	private void AppendLine(string line)
	{
		stringBuilder.Append(baseIndent);
		stringBuilder.Append('\t', Math.Max(indentLevel, 0));
		stringBuilder.Append(line);
		stringBuilder.Append('\n');
	}
}
