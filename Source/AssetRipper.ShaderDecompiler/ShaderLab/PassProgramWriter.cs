using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Decompiles the programs of one pass and writes them as one HLSLPROGRAM block.
/// </summary>
/// <remarks>
/// <para>
/// The block starts with the entry point and target pragmas and the keyword pragmas (see <see cref="KeywordPragmaBuilder"/>),
/// then the declarations shared by all variants (see <see cref="HlslDeclarationBuilder"/>). A preprocessor chain maps each
/// recovered keyword set to a variant number in <c>DECOMPILED_VARIANT</c>, and one <c>#if</c> branch per number holds that
/// variant's own declarations, structs and entry functions. Variants that use the same programs share a branch. The default
/// variant, the one without keywords or else the one with the fewest, is number 0 and comes first; keyword combinations the
/// build did not contain also select it.
/// </para>
/// <para>
/// Failures are contained per stage: a stage that cannot be converted or written is replaced by a stub and reported.
/// </para>
/// </remarks>
/// <param name="shader">The parsed shader.</param>
/// <param name="pass">The pass.</param>
/// <param name="blob">The selected platform's blob.</param>
/// <param name="platform">The selected platform.</param>
/// <param name="version">The Unity version.</param>
/// <param name="buildTarget">The build target.</param>
/// <param name="options">The options.</param>
internal sealed partial class PassProgramWriter(ISerializedShader shader, ISerializedPass pass, ShaderPlatformBlob blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options)
{
	/// <summary>
	/// The macro the keyword selection defines to the number of the variant branch.
	/// </summary>
	public const string VariantMacro = "DECOMPILED_VARIANT";

	private const int MaxListedKeywordSets = 8;

	private readonly Dictionary<int, string> nameTable = ShaderNameTable.Create(pass);
	private readonly Dictionary<(ShaderType Stage, uint BlobIndex, uint? ParameterIndex), ConvertedStage> conversions = [];

	/// <summary>
	/// The constant buffer layouts of the whole sub-shader, which the pass declares instead of its own so that every pass
	/// declares them the same way (see <see cref="SubShaderBufferLayouts"/>), or null.
	/// </summary>
	public SubShaderBufferLayouts? SharedBufferLayouts { get; set; }

	/// <summary>
	/// The Unity shader library the pass may include instead of declaring what it declares, or null; it is not included when
	/// a keyword of the pass changes the library's declarations (see <see cref="HlslDeclarationBuilder.SetLibrary"/>).
	/// </summary>
	public Hlsl.Libraries.ShaderLibrary? Library { get; set; }

	/// <summary>
	/// The normal maps whose samples are converted to the RGB form the programs read, see
	/// <see cref="Vulkan.VulkanProgramConverter.GetNormalMapTextures"/>; empty for other platforms.
	/// </summary>
	private readonly List<string> normalMaps = platform == GPUPlatform.Vulkan ? Vulkan.VulkanProgramConverter.GetNormalMapTextures(shader, buildTarget) : [];

	/// <summary>
	/// The result of converting one sub-program, shared by every variant that uses it.
	/// </summary>
	/// <param name="Converted">The converted program, or null when the conversion failed.</param>
	/// <param name="Report">The stage report every variant copies.</param>
	private sealed record class ConvertedStage(Dx11ConvertedProgram? Converted, StageReport Report);

	/// <summary>
	/// The variants written into one preprocessor branch.
	/// </summary>
	/// <param name="Number">The branch number.</param>
	/// <param name="Vertex">The vertex program, or null.</param>
	/// <param name="Fragment">The fragment program, or null.</param>
	/// <param name="Chain">The geometry, hull and domain programs, or null when the variants have none.</param>
	private sealed record class Block(int Number, ConvertedStage? Vertex, ConvertedStage? Fragment, StageChain? Chain = null)
	{
		public List<(ShaderPassVariant Variant, VariantReport Report)> Variants { get; } = [];
	}

