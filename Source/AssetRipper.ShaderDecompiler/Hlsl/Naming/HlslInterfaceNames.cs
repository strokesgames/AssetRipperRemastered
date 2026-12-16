using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Names the members of the structs between stages the way Unity's shaders name them: vertex inputs after their semantic
/// (<c>positionOS</c>, <c>normalOS</c>, <c>uv0</c>), interpolators after what the vertex program writes into them
/// (<c>positionWS</c>, <c>normalWS</c>, <c>uv</c>, <c>fogFactor</c>), and fragment outputs <c>color</c>.
/// </summary>
/// <remarks>
/// Names only change the text: the members keep their semantics, types and order, so the stages still link the same way.
/// An interpolator whose value is not recognized is named after its semantic, such as <c>texcoord3</c>.
/// </remarks>
internal static class HlslInterfaceNames
{
	/// <summary>
	/// The member name of a vertex input.
	/// </summary>
	public static string VertexInput(UsilInputOutput element)
	{
		return VertexInput(element.SemanticName, element.SemanticIndex);
	}

	/// <summary>
	/// The member name of a vertex input with the semantic <paramref name="semanticName"/> and <paramref name="index"/>.
	/// </summary>
	public static string VertexInput(string semanticName, int index)
	{
		string name = semanticName.ToUpperInvariant() switch
		{
			"POSITION" or "SV_POSITION" => HlslNameRules.PositionOS,
			"NORMAL" => HlslNameRules.NormalOS,
			"TANGENT" => HlslNameRules.TangentOS,
			"BINORMAL" => "bitangentOS",
			"COLOR" => "color",
			"TEXCOORD" when index is >= 0 and <= 7 => string.Create(CultureInfo.InvariantCulture, $"uv{index}"),
			"BLENDWEIGHT" or "BLENDWEIGHTS" => "blendWeights",
			"BLENDINDICES" => "blendIndices",
			"PSIZE" => "pointSize",
			"SV_VERTEXID" => "vertexID",
			"SV_INSTANCEID" => "instanceID",
			_ => string.Empty,
		};
		if (name.Length == 0)
		{
			return BySemantic(semanticName, index);
		}
		return index > 0 && !HlslNameRules.IsTextureCoordinateInput(name)
			? string.Create(CultureInfo.InvariantCulture, $"{name}{index}")
			: name;
	}

	/// <summary>
	/// The member name of a fragment output or another rasterizer value: <c>color</c>, <c>color1</c>, <c>depth</c>.
	/// </summary>
	public static string FragmentOutput(UsilInputOutput element)
	{
		return FragmentOutput(element.SemanticName, element.SemanticIndex);
	}

	/// <summary>
	/// The member name of a fragment output with the semantic <paramref name="semanticName"/> and <paramref name="index"/>.
	/// </summary>
	public static string FragmentOutput(string semanticName, int index)
	{
		return semanticName.ToUpperInvariant() switch
		{
			"SV_TARGET" or "COLOR" => index > 0 ? string.Create(CultureInfo.InvariantCulture, $"color{index}") : "color",
			_ => BySemantic(semanticName, index),
		};
	}

	/// <summary>
	/// The name of a member after its semantic alone: system values in camel case (<c>positionCS</c>, <c>sampleIndex</c>),
	/// other semantics in lower case with their index (<c>texcoord3</c>, <c>color1</c>).
	/// </summary>
	public static string BySemantic(UsilInputOutput element)
	{
		return BySemantic(element.SemanticName, element.SemanticIndex);
	}

