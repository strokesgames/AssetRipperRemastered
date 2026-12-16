using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Hlsl.Libraries;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedCustomEditorForRenderPipeline;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderDependency;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Writes a parsed shader as ShaderLab, delegating each pass's programs to <see cref="PassProgramWriter"/>.
/// </summary>
/// <param name="shader">The parsed shader.</param>
/// <param name="blob">The selected platform's blob, or null when no programs can be decompiled.</param>
/// <param name="platform">The selected platform.</param>
/// <param name="version">The Unity version.</param>
/// <param name="buildTarget">The build target.</param>
/// <param name="options">The options.</param>
internal sealed class ShaderLabWriter(ISerializedShader shader, ShaderPlatformBlob? blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options)
{
	/// <summary>
	/// Writes the shader and fills <paramref name="result"/> with the pass reports.
	/// </summary>
	public string Write(ShaderDecompilationResult result)
	{
		IndentedTextBuilder writer = new();
		writer.OpenBlock($"Shader \"{shader.Name}\" {{");
		WriteProperties(writer);
		for (int i = 0; i < shader.SubShaders.Count; i++)
		{
			WriteSubShader(writer, shader.SubShaders[i], i, result);
		}
		if (shader.FallbackName.Data.Length > 0)
		{
			writer.AppendLine($"Fallback \"{shader.FallbackName}\"");
		}
		if (shader.CustomEditorName.Data.Length > 0)
		{
			writer.AppendLine($"CustomEditor \"{shader.CustomEditorName}\"");
		}
		if (shader.Has_CustomEditorForRenderPipelines())
		{
			foreach (ISerializedCustomEditorForRenderPipeline editor in shader.CustomEditorForRenderPipelines)
			{
				writer.AppendLine($"CustomEditorForRenderPipeline \"{editor.CustomEditorName}\" \"{editor.RenderPipelineType}\"");
			}
		}
		foreach (ISerializedShaderDependency dependency in shader.Dependencies)
		{
			writer.AppendLine($"Dependency \"{dependency.From}\" = \"{dependency.To}\"");
		}
		writer.CloseBlock();
		return writer.ToString();
	}

	private void WriteProperties(IndentedTextBuilder writer)
	{
		writer.OpenBlock("Properties {");
		foreach (ISerializedProperty property in shader.PropInfo.Props)
		{
			writer.AppendLine(GetPropertyLine(property));
		}
		writer.CloseBlock();
	}

	/// <summary>
	/// Writes one property declaration, with its attributes and flags.
	/// </summary>
	public static string GetPropertyLine(ISerializedProperty property)
	{
		List<string> attributes = [];
		foreach (Utf8String attribute in property.Attributes)
		{
			attributes.Add($"[{attribute}]");
		}
		SerializedPropertyFlag flags = property.GetFlags();
		AddFlag(attributes, flags, SerializedPropertyFlag.HideInInspector);
		AddFlag(attributes, flags, SerializedPropertyFlag.PerRendererData);
		AddFlag(attributes, flags, SerializedPropertyFlag.NoScaleOffset);
		AddFlag(attributes, flags, SerializedPropertyFlag.Normal);
		AddFlag(attributes, flags, SerializedPropertyFlag.HDR);
		AddFlag(attributes, flags, SerializedPropertyFlag.Gamma);
		AddFlag(attributes, flags, SerializedPropertyFlag.NonModifiableTextureData);
		AddFlag(attributes, flags, SerializedPropertyFlag.MainTexture);
		AddFlag(attributes, flags, SerializedPropertyFlag.MainColor);

		string type = property.GetType_() switch
		{
			SerializedPropertyType.Color => "Color",
			SerializedPropertyType.Vector => "Vector",
			SerializedPropertyType.Float => "Float",
			SerializedPropertyType.Range => $"Range({ShaderLabNumbers.Format(property.DefValue_1_)}, {ShaderLabNumbers.Format(property.DefValue_2_)})",
			SerializedPropertyType.Texture => property.DefTexture.TexDim switch
			{
				1 => "any",
				3 => "3D",
				4 => "Cube",
				5 => "2DArray",
				6 => "CubeArray",
				_ => "2D",
			},
			SerializedPropertyType.Int => "Integer",
			_ => "Float",
		};

		string value = property.GetType_() switch
		{
			SerializedPropertyType.Color or SerializedPropertyType.Vector =>
				$"({ShaderLabNumbers.Format(property.DefValue_0_)}, {ShaderLabNumbers.Format(property.DefValue_1_)}, {ShaderLabNumbers.Format(property.DefValue_2_)}, {ShaderLabNumbers.Format(property.DefValue_3_)})",
			SerializedPropertyType.Texture => $"\"{property.DefTexture.DefaultName}\" {{}}",
			SerializedPropertyType.Int => ShaderLabNumbers.FormatIntegerDefault(property.DefValue_0_),
			_ => ShaderLabNumbers.Format(property.DefValue_0_),
		};

		string prefix = attributes.Count > 0 ? $"{string.Join(' ', attributes)} " : string.Empty;
		return $"{prefix}{property.Name} (\"{property.Description}\", {type}) = {value}";
	}