	/// <summary>
	/// Writes the program block of the pass into <paramref name="writer"/> and fills <paramref name="report"/>.
	/// </summary>
	public void Write(IndentedTextBuilder writer, PassReport report)
	{
		ShaderPassPrograms programs = SharedBufferLayouts?.GetPrograms(pass) ?? ShaderVariantCollector.Collect(shader, pass, platform, version, buildTarget, blob);
		report.SubProgramsFound = programs.SubPrograms.Count;
		report.VariantsFound = programs.Variants.Count;

		foreach (ShaderSubProgramReference subProgram in programs.SubPrograms)
		{
			if (subProgram.Stage is not (ShaderType.Vertex or ShaderType.Fragment) && !ConvertsStage(subProgram.Stage))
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
		List<ShaderPassVariant> written = options.MaxVariantsPerPass > 0 && ordered.Count > options.MaxVariantsPerPass
			? ordered.Take(options.MaxVariantsPerPass).ToList()
			: ordered;

		List<Block> blocks = BuildBlocks(written, report);
		List<string> passKeywords = written.SelectMany(v => v.Keywords.Keywords).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
		report.Target = GetTarget(programs.SubPrograms);
		report.VertexEntryPoint = HlslVariantWriter.VertexFunctionName;
		report.FragmentEntryPoint = HlslVariantWriter.FragmentFunctionName;

		IndentedTextBuilder program = new();
		program.Indent = writer.Indent;
		program.AppendLine($"#pragma vertex {report.VertexEntryPoint}");
		program.AppendLine($"#pragma fragment {report.FragmentEntryPoint}");
		AppendStagePragmas(program, blocks);
		program.AppendLine($"#pragma target {report.Target}");
		foreach (string line in ShaderModel6Pragmas.Build(blocks.SelectMany(b => new[] { b.Vertex?.Converted?.Program, b.Fragment?.Converted?.Program })))
		{
			program.AppendLine(line);
		}
		ShaderKeywordInfo keywordInfo = ShaderKeywordInfo.Create(shader, pass, programs, blob);
		foreach (string line in KeywordPragmaBuilder.Build(written.Select(v => v.Keywords).ToList(), keywordInfo.GetOrder, keywordInfo.IsLocal))
		{
			program.AppendLine(line);
		}
		program.AppendLine($"// {programs.Variants.Count} variants found, {written.Count} written in {blocks.Count} branches.");

		// The code of each branch is written first: the declarations of the shared buffer layouts check its identifiers.
		List<string> blockTexts = new(blocks.Count);
		foreach (Block block in blocks)
		{
			blockTexts.Add(block.Chain is not null && writeStageChains ? WriteChainBlock(block, program.Indent) : WriteBlock(block, program.Indent));
			ReportUnwrittenChain(block);
		}
		HlslDeclarationBuilder declarations = new(blocks.Select(GetStages).ToList());
		declarations.SetSharedLayouts(SharedBufferLayouts, blockTexts);
		declarations.SetKeywords(passKeywords);
		declarations.SetLibrary(Library is not null && Hlsl.Libraries.ShaderLibraryCatalog.AllowsKeywords(Library, passKeywords) ? Library : null);
		declarations.Build(program.Indent);
		if (declarations.LibraryRejection is not null)
		{
			Logger.Verbose(LogCategory.Export, $"Shader '{shader.Name}' pass {pass.State.Name}: declared without {Library?.Include}: {declarations.LibraryRejection}");
		}
		program.AppendRaw(declarations.GlobalDeclarations);

		WriteSelection(program, blocks, passKeywords);
		foreach (Block block in blocks)
		{
			program.AppendLine($"{(block.Number == 0 ? "#if" : "#elif")} {VariantMacro} == {block.Number.ToString(CultureInfo.InvariantCulture)}");
			foreach ((ShaderPassVariant variant, VariantReport _) in block.Variants.Take(MaxListedKeywordSets))
			{
				program.AppendLine($"// Keywords: {variant.Keywords}");
			}
			if (block.Variants.Count > MaxListedKeywordSets)
			{
				program.AppendLine($"// and {(block.Variants.Count - MaxListedKeywordSets).ToString(CultureInfo.InvariantCulture)} more keyword sets");
			}
			program.AppendRaw(declarations.VariantDeclarations[block.Number]);
			program.AppendRaw(blockTexts[block.Number]);
		}
		program.AppendLine("#endif");

		foreach (ShaderPassVariant skipped in ordered.Skip(written.Count))
		{
			VariantReport skippedReport = new(skipped.Keywords.Keywords);
			skippedReport.Status = DecompilationStatus.Skipped;
			skippedReport.Reasons.Add("Not written because of the variant limit.");
			report.Variants.Add(skippedReport);
		}

		report.VariantsEmitted = written.Count;
		report.HlslProgram = program.ToString();
		writer.AppendLine("HLSLPROGRAM");
		writer.AppendRaw(report.HlslProgram);
		writer.AppendLine("ENDHLSL");

		report.Status = DecompilationStatusExtensions.Combine(report.Variants.Where(v => v.Emitted).Select(v => v.Status));
		if (report.UnsupportedStages.Count > 0 && report.Status == DecompilationStatus.Ok)
		{
			report.Status = DecompilationStatus.Partial;
		}
	}

	/// <summary>
	/// Puts the default variant first: the one without keywords, or else the first one with the fewest keywords.
	/// </summary>
	internal static List<ShaderPassVariant> OrderVariants(IReadOnlyList<ShaderPassVariant> variants)
	{
		int defaultIndex = 0;
		for (int i = 1; i < variants.Count; i++)
		{
			if (variants[i].Keywords.Count < variants[defaultIndex].Keywords.Count)
			{
				defaultIndex = i;
			}
		}
		List<ShaderPassVariant> result = new(variants.Count);
		result.Add(variants[defaultIndex]);
		for (int i = 0; i < variants.Count; i++)
		{
			if (i != defaultIndex)
			{
				result.Add(variants[i]);
			}
		}
		return result;
	}

	private List<Block> BuildBlocks(List<ShaderPassVariant> variants, PassReport report)
	{
		List<Block> blocks = [];
		Dictionary<(ConvertedStage?, ConvertedStage?, StageChain?), Block> byPrograms = [];
		foreach (ShaderPassVariant variant in variants)
		{
			VariantReport variantReport = new(variant.Keywords.Keywords);
			variantReport.Emitted = true;
			variantReport.Defines.AddRange(variant.Keywords.Keywords);
			report.Variants.Add(variantReport);

			ConvertedStage? vertex = ConvertStage(variant, ShaderType.Vertex);
			ConvertedStage? fragment = ConvertStage(variant, ShaderType.Fragment);
			StageChain? chain = ConvertChain(variant);
			if (!byPrograms.TryGetValue((vertex, fragment, chain), out Block? block))
			{
				block = new Block(blocks.Count, vertex, fragment, chain);
				blocks.Add(block);
				byPrograms.Add((vertex, fragment, chain), block);
			}
			block.Variants.Add((variant, variantReport));
		}
		ResolveStageChains(blocks, report);
		return blocks;
	}

	private IReadOnlyList<HlslDeclarationBuilder.Stage> GetStages(Block block)
	{
		List<HlslDeclarationBuilder.Stage> stages = [];
		if (block.Vertex?.Converted is { } vertex)
		{
			stages.Add(new HlslDeclarationBuilder.Stage(vertex.Program, vertex.Parameters));
		}
		AddChainStages(stages, block);
		if (block.Fragment?.Converted is { } fragment)
		{
			stages.Add(new HlslDeclarationBuilder.Stage(fragment.Program, fragment.Parameters));
		}
		return stages;
	}

	/// <summary>
	/// Writes the chain that sets <see cref="VariantMacro"/> from the defined keywords.
	/// </summary>
	private static void WriteSelection(IndentedTextBuilder program, List<Block> blocks, List<string> passKeywords)
	{
		bool first = true;
		foreach (Block block in blocks)
		{
			if (block.Number == 0)
			{
				continue;
			}
			List<string> conditions = block.Variants.Select(v => GetCondition(v.Variant.Keywords, passKeywords)).ToList();
			string condition = conditions.Count == 1 ? conditions[0] : string.Join(" || ", conditions.Select(c => $"({c})"));
			program.AppendLine($"{(first ? "#if" : "#elif")} {condition}");
			program.AppendLine($"#define {VariantMacro} {block.Number.ToString(CultureInfo.InvariantCulture)}");
			first = false;
		}
		if (first)
		{
			program.AppendLine($"#define {VariantMacro} 0");
		}
		else
		{
			program.AppendLine("#else");
			program.AppendLine($"#define {VariantMacro} 0");
			program.AppendLine("#endif");
		}
	}

	/// <summary>
	/// The preprocessor condition that is true for exactly <paramref name="keywords"/> among <paramref name="passKeywords"/>.
	/// </summary>
	public static string GetCondition(ShaderKeywordSet keywords, IReadOnlyList<string> passKeywords)
	{
		if (passKeywords.Count == 0)
		{
			return "1";
		}
		List<string> parts = new(passKeywords.Count);
		foreach (string keyword in passKeywords)
		{
			parts.Add(keywords.Contains(keyword) ? $"defined({keyword})" : $"!defined({keyword})");
		}
		return string.Join(" && ", parts);
	}

	/// <summary>
	/// The pragma target: 5.0 for Shader Model 5 programs, 4.5 for Shader Model 4.1 and 4.0 otherwise.
	/// </summary>
	private string GetTarget(IReadOnlyList<ShaderSubProgramReference> subPrograms)
	{
		bool shaderModel5 = subPrograms.Any(s => s.ProgramType is ShaderGpuProgramType.DX11VertexSM50 or ShaderGpuProgramType.DX11PixelSM50
			or ShaderGpuProgramType.DX11GeometrySM50 or ShaderGpuProgramType.DX11HullSM50 or ShaderGpuProgramType.DX11DomainSM50)
			|| conversions.Values.Any(c => c.Report.Profile.EndsWith("_5_0", StringComparison.Ordinal));
		if (shaderModel5)
		{
			return "5.0";
		}
		bool shaderModel41 = conversions.Values.Any(c => c.Report.Profile.EndsWith("_4_1", StringComparison.Ordinal));
		return shaderModel41 ? "4.5" : "4.0";
	}

	private static string WriteBlock(Block block, int indent)
	{
		Dx11ConvertedProgram? vertex = block.Vertex?.Converted;
		Dx11ConvertedProgram? fragment = block.Fragment?.Converted;
		StringBuilder builder = new();
		HlslVariantWriter writer;
		try
		{
			writer = new HlslVariantWriter(vertex?.Program, fragment?.Program);
			writer.Write(builder, indent);
		}
		catch (Exception ex)
		{
			Logger.Verbose(LogCategory.Export, $"Writing shader variant HLSL failed: {ex}");
			foreach ((ShaderPassVariant _, VariantReport report) in block.Variants)
			{
				AddStageReport(report, block.Vertex, []);
				AddStageReport(report, block.Fragment, []);
				foreach (StageReport stage in report.Stages)
				{
					stage.Status = DecompilationStatus.Failed;
				}
				report.Status = DecompilationStatus.Failed;
				report.Reasons.Add($"Writing HLSL failed: {ex.GetType().Name}: {ex.Message}");
			}
			builder.Clear();
			new HlslVariantWriter(null, null).Write(builder, indent);
			return builder.ToString();
		}

		foreach ((ShaderPassVariant variant, VariantReport report) in block.Variants)
		{
			AddStageReport(report, block.Vertex, writer.VertexUnhandled);
			AddStageReport(report, block.Fragment, writer.FragmentUnhandled);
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
		return builder.ToString();
	}

	private static void AddStageReport(VariantReport report, ConvertedStage? stage, List<string> unhandled)
	{
		if (stage is null)
		{
			return;
		}
		StageReport copy = stage.Report.Clone();
		if (unhandled.Count > 0)
		{
			copy.UnhandledInstructions.AddRange(unhandled);
			if (copy.Status == DecompilationStatus.Ok)
			{
				copy.Status = DecompilationStatus.Partial;
			}
			copy.Reasons.Add($"{unhandled.Count} instructions have no HLSL writer.");
		}
		report.Stages.Add(copy);
	}

	private ConvertedStage? ConvertStage(ShaderPassVariant variant, ShaderType stage)
	{
		ShaderSubProgramReference? subProgram = variant.GetStage(stage);
		if (subProgram is null)
		{
			return null;
		}
		(ShaderType, uint, uint?) key = (stage, subProgram.BlobIndex, subProgram.ParameterBlobIndex);
		if (conversions.TryGetValue(key, out ConvertedStage? cached))
		{
			return cached;
		}

		StageReport stageReport = new(stage.ToString(), subProgram.ProgramType.ToString(), subProgram.BlobIndex);
		Dx11ConvertedProgram? converted;
		try
		{
			ShaderSubProgramData data = blob.GetSubProgram(subProgram.BlobIndex);
			ShaderParameters parameters = subProgram.ParameterBlobIndex is { } parameterIndex
				? blob.GetParameterEntry(parameterIndex)
				: data.EmbeddedParameters ?? new ShaderParameters();
			ISerializedProgram program = GetSerializedProgram(stage);
			parameters = CommonParameterMerger.Merge(parameters, program.Has_CommonParameters() ? program.CommonParameters : null, nameTable);
			converted = platform == GPUPlatform.Vulkan ? Vulkan.VulkanProgramConverter.Convert(data, parameters, version, stage, stageReport, normalMaps) : Dx11ProgramConverter.Convert(data, parameters, version);
			stageReport.Profile = converted.Container is null ? stageReport.Profile : GetProfile(converted.Container.Program);
			stageReport.EntryPoint = GetEntryPoint(stage);
			if (options.KeepOriginalPrograms && converted.Container is not null)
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
		}
		catch (Exception ex)
		{
			converted = null;
			stageReport.Status = DecompilationStatus.Failed;
			stageReport.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Verbose(LogCategory.Export, $"Shader stage {stage} (blob {subProgram.BlobIndex}) failed: {ex}");
		}
		ConvertedStage result = new(converted, stageReport);
		conversions.Add(key, result);
		return result;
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
}
