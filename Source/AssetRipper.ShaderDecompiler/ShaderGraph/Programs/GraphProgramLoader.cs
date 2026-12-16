using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Reads the Direct3D 11 or Vulkan programs of a pass and evaluates them symbolically, with the fragment inputs classified through
/// the vertex program (see <see cref="InterpolatorClassifier"/>).
/// </summary>
/// <param name="shader">The parsed shader.</param>
/// <param name="blob">The blob of <paramref name="platform"/>.</param>
/// <param name="platform">The graphics API whose programs are read: <see cref="GPUPlatform.D3D11"/> or <see cref="GPUPlatform.Vulkan"/>.</param>
/// <param name="version">The Unity version.</param>
/// <param name="buildTarget">The build target.</param>
/// <param name="factory">The expression factory shared by all passes, so equal values from different passes are the same node.</param>
/// <param name="propertyNames">The material property names.</param>
internal sealed partial class GraphProgramLoader(ISerializedShader shader, ShaderPlatformBlob blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, SgExpressionFactory factory, IReadOnlySet<string> propertyNames)
{
	/// <summary>
	/// Keywords that select pipeline features rather than surface behavior; a variant without them shows the surface most directly.
	/// </summary>
	private static readonly string[] NoiseKeywordPrefixes =
	[
		"FOG_", "INSTANCING_ON", "DOTS_INSTANCING_ON", "PROCEDURAL_INSTANCING_ON", "STEREO_", "UNITY_SINGLE_PASS_STEREO",
		"LIGHTMAP_", "DYNAMICLIGHTMAP_ON", "DIRLIGHTMAP_", "SHADOWS_SHADOWMASK", "_SCREEN_SPACE_OCCLUSION", "DEBUG_DISPLAY",
		"LOD_FADE_CROSSFADE", "_DBUFFER", "_LIGHT_LAYERS", "_LIGHT_COOKIES", "_FORWARD_PLUS", "_CLUSTER_LIGHT_LOOP", "EVALUATE_SH_",
		"_REFLECTION_PROBE_", "_ADDITIONAL_LIGHT", "_MAIN_LIGHT_SHADOWS", "_SHADOWS_SOFT", "_RENDER_PASS_ENABLED", "_GBUFFER_NORMALS_OCT",
		"_WRITE_RENDERING_LAYERS", "_CASTING_PUNCTUAL_LIGHT_SHADOW", "LIGHTMAP_SHADOW_MIXING", "USE_LEGACY_LIGHTMAPS",
		"PROBE_VOLUMES_", "_MIXED_LIGHTING_SUBTRACTIVE", "_ALPHATEST_ON", "_SURFACE_TYPE_TRANSPARENT", "_ALPHAPREMULTIPLY_ON", "_ALPHAMODULATE_ON",
	];