	/// <summary>
	/// The name of a member with the semantic <paramref name="semanticName"/> and <paramref name="index"/> (see
	/// <see cref="BySemantic(UsilInputOutput)"/>).
	/// </summary>
	public static string BySemantic(string semanticName, int index)
	{
		string upper = semanticName.ToUpperInvariant();
		string name = upper switch
		{
			"SV_POSITION" => "positionCS",
			"SV_ISFRONTFACE" => "facing",
			"SV_SAMPLEINDEX" => "sampleIndex",
			"SV_PRIMITIVEID" => "primitiveID",
			"SV_COVERAGE" => "coverage",
			"SV_INNERCOVERAGE" => "innerCoverage",
			"SV_RENDERTARGETARRAYINDEX" => "renderTargetArrayIndex",
			"SV_VIEWPORTARRAYINDEX" => "viewportArrayIndex",
			"SV_CLIPDISTANCE" => "clipDistance",
			"SV_CULLDISTANCE" => "cullDistance",
			"SV_DEPTH" => "depth",
			"SV_VERTEXID" => "vertexID",
			"SV_INSTANCEID" => "instanceID",
			_ => string.Empty,
		};
		if (name.Length > 0)
		{
			return index > 0 ? string.Create(CultureInfo.InvariantCulture, $"{name}{index}") : name;
		}
		string semantic = upper.StartsWith("SV_", StringComparison.Ordinal) ? semanticName[3..] : semanticName;
		string lower = semantic.ToLowerInvariant();
		if (lower.Length == 0 || !char.IsAsciiLetter(lower[0]) || !lower.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
		{
			lower = "value";
		}
		bool numbered = index > 0 || upper is "TEXCOORD";
		return numbered ? string.Create(CultureInfo.InvariantCulture, $"{lower}{index}") : lower;
	}

	/// <summary>
	/// Names the interpolators a vertex program writes after their values.
	/// </summary>
	/// <param name="vertex">The vertex program.</param>
	/// <param name="inputNames">The member name of each input register component.</param>
	/// <returns>The name of each output element whose value is recognized; the position output is always <c>positionCS</c>.</returns>
	public static Dictionary<UsilInputOutput, string> ClassifyOutputs(UShaderProgram vertex, IReadOnlyDictionary<(int Register, int Component), string> inputNames)
	{
		Dictionary<UsilInputOutput, string> result = new(ReferenceEqualityComparer.Instance);
		HlslValueTags? tags = HlslProgramNaming.ComputeTags(vertex, inputNames);
		foreach (UsilInputOutput output in vertex.Outputs)
		{
			if (string.Equals(output.SemanticName, "SV_Position", StringComparison.OrdinalIgnoreCase))
			{
				result.Add(output, "positionCS");
				continue;
			}
			if (tags is null || output.Register < 0)
			{
				continue;
			}
			HashSet<string> outputTags = tags.OfOutput(output.Register, output.FirstComponent, output.ComponentCount);
			string? name = HlslNameRules.Classify(outputTags);
			if (name is not null && (output.ComponentCount < HlslNameRules.MinimumWidth(name) || SubtractsOrigin(vertex, output, name)))
			{
				name = null;
			}
			if (name is null && CopiedInput(vertex, output, inputNames) is { } input)
			{
				// A copy of a vertex input keeps the input's name.
				name = input == "uv0" ? "uv" : input;
			}
			if (name is not null)
			{
				result.Add(output, name);
			}
		}
		return result;
	}

	/// <summary>
	/// The name of the vertex input an output copies from its first component on, or null when something else is
	/// written to the output.
	/// </summary>
	private static string? CopiedInput(UShaderProgram vertex, UsilInputOutput output, IReadOnlyDictionary<(int Register, int Component), string> inputNames)
	{
		string? name = null;
		foreach (UsilInstruction instruction in vertex.Instructions)
		{
			if (instruction.DestOperand is not { OperandType: UsilOperandType.OutputRegister } dest || dest.RegisterIndex != output.Register
				|| !dest.Mask.Any(c => c >= output.FirstComponent && c < output.FirstComponent + output.ComponentCount))
			{
				continue;
			}
			if (instruction.InstructionType != UsilInstructionType.Move || instruction.Saturate || instruction.SrcOperands.Count != 1
				|| instruction.SrcOperands[0] is not { OperandType: UsilOperandType.InputRegister, Negative: false, AbsoluteValue: false } source
				|| source.Mask.Length != dest.Mask.Length)
			{
				return null;
			}
			for (int lane = 0; lane < dest.Mask.Length; lane++)
			{
				// Component k of the output must be component k of the input.
				int outputComponent = dest.Mask[lane] - output.FirstComponent;
				string? laneName = inputNames.GetValueOrDefault((source.RegisterIndex, source.Mask[lane]));
				int inputComponent = 0;
				while (source.Mask[lane] - inputComponent - 1 >= 0 && inputNames.GetValueOrDefault((source.RegisterIndex, source.Mask[lane] - inputComponent - 1)) == laneName)
				{
					inputComponent++;
				}
				if (laneName is null || inputComponent != outputComponent || (name is not null && name != laneName))
				{
					return null;
				}
				name = laneName;
			}
		}
		return name;
	}

	/// <summary>
	/// Whether a write to an output subtracts the parameter a direction named <paramref name="name"/> starts from, so that
	/// the value points the other way.
	/// </summary>
	private static bool SubtractsOrigin(UShaderProgram vertex, UsilInputOutput output, string name)
	{
		IReadOnlyList<string> origins = HlslNameRules.GetDirectionOrigins(name);
		if (origins.Count == 0)
		{
			return false;
		}
		foreach (UsilInstruction instruction in vertex.Instructions)
		{
			if (instruction.DestOperand is { OperandType: UsilOperandType.OutputRegister } dest && dest.RegisterIndex == output.Register
				&& instruction.SrcOperands.Where((o, i) => HlslNameRules.IsSubtracted(instruction, i)).Any(o => o.MetadataNameAssigned && o.MetadataName is { } parameter
					&& origins.Contains(HlslValueTags.GetParameterTag(parameter), StringComparer.Ordinal)))
			{
				return true;
			}
		}
		return false;
	}
}