	private static void AddFlag(List<string> attributes, SerializedPropertyFlag flags, SerializedPropertyFlag flag)
	{
		if ((flags & flag) != 0)
		{
			attributes.Add($"[{flag}]");
		}
	}

	private void WriteSubShader(IndentedTextBuilder writer, ISerializedSubShader subShader, int subShaderIndex, ShaderDecompilationResult result)
	{
		if (subShader.Passes.Count == 0)
		{
			// Builds strip unused passes, and ShaderLab rejects a SubShader without passes. A shader without sub-shaders is valid.
			writer.AppendLine($"// SubShader {subShaderIndex} has no passes in the build, so it is left out.");
			return;
		}
		writer.OpenBlock("SubShader {");
		ShaderStateWriter.WriteTags(writer, subShader.Tags);
		if (subShader.LOD != 0)
		{
			writer.AppendLine($"LOD {subShader.LOD}");
		}
		SubShaderBufferLayouts? layouts = options.ShareSubShaderBufferLayouts && blob is not null && platform is GPUPlatform.D3D11 or GPUPlatform.Vulkan
			? SubShaderBufferLayouts.Read(shader, subShader, blob, platform, version, buildTarget, options.MaxVariantsPerPass)
			: null;
		for (int i = 0; i < subShader.Passes.Count; i++)
		{
			WritePass(writer, subShader, subShader.Passes[i], subShaderIndex, i, result, layouts);
		}
		writer.CloseBlock();
	}

	private void WritePass(IndentedTextBuilder writer, ISerializedSubShader subShader, ISerializedPass pass, int subShaderIndex, int passIndex, ShaderDecompilationResult result, SubShaderBufferLayouts? layouts)
	{
		SerializedPassType type = pass.GetType_();
		switch (type)
		{
			case SerializedPassType.UsePass:
				{
					PassReport report = new(subShaderIndex, passIndex, "UsePass", pass.UseName.String);
					report.Status = DecompilationStatus.Skipped;
					result.Passes.Add(report);
					writer.AppendLine($"UsePass \"{pass.UseName}\"");
				}
				break;
			case SerializedPassType.GrabPass:
				{
					PassReport report = new(subShaderIndex, passIndex, "GrabPass", pass.TextureName.String);
					report.Status = DecompilationStatus.Skipped;
					result.Passes.Add(report);
					writer.AppendLine(pass.TextureName.Data.Length > 0 ? $"GrabPass {{ \"{pass.TextureName}\" }}" : "GrabPass { }");
				}
				break;
			default:
				{
					PassReport report = new(subShaderIndex, passIndex, "Pass", pass.State.Name.String);
					result.Passes.Add(report);
					writer.OpenBlock("Pass {");
					ShaderStateWriter.Write(writer, pass.State);
					if (blob is null)
					{
						report.Status = DecompilationStatus.Failed;
						report.Reasons.Add($"No program blob for {platform}.");
					}
					else if (GlesPassProgramWriter.Handles(platform))
					{
						GlesPassProgramWriter.WriteContained(shader, pass, blob, platform, version, buildTarget, options, writer, report);
					}
					else if (platform == GPUPlatform.Metal)
					{
						MetalPassProgramWriter.WriteContained(shader, pass, blob, version, buildTarget, options, writer, report);
					}
					else if (platform is not (GPUPlatform.D3D11 or GPUPlatform.Vulkan))
					{
						report.Status = DecompilationStatus.Failed;
						report.Reasons.Add($"{platform} programs are not decompiled yet.");
					}
					else
					{
						try
						{
							PassProgramWriter passWriter = new(shader, pass, blob, platform, version, buildTarget, options);
							passWriter.SharedBufferLayouts = layouts;
							passWriter.Library = options.LibraryIncludes && platform == GPUPlatform.D3D11 ? ShaderLibraryCatalog.Select(subShader, pass, version) : null;
							passWriter.Write(writer, report);
						}
						catch (Exception ex)
						{
							report.Status = DecompilationStatus.Failed;
							report.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
						}
					}
					writer.CloseBlock();
				}
				break;
		}
	}
}