	/// <summary>
	/// The component count of every <c>UnityPerMaterial</c> member seen in the loaded programs.
	/// </summary>
	public Dictionary<string, int> PerMaterialWidths { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Every keyword of every variant of the passes loaded so far.
	/// </summary>
	public HashSet<string> Keywords { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Loads the variant of <paramref name="pass"/> that shows its surface most directly: the fewest keywords, preferring
	/// variants without fog, instancing, lightmaps and other pipeline features.
	/// </summary>
	/// <param name="pass">The pass.</param>
	/// <param name="preferred">Keywords the material state needs, such as <c>_ALPHATEST_ON</c> when alpha clipping is on;
	/// variants that have more of them come first.</param>
	/// <returns>The pass programs, or null when the pass has no variant for the platform.</returns>
	public GraphPassProgram? Load(ISerializedPass pass, IReadOnlyCollection<string>? preferred = null)
	{
		if (CollectVariants(pass) is not { } programs)
		{
			return null;
		}
		ShaderPassVariant? variant = Choose(programs.Variants, preferred);
		if (variant is null)
		{
			return null;
		}
		return LoadVariant(pass, variant);
	}

	/// <summary>
	/// Lists the variants of <paramref name="pass"/> and records their keywords, or returns null when they cannot be read.
	/// </summary>
	private ShaderPassPrograms? CollectVariants(ISerializedPass pass)
	{
		ShaderPassPrograms programs;
		try
		{
			programs = ShaderVariantCollector.Collect(shader, pass, platform, version, buildTarget, blob);
		}
		catch (Exception ex)
		{
			Logger.Verbose(LogCategory.Export, $"Shader Graph reconstruction could not list the variants of pass '{pass.State.Name}': {ex.Message}");
			return null;
		}
		foreach (ShaderPassVariant candidate in programs.Variants)
		{
			Keywords.UnionWith(candidate.Keywords.Keywords);
		}
		return programs;
	}

	/// <summary>
	/// Converts and evaluates the programs of <paramref name="variant"/>.
	/// </summary>
	private GraphPassProgram LoadVariant(ISerializedPass pass, ShaderPassVariant variant)
	{
		string lightMode = string.Empty;
		foreach ((Utf8String key, Utf8String value) in pass.State.Tags.Tags)
		{
			if (string.Equals(key.String, "LightMode", StringComparison.OrdinalIgnoreCase))
			{
				lightMode = value.String;
			}
		}

		List<string> problems = [];
		Dictionary<int, string> nameTable = ShaderNameTable.Create(pass);
		(UShaderProgram Program, ShaderParameters Parameters)? vertexProgram = Convert(variant.GetStage(ShaderType.Vertex), ShaderType.Vertex, pass.ProgVertex, nameTable, problems);
		// A Vulkan sub-program holds both stages, with the parameters of the vertex program.
		(UShaderProgram Program, ShaderParameters Parameters)? fragmentProgram = Convert(variant.GetStage(ShaderType.Fragment), ShaderType.Fragment, platform == GPUPlatform.Vulkan ? pass.ProgVertex : pass.ProgFragment, nameTable, problems);

		ProgramEvaluation? vertex = null;
		if (vertexProgram is { } vs)
		{
			vertex = ProgramInterpreter.Evaluate(vs.Program, vs.Parameters, factory, (register, lane) => ReadAttribute(vs.Program, register, lane), propertyNames);
			Resolve?.Invoke(vertex);
		}
		// With tessellation the fragment inputs come from the domain program, whose outputs are not matched to the vertex program's.
		bool tessellated = variant.GetStage(ShaderType.Hull) is not null || variant.GetStage(ShaderType.Domain) is not null;
		ProgramEvaluation? interpolatorSource = tessellated ? null : vertex;
		ProgramEvaluation? fragment = null;
		if (fragmentProgram is { } ps)
		{
			fragment = ProgramInterpreter.Evaluate(ps.Program, ps.Parameters, factory, (register, lane) => ReadInterpolator(ps.Program, interpolatorSource, register, lane), propertyNames);
			GraphInputRecognizer.Apply(fragment, factory);
			Resolve?.Invoke(fragment);
		}

		GraphPassProgram result = new(pass, pass.State.Name.String, lightMode, variant.Keywords, vertex, fragment);
		result.IsTessellated = tessellated;
		result.Problems.AddRange(problems);
		if (tessellated)
		{
			result.Problems.Add("The pass is tessellated; its fragment inputs come from the domain program, which the reconstruction does not read, so they are not recognized.");
		}
		return result;
	}

	/// <summary>
	/// The variant with a fragment program that has the most of the <paramref name="preferred"/> keywords and, among those, the
	/// lowest <see cref="Score"/>.
	/// </summary>
	public static ShaderPassVariant? Choose(IEnumerable<ShaderPassVariant> variants, IReadOnlyCollection<string>? preferred)
	{
		return variants
			.Where(v => v.GetStage(ShaderType.Fragment) is not null)
			.OrderByDescending(v => preferred is null ? 0 : preferred.Count(v.Keywords.Contains))
			.ThenBy(v => Score(v.Keywords, preferred))
			.ThenBy(v => v.Keywords.ToString(), StringComparer.Ordinal)
			.FirstOrDefault();
	}

	/// <summary>
	/// Lower is better: pipeline feature keywords count ten times as much as other keywords.
	/// </summary>
	public static int Score(ShaderKeywordSet keywords, IReadOnlyCollection<string>? preferred = null)
	{
		int score = 0;
		foreach (string keyword in keywords.Keywords)
		{
			if (preferred is not null && preferred.Contains(keyword))
			{
				continue;
			}
			score += NoiseKeywordPrefixes.Any(p => keyword.StartsWith(p, StringComparison.Ordinal)) ? 10 : 1;
		}
		return score;
	}

	private (UShaderProgram, ShaderParameters)? Convert(ShaderSubProgramReference? subProgram, ShaderType stage, ISerializedProgram program, Dictionary<int, string> nameTable, List<string> problems)
	{
		if (subProgram is null)
		{
			return null;
		}
		try
		{
			ShaderSubProgramData data = blob.GetSubProgram(subProgram.BlobIndex);
			ShaderParameters parameters = subProgram.ParameterBlobIndex is { } parameterIndex
				? blob.GetParameterEntry(parameterIndex)
				: data.EmbeddedParameters ?? new ShaderParameters();
			parameters = CommonParameterMerger.Merge(parameters, program.Has_CommonParameters() ? program.CommonParameters : null, nameTable);
			if (platform == GPUPlatform.Vulkan)
			{
				(UShaderProgram vulkanProgram, ShaderParameters vulkanParameters) = VulkanGraphPrograms.Convert(data, parameters, version, stage);
				RecordPerMaterialWidths(vulkanParameters);
				return (vulkanProgram, vulkanParameters);
			}
			RecordPerMaterialWidths(parameters);
			DxbcContainer container = DxbcContainer.Parse(UnityDirectXProgram.GetContainer(data.ProgramData, version, GPUPlatform.D3D11));
			DirectXProgramToUsil converter = new(container);
			converter.Convert();
			new UsilResourceMetadder().Run(converter.Shader, parameters);
			return (converter.Shader, parameters);
		}
		catch (Exception ex)
		{
			problems.Add($"{subProgram.Stage} program {subProgram.BlobIndex}: {ex.Message}");
			return null;
		}
	}

	/// <summary>
	/// Records the component count of every <c>UnityPerMaterial</c> member of <paramref name="parameters"/>.
	/// </summary>
	private void RecordPerMaterialWidths(ShaderParameters parameters)
	{
		if (parameters.FindConstantBuffer(ProgramInterpreter.PerMaterialBuffer) is { } perMaterial)
		{
			foreach (ConstantBufferParameter parameter in perMaterial.Parameters)
			{
				PerMaterialWidths[parameter.Name] = parameter.IsMatrix ? 16 : parameter.Columns == 1 ? parameter.Rows : parameter.Columns;
			}
		}
	}

	private SgExpression ReadAttribute(UShaderProgram program, int register, int lane)
	{
		foreach (UsilInputOutput input in program.Inputs)
		{
			if (input.Register == register && (input.Mask & (1 << lane)) != 0)
			{
				string name = InterpolatorClassifier.GetAttributeName(input.SemanticName, input.SemanticIndex);
				return factory.Source(new SgSource(SgSourceKind.Attribute, name, lane - input.FirstComponent));
			}
		}
		return factory.Unknown($"v{register}");
	}

	private SgExpression ReadInterpolator(UShaderProgram program, ProgramEvaluation? vertex, int register, int lane)
	{
		foreach (UsilInputOutput input in program.Inputs)
		{
			if (input.Register != register || (input.Mask & (1 << lane)) == 0)
			{
				continue;
			}
			int component = lane - input.FirstComponent;
			if (input.SemanticName.Equals("SV_Position", StringComparison.OrdinalIgnoreCase))
			{
				return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PixelPosition, component));
			}
			if (input.SemanticName.Equals("SV_IsFrontFace", StringComparison.OrdinalIgnoreCase))
			{
				return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.FrontFace, 0));
			}
			string semantic = $"{input.SemanticName}{input.SemanticIndex}";
			if (vertex is null)
			{
				return factory.Source(new SgSource(SgSourceKind.Interpolator, semantic, component));
			}
			SgExpression?[]? written = vertex.GetOutput(input.SemanticName, input.SemanticIndex);
			SgExpression? value = written is not null && component < written.Length ? written[component] : null;
			return InterpolatorClassifier.Classify(value, component, semantic, factory, CameraRelative);
		}
		return factory.Unknown($"v{register}");
	}
}
