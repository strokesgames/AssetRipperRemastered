using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Decompiles the programs of one pass and writes them as an HLSLPROGRAM block, one preprocessor branch per keyword variant.
/// </summary>
/// <remarks>
/// Each variant block is self-contained: it declares its structs, constant buffers, textures and both entry points,
/// so a variant compiles on its own when its keywords are defined. The variant without keywords, or the first one,
/// is the final <c>#else</c> branch so that keyword combinations not present in the build still compile.
/// Failures are contained per stage: a stage that cannot be converted is replaced by a stub and reported.
/// </remarks>
/// <param name="shader">The parsed shader.</param>
/// <param name="pass">The pass.</param>
/// <param name="blob">The selected platform's blob.</param>
/// <param name="platform">The selected platform.</param>
/// <param name="version">The Unity version.</param>
/// <param name="buildTarget">The build target.</param>
/// <param name="options">The options.</param>
internal sealed class PassProgramWriter(ISerializedShader shader, ISerializedPass pass, ShaderPlatformBlob blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options)
{
	private readonly Dictionary<int, string> nameTable = ShaderNameTable.Create(pass);

	/// <summary>
	/// Writes the program block of the pass into <paramref name="writer"/> and fills <paramref name="report"/>.
	/// </summary>
	public void Write(IndentedTextBuilder writer, PassReport report)
	{
		ShaderPassPrograms programs = ShaderVariantCollector.Collect(shader, pass, platform, version, buildTarget, blob);
		report.SubProgramsFound = programs.SubPrograms.Count;
		report.VariantsFound = programs.Variants.Count;

		foreach (ShaderSubProgramReference subProgram in programs.SubPrograms)
		{
			if (subProgram.Stage is not (ShaderType.Vertex or ShaderType.Fragment))
			{
				string stage = subProgram.Stage.ToString();
				if (!report.UnsupportedStages.Contains(stage))
				{
					report.UnsupportedStages.Add(stage);
					report.Reasons.Add($"{stage} programs are not decompiled.");
				}
			}
		}

		if (programs.Variants.Count == 0)
		{
			report.Status = DecompilationStatus.Skipped;
			report.Reasons.Add($"The pass has no {platform} sub-programs.");
			return;
		}

		List<ShaderPassVariant> ordered = OrderVariants(programs.Variants);
		if (options.MaxVariantsPerPass > 0 && ordered.Count > options.MaxVariantsPerPass)
		{
			// Keep the fallback variant, which is last.
			ShaderPassVariant fallback = ordered[^1];
			ordered = [.. ordered.Take(options.MaxVariantsPerPass - 1), fallback];
		}

		List<string> passKeywords = programs.Variants.SelectMany(v => v.Keywords.Keywords).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
		report.Target = GetTarget(programs.SubPrograms);
		report.VertexEntryPoint = "vert";
		report.FragmentEntryPoint = "frag";

		IndentedTextBuilder program = new();
		program.Indent = writer.Indent;
		program.AppendLine("HLSLPROGRAM");
		program.AppendLine($"#pragma vertex {report.VertexEntryPoint}");
		program.AppendLine($"#pragma fragment {report.FragmentEntryPoint}");
		program.AppendLine($"#pragma target {report.Target}");
		if (passKeywords.Count > 0)
		{
			program.AppendLine($"// Keywords: {string.Join(' ', passKeywords)}");
		}
		program.AppendLine($"// {programs.Variants.Count} variants found, {ordered.Count} written.");

		IndentedTextBuilder body = new();
		body.Indent = writer.Indent;
		for (int i = 0; i < ordered.Count; i++)
		{
			ShaderPassVariant variant = ordered[i];
			VariantReport variantReport = new(variant.Keywords.Keywords);
			variantReport.Emitted = true;
			variantReport.Defines.AddRange(variant.Keywords.Keywords);
			report.Variants.Add(variantReport);

			if (passKeywords.Count > 0)
			{
				bool isLast = i == ordered.Count - 1;
				if (isLast)
				{
					body.AppendLine(ordered.Count == 1 ? "#if 1" : "#else");
				}
				else
				{
					body.AppendLine($"{(i == 0 ? "#if" : "#elif")} {GetCondition(variant.Keywords, passKeywords)}");
				}
				body.AppendLine($"// Variant: {variant.Keywords}");
			}

			WriteVariant(body, variant, variantReport);
		}
		if (passKeywords.Count > 0)
		{
			body.AppendLine("#endif");
		}

		foreach (ShaderPassVariant skipped in programs.Variants.Except(ordered))
		{
			VariantReport skippedReport = new(skipped.Keywords.Keywords);
			skippedReport.Status = DecompilationStatus.Skipped;
			skippedReport.Reasons.Add("Not written because of the variant limit.");
			report.Variants.Add(skippedReport);
		}

		report.VariantsEmitted = ordered.Count;
		program.AppendRaw(body.ToString());
		report.HlslProgram = body.ToString();
		program.AppendLine("ENDHLSL");
		writer.AppendRaw(program.ToString());

		report.Status = DecompilationStatusExtensions.Combine(report.Variants.Where(v => v.Emitted).Select(v => v.Status));
		if (report.UnsupportedStages.Count > 0 && report.Status == DecompilationStatus.Ok)
		{
			report.Status = DecompilationStatus.Partial;
		}
	}

	private static List<ShaderPassVariant> OrderVariants(IReadOnlyList<ShaderPassVariant> variants)
	{
		int fallbackIndex = 0;
		for (int i = 0; i < variants.Count; i++)
		{
			if (variants[i].Keywords.Count == 0)
			{
				fallbackIndex = i;
				break;
			}
		}
		List<ShaderPassVariant> result = new(variants.Count);
		for (int i = 0; i < variants.Count; i++)
		{
			if (i != fallbackIndex)
			{
				result.Add(variants[i]);
			}
		}
		result.Add(variants[fallbackIndex]);
		return result;
	}

	/// <summary>
	/// The preprocessor condition that is true for exactly <paramref name="keywords"/> among <paramref name="passKeywords"/>.
	/// </summary>
	public static string GetCondition(ShaderKeywordSet keywords, IReadOnlyList<string> passKeywords)
	{
		List<string> parts = new(passKeywords.Count);
		foreach (string keyword in passKeywords)
		{
			parts.Add(keywords.Contains(keyword) ? $"defined({keyword})" : $"!defined({keyword})");
		}
		return string.Join(" && ", parts);
	}

	private static string GetTarget(IReadOnlyList<ShaderSubProgramReference> subPrograms)
	{
		bool shaderModel5 = subPrograms.Any(s => s.ProgramType is ShaderGpuProgramType.DX11VertexSM50 or ShaderGpuProgramType.DX11PixelSM50
			or ShaderGpuProgramType.DX11GeometrySM50 or ShaderGpuProgramType.DX11HullSM50 or ShaderGpuProgramType.DX11DomainSM50);
		return shaderModel5 ? "5.0" : "4.0";
	}

	private void WriteVariant(IndentedTextBuilder body, ShaderPassVariant variant, VariantReport report)
	{
		Dx11ConvertedProgram? vertex = ConvertStage(variant, ShaderType.Vertex, report);
		Dx11ConvertedProgram? fragment = ConvertStage(variant, ShaderType.Fragment, report);

		WriteDeclarations(body, [vertex?.Parameters, fragment?.Parameters], [vertex?.Program, fragment?.Program]);

		// Structs.
		if (vertex is not null)
		{
			body.AppendRaw(WriteStructs(vertex.Program, body.Indent));
		}
		else
		{
			WriteStubVertexStructs(body, fragment?.Program);
		}
		if (fragment is not null)
		{
			body.AppendRaw(WriteStructs(fragment.Program, body.Indent));
		}
		else
		{
			body.AppendLine("struct fout");
			body.AppendLine("{");
			body.AppendLine("\tfloat4 sv_target : SV_Target;");
			body.AppendLine("};");
		}

		// Entry points.
		if (vertex is not null)
		{
			body.AppendRaw(WriteFunction(vertex.Program, body.Indent, report, ShaderType.Vertex));
		}
		else
		{
			body.AppendLine($"{UsilConstants.VertexToFragmentStructName} vert(appdata {UsilConstants.VertexInputName})");
			body.AppendLine("{");
			body.AppendLine($"\t{UsilConstants.VertexToFragmentStructName} o = ({UsilConstants.VertexToFragmentStructName})0;");
			body.AppendLine("\treturn o;");
			body.AppendLine("}");
		}
		if (fragment is not null)
		{
			body.AppendRaw(WriteFunction(fragment.Program, body.Indent, report, ShaderType.Fragment));
		}
		else
		{
			body.AppendLine($"fout frag({UsilConstants.VertexToFragmentStructName} {UsilConstants.FragmentInputName})");
			body.AppendLine("{");
			body.AppendLine("\tfout o = (fout)0;");
			body.AppendLine("\treturn o;");
			body.AppendLine("}");
		}

		report.Status = DecompilationStatusExtensions.Combine(report.Stages.Select(s => s.Status));
		if (report.Stages.Count == 0)
		{
			report.Status = DecompilationStatus.Failed;
			report.Reasons.Add("The variant has no vertex or fragment program.");
		}
		else if ((vertex is null && variant.GetStage(ShaderType.Vertex) is not null) || (fragment is null && variant.GetStage(ShaderType.Fragment) is not null))
		{
			// A stage that exists but failed is already reported as failed; a stage the pass never had is not an error.
			report.Reasons.Add(vertex is null ? "The vertex program failed; a stub was written." : "The fragment program failed; a stub was written.");
		}
	}

	private Dx11ConvertedProgram? ConvertStage(ShaderPassVariant variant, ShaderType stage, VariantReport report)
	{
		ShaderSubProgramReference? subProgram = variant.GetStage(stage);
		if (subProgram is null)
		{
			return null;
		}

		StageReport stageReport = new(stage.ToString(), subProgram.ProgramType.ToString(), subProgram.BlobIndex);
		report.Stages.Add(stageReport);
		try
		{
			ShaderSubProgramData data = blob.GetSubProgram(subProgram.BlobIndex);
			ShaderParameters parameters = subProgram.ParameterBlobIndex is { } parameterIndex
				? blob.GetParameterEntry(parameterIndex)
				: data.EmbeddedParameters ?? new ShaderParameters();
			ISerializedProgram program = stage == ShaderType.Vertex ? pass.ProgVertex : pass.ProgFragment;
			parameters = CommonParameterMerger.Merge(parameters, program.Has_CommonParameters() ? program.CommonParameters : null, nameTable);
			Dx11ConvertedProgram converted = Dx11ProgramConverter.Convert(data, parameters, version);
			stageReport.Profile = GetProfile(converted.Container.Program);
			stageReport.EntryPoint = stage == ShaderType.Vertex ? "vert" : "frag";
			if (options.KeepOriginalPrograms)
			{
				stageReport.OriginalProgram = UnityDirectXProgram.GetContainer(data.ProgramData, version, GPUPlatform.D3D11).ToArray();
				stageReport.Parameters = parameters;
			}
			if (converted.Program.UnsupportedInstructions.Count > 0)
			{
				stageReport.UnsupportedInstructions.AddRange(converted.Program.UnsupportedInstructions);
				stageReport.Status = DecompilationStatus.Partial;
				stageReport.Reasons.Add($"{converted.Program.UnsupportedInstructions.Count} unsupported instructions.");
			}
			return converted;
		}
		catch (Exception ex)
		{
			stageReport.Status = DecompilationStatus.Failed;
			stageReport.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Verbose(LogCategory.Export, $"Shader stage {stage} (blob {subProgram.BlobIndex}) failed: {ex}");
			return null;
		}
	}

	/// <summary>
	/// The compile profile of a program, such as vs_4_0 or ps_5_0.
	/// </summary>
	public static string GetProfile(ShdrProgram program)
	{
		string prefix = program.ProgramType switch
		{
			DxbcProgramType.Vertex => "vs",
			DxbcProgramType.Pixel => "ps",
			DxbcProgramType.Geometry => "gs",
			DxbcProgramType.Hull => "hs",
			DxbcProgramType.Domain => "ds",
			_ => "cs",
		};
		return $"{prefix}_{program.MajorVersion}_{program.MinorVersion}";
	}

	private static string WriteStructs(UShaderProgram program, int indent)
	{
		UShaderFunctionToHlsl writer = new(program, indent);
		return writer.WriteStruct();
	}

	private static string WriteFunction(UShaderProgram program, int indent, VariantReport report, ShaderType stage)
	{
		UShaderFunctionToHlsl writer = new(program, indent);
		string text;
		try
		{
			text = writer.WriteFunction();
		}
		catch (Exception ex)
		{
			StageReport? failedStage = report.Stages.FirstOrDefault(s => string.Equals(s.Stage, stage.ToString(), StringComparison.Ordinal));
			if (failedStage is not null)
			{
				failedStage.Status = DecompilationStatus.Failed;
				failedStage.Reasons.Add($"Writing HLSL failed: {ex.Message}");
			}
			return stage == ShaderType.Vertex
				? $"{new string('\t', indent)}{UsilConstants.VertexToFragmentStructName} vert(appdata v) {{ return ({UsilConstants.VertexToFragmentStructName})0; }}\n"
				: $"{new string('\t', indent)}fout frag({UsilConstants.VertexToFragmentStructName} inp) {{ return (fout)0; }}\n";
		}

		StageReport? stageReport = report.Stages.FirstOrDefault(s => string.Equals(s.Stage, stage.ToString(), StringComparison.Ordinal));
		if (stageReport is not null && writer.UnhandledInstructions.Count > 0)
		{
			stageReport.UnhandledInstructions.AddRange(writer.UnhandledInstructions);
			if (stageReport.Status == DecompilationStatus.Ok)
			{
				stageReport.Status = DecompilationStatus.Partial;
			}
			stageReport.Reasons.Add($"{writer.UnhandledInstructions.Count} instructions have no HLSL writer.");
		}
		return text;
	}

	private static void WriteStubVertexStructs(IndentedTextBuilder body, UShaderProgram? fragment)
	{
		body.AppendLine("struct appdata");
		body.AppendLine("{");
		body.AppendLine("\tfloat4 vertex : POSITION;");
		body.AppendLine("};");
		body.AppendLine($"struct {UsilConstants.VertexToFragmentStructName}");
		body.AppendLine("{");
		bool hasPosition = false;
		if (fragment is not null)
		{
			foreach (UsilInputOutput input in fragment.Inputs)
			{
				if (string.Equals(input.Type, "SV_IsFrontFace", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				hasPosition |= input.Type.StartsWith("SV_Position", StringComparison.OrdinalIgnoreCase);
				body.AppendLine($"\t{input.Format} {input.Name} : {input.Type};");
			}
		}
		if (!hasPosition)
		{
			body.AppendLine("\tfloat4 position : SV_POSITION;");
		}
		body.AppendLine("};");
	}

	private static void WriteDeclarations(IndentedTextBuilder body, ShaderParameters?[] stages, UShaderProgram?[] programs)
	{
		HashSet<string> loadedTextures = new(StringComparer.Ordinal);
		HashSet<int> rawRegisters = [];
		HashSet<int> structuredRegisters = [];
		foreach (UShaderProgram? program in programs)
		{
			if (program is null)
			{
				continue;
			}
			rawRegisters.UnionWith(program.RawResourceRegisters);
			structuredRegisters.UnionWith(program.StructuredResourceStrides.Keys);
			foreach (UsilInstruction instruction in program.Instructions)
			{
				if (instruction.InstructionType is UsilInstructionType.LoadResource or UsilInstructionType.LoadResourceMultisampled
					&& instruction.SrcOperands.Count > 1 && instruction.SrcOperands[1].MetadataName is { } loaded)
				{
					loadedTextures.Add(loaded);
				}
			}
		}
		List<BufferBinding> buffersToDeclare = [];

		Dictionary<string, List<ConstantBufferParameter>> buffers = new(StringComparer.Ordinal);
		Dictionary<string, List<StructParameter>> bufferStructs = new(StringComparer.Ordinal);
		List<string> bufferOrder = [];
		List<TextureParameter> textures = [];
		HashSet<string> declared = new(StringComparer.Ordinal);

		foreach (ShaderParameters? parameters in stages)
		{
			if (parameters is null)
			{
				continue;
			}
			foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
			{
				if (!buffers.TryGetValue(buffer.Name, out List<ConstantBufferParameter>? members))
				{
					members = [];
					buffers.Add(buffer.Name, members);
					bufferStructs.Add(buffer.Name, []);
					bufferOrder.Add(buffer.Name);
				}
				foreach (ConstantBufferParameter parameter in buffer.Parameters)
				{
					if (!members.Any(m => string.Equals(m.Name, parameter.Name, StringComparison.Ordinal)))
					{
						members.Add(parameter);
					}
				}
				List<StructParameter> structs = bufferStructs[buffer.Name];
				foreach (StructParameter structParameter in buffer.Structs)
				{
					int existing = structs.FindIndex(m => string.Equals(m.Name, structParameter.Name, StringComparison.Ordinal));
					if (existing < 0)
					{
						structs.Add(structParameter);
					}
					else
					{
						// Each stage lists only the members it reads; declare the union.
						StructParameter merged = structs[existing];
						List<ConstantBufferParameter> union = [.. merged.Parameters];
						foreach (ConstantBufferParameter member in structParameter.Parameters)
						{
							if (!union.Any(m => string.Equals(m.Name, member.Name, StringComparison.Ordinal)))
							{
								union.Add(member);
							}
						}
						structs[existing] = new StructParameter(merged.Name, merged.Index, Math.Max(merged.ArraySize, structParameter.ArraySize), Math.Max(merged.Size, structParameter.Size), union);
					}
				}
			}
			foreach (TextureParameter texture in parameters.Textures)
			{
				if (!textures.Any(t => string.Equals(t.Name, texture.Name, StringComparison.Ordinal)))
				{
					textures.Add(texture);
				}
			}
			foreach (BufferBinding buffer in parameters.Buffers)
			{
				if (!buffersToDeclare.Any(b => string.Equals(b.Name, buffer.Name, StringComparison.Ordinal)))
				{
					buffersToDeclare.Add(buffer);
				}
			}
		}

		foreach (string bufferName in bufferOrder)
		{
			List<StructParameter> structs = bufferStructs[bufferName];
			foreach (StructParameter structParameter in structs)
			{
				body.AppendLine($"struct {structParameter.Name}_Type");
				body.AppendLine("{");
				body.Indent++;
				foreach (ConstantBufferParameter member in structParameter.Parameters.OrderBy(m => m.Index))
				{
					string memberName = member.Name.StartsWith(structParameter.Name + ".", StringComparison.Ordinal)
						? member.Name[(structParameter.Name.Length + 1)..]
						: member.Name;
					string memberArray = member.ArraySize > 0 ? $"[{member.ArraySize}]" : string.Empty;
					body.AppendLine($"{HlslNamingUtils.GetConstantBufferParamTypeName(member)} {memberName}{memberArray};");
				}
				body.Indent--;
				body.AppendLine("};");
			}

			List<(int Index, string Line)> lines = [];
			foreach (ConstantBufferParameter member in buffers[bufferName])
			{
				if (member.Name.Contains('.', StringComparison.Ordinal) || !declared.Add(member.Name))
				{
					continue;
				}
				string type = HlslNamingUtils.GetConstantBufferParamTypeName(member);
				string array = member.ArraySize > 0 ? $"[{member.ArraySize}]" : string.Empty;
				lines.Add((member.Index, $"{type} {member.Name}{array};"));
			}
			foreach (StructParameter structParameter in structs)
			{
				if (declared.Add(structParameter.Name))
				{
					string array = structParameter.ArraySize > 0 ? $"[{structParameter.ArraySize}]" : string.Empty;
					lines.Add((structParameter.Index, $"{structParameter.Name}_Type {structParameter.Name}{array};"));
				}
			}
			lines.Sort((a, b) => a.Index.CompareTo(b.Index));

			bool isGlobal = string.Equals(bufferName, "$Globals", StringComparison.Ordinal);
			if (!isGlobal)
			{
				body.AppendLine($"cbuffer {bufferName}");
				body.AppendLine("{");
				body.Indent++;
			}
			foreach ((int _, string line) in lines)
			{
				body.AppendLine(line);
			}
			if (!isGlobal)
			{
				body.Indent--;
				body.AppendLine("};");
			}
		}

		foreach (TextureParameter texture in textures)
		{
			if (!declared.Add(texture.Name))
			{
				continue;
			}
			if (loadedTextures.Contains(texture.Name))
			{
				body.AppendLine(texture.Dimension switch
				{
					3 => $"Texture3D<float4> {texture.Name};",
					5 => texture.IsMultisampled ? $"Texture2DMSArray<float4> {texture.Name};" : $"Texture2DArray<float4> {texture.Name};",
					_ => texture.IsMultisampled ? $"Texture2DMS<float4> {texture.Name};" : $"Texture2D<float4> {texture.Name};",
				});
				continue;
			}
			switch (texture.Dimension)
			{
				case 3:
					body.AppendLine($"sampler3D {texture.Name};");
					break;
				case 4:
					body.AppendLine($"samplerCUBE {texture.Name};");
					break;
				case 5:
					body.AppendLine($"Texture2DArray {texture.Name};");
					body.AppendLine($"SamplerState {UShaderFunctionToHlsl.SamplerStateName(texture.Name)};");
					break;
				case 6:
					body.AppendLine($"TextureCubeArray {texture.Name};");
					body.AppendLine($"SamplerState {UShaderFunctionToHlsl.SamplerStateName(texture.Name)};");
					break;
				default:
					body.AppendLine($"sampler2D {texture.Name};");
					break;
			}
		}

		foreach (BufferBinding buffer in buffersToDeclare)
		{
			if (!declared.Add(buffer.Name))
			{
				continue;
			}
			body.AppendLine(rawRegisters.Contains(buffer.Index) || !structuredRegisters.Contains(buffer.Index)
				? $"ByteAddressBuffer {buffer.Name};"
				: $"StructuredBuffer<uint> {buffer.Name};");
		}
	}
}
