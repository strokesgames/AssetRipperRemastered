using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates the Metal programs of one pass and writes them as one HLSLPROGRAM block, in the layout of
/// <see cref="PassProgramWriter"/>: pragmas, shared declarations, a variant selection chain and one branch per distinct
/// pair of vertex and fragment programs.
/// </summary>
/// <remarks>
/// Unity stores Metal programs as MSL source (see <see cref="UnityMetalProgram"/>), which is parsed
/// (<see cref="MslParser"/>) and translated per stage (<see cref="MslStageTranslator"/>). Failures are contained per stage:
/// a stage that cannot be translated is replaced by a stub and reported.
/// </remarks>
/// <param name="shader">The parsed shader.</param>
/// <param name="pass">The pass.</param>
/// <param name="blob">The Metal blob.</param>
/// <param name="version">The Unity version.</param>
/// <param name="buildTarget">The build target.</param>
/// <param name="options">The options.</param>
internal sealed class MetalPassProgramWriter(ISerializedShader shader, ISerializedPass pass, ShaderPlatformBlob blob, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options)
{
	private const int MaxListedKeywordSets = 8;

	/// <summary>
	/// The <c>#pragma require</c> features of a pass with SIMD-group or quad-group functions.
	/// </summary>
	private static readonly string[] WaveFeatures = ["WaveBasic", "WaveVote", "WaveBallot", "WaveMath", "QuadShuffle"];

	private readonly Dictionary<int, string> nameTable = ShaderNameTable.Create(pass);
	private readonly Dictionary<(ShaderType Stage, uint BlobIndex, uint? ParameterIndex), ConvertedStage> conversions = [];

	// Mobile programs read normal maps as Unity stores them on mobile platforms; macOS programs read them as Direct3D stores them.
	private readonly List<string> normalMaps = NormalMapSamples.IsMobile(buildTarget) ? NormalMapSamples.GetTextures(shader) : [];

	/// <summary>
	/// The translation of one sub-program, shared by every variant that uses it.
	/// </summary>
	/// <param name="Translation">The translated stage, or null when the translation failed.</param>
	/// <param name="Report">The stage report every variant copies.</param>
	private sealed record class ConvertedStage(MetalStageTranslation? Translation, StageReport Report);

	/// <summary>
	/// The variants written into one preprocessor branch.
	/// </summary>
	private sealed record class Block(int Number, ConvertedStage? Vertex, ConvertedStage? Fragment)
	{
		public List<(ShaderPassVariant Variant, VariantReport Report)> Variants { get; } = [];

		public MetalVariantWriter? Writer { get; set; }

		/// <summary>
		/// Why combining the stages failed, in which case <see cref="Writer"/> holds only stubs; null when it succeeded.
		/// </summary>
		public string? WriteFailure { get; set; }

		public List<MetalDeclaration> Declarations { get; } = [];
	}

	/// <summary>
	/// Combines the translated stages of a branch. It can be replaced so that tests can make combining fail.
	/// </summary>
	public Func<MetalStageTranslation?, MetalStageTranslation?, bool, bool, MetalVariantWriter> CreateWriter { get; set; } =
		static (vertex, fragment, vertexFailed, fragmentFailed) => new MetalVariantWriter(vertex, fragment, vertexFailed, fragmentFailed, vertexMissing: vertex is null && !vertexFailed, fragmentMissing: fragment is null && !fragmentFailed);

	/// <summary>
	/// Writes the program block of <paramref name="pass"/>, marking the pass as failed instead of throwing.
	/// </summary>
	public static void WriteContained(ISerializedShader shader, ISerializedPass pass, ShaderPlatformBlob blob, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options, IndentedTextBuilder writer, PassReport report)
	{
		try
		{
			new MetalPassProgramWriter(shader, pass, blob, version, buildTarget, options).Write(writer, report);
		}
		catch (Exception ex)
		{
			report.Status = DecompilationStatus.Failed;
			report.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
		}
	}

	/// <summary>
	/// Writes the program block of the pass into <paramref name="writer"/> and fills <paramref name="report"/>.
	/// </summary>
	public void Write(IndentedTextBuilder writer, PassReport report)
	{
		ShaderPassPrograms programs = ShaderVariantCollector.Collect(shader, pass, GPUPlatform.Metal, version, buildTarget, blob);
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
			report.Reasons.Add("The pass has no Metal sub-programs.");
			return;
		}

		List<ShaderPassVariant> ordered = OrderVariants(programs.Variants);
		List<ShaderPassVariant> written = options.MaxVariantsPerPass > 0 && ordered.Count > options.MaxVariantsPerPass
			? ordered.Take(options.MaxVariantsPerPass).ToList()
			: ordered;
		List<Block> blocks = BuildBlocks(written, report);
		bool shaderModel5 = conversions.Values.Any(c => c.Translation?.RequiresShaderModel5 == true);
		bool waveOperations = conversions.Values.Any(c => c.Translation?.RequiresWaveOperations == true);
		report.Target = waveOperations ? "5.0" : shaderModel5 ? "4.5" : "3.5";
		string profileSuffix = shaderModel5 ? "5_0" : "4_0";
		report.VertexEntryPoint = HlslVariantWriter.VertexFunctionName;
		report.FragmentEntryPoint = HlslVariantWriter.FragmentFunctionName;

		IndentedTextBuilder program = new();
		program.Indent = writer.Indent;
		program.AppendLine($"#pragma vertex {report.VertexEntryPoint}");
		program.AppendLine($"#pragma fragment {report.FragmentEntryPoint}");
		program.AppendLine($"#pragma target {report.Target}");
		if (waveOperations)
		{
			// Wave and quad intrinsics need Shader Model 6, which only DXC compiles, and OpenGL cannot run them.
			foreach (string line in ShaderModel6Pragmas.BuildForFeatures(WaveFeatures))
			{
				program.AppendLine(line);
			}
		}
		ShaderKeywordInfo keywordInfo = ShaderKeywordInfo.Create(shader, pass, programs, blob);
		foreach (string line in KeywordPragmaBuilder.Build(written.Select(v => v.Keywords).ToList(), keywordInfo.GetOrder, keywordInfo.IsLocal))
		{
			program.AppendLine(line);
		}
		program.AppendLine($"// Translated from Metal. {programs.Variants.Count.ToString(CultureInfo.InvariantCulture)} variants found, {written.Count.ToString(CultureInfo.InvariantCulture)} written in {blocks.Count.ToString(CultureInfo.InvariantCulture)} branches.");

		List<List<MetalDeclaration>> branchDeclarations = blocks.Select(_ => new List<MetalDeclaration>()).ToList();
		List<MetalDeclaration> shared = MetalSharedDeclarations.Split(blocks.Select(b => (IReadOnlyList<MetalDeclaration>)(b.Writer?.Declarations ?? [])).ToList(), branchDeclarations);
		for (int i = 0; i < blocks.Count; i++)
		{
			blocks[i].Declarations.AddRange(branchDeclarations[i]);
		}
		AppendDeclarations(program, shared);

		List<string> passKeywords = written.SelectMany(v => v.Keywords.Keywords).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
		WriteSelection(program, blocks, passKeywords);
		foreach (Block block in blocks)
		{
			program.AppendLine($"{(block.Number == 0 ? "#if" : "#elif")} {PassProgramWriter.VariantMacro} == {block.Number.ToString(CultureInfo.InvariantCulture)}");
			foreach ((ShaderPassVariant variant, VariantReport _) in block.Variants.Take(MaxListedKeywordSets))
			{
				program.AppendLine($"// Keywords: {variant.Keywords}");
			}
			if (block.Variants.Count > MaxListedKeywordSets)
			{
				program.AppendLine($"// and {(block.Variants.Count - MaxListedKeywordSets).ToString(CultureInfo.InvariantCulture)} more keyword sets");
			}
			foreach (string note in GetNotes(block))
			{
				program.AppendLine($"// Note: {note}");
			}
			foreach (string error in GetErrors(block))
			{
				program.AppendLine($"// ERROR: {error}");
			}
			if (block.WriteFailure is not null)
			{
				program.AppendLine($"// ERROR: {block.WriteFailure.ReplaceLineEndings(" ")}");
			}
			AppendDeclarations(program, block.Declarations);
			foreach (string line in block.Writer?.Code ?? [])
			{
				program.AppendLine(line);
			}
			FinishReports(block, profileSuffix);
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

	private static IEnumerable<string> GetNotes(Block block)
	{
		IEnumerable<string> vertexNotes = block.Vertex?.Translation is { } vertex ? vertex.Notes.Concat(vertex.Assumptions) : [];
		IEnumerable<string> fragmentNotes = block.Fragment?.Translation is { } fragment ? fragment.Notes.Concat(fragment.Assumptions) : [];
		return vertexNotes.Concat(fragmentNotes).Distinct(StringComparer.Ordinal);
	}

	/// <summary>
	/// The MSL constructs of the branch's stages that are not translated; the code marks each place with an
	/// <c>unsupported</c> comment.
	/// </summary>
	private static IEnumerable<string> GetErrors(Block block)
	{
		IEnumerable<string> vertexErrors = block.Vertex?.Translation is { } vertex ? vertex.Unsupported.Select(u => $"the vertex program's {u} is not translated.") : [];
		IEnumerable<string> fragmentErrors = block.Fragment?.Translation is { } fragment ? fragment.Unsupported.Select(u => $"the fragment program's {u} is not translated.") : [];
		return vertexErrors.Concat(fragmentErrors);
	}

	private static void AppendDeclarations(IndentedTextBuilder program, IEnumerable<MetalDeclaration> declarations)
	{
		foreach (MetalDeclaration declaration in declarations)
		{
			foreach (string line in declaration.Lines)
			{
				program.AppendLine(line);
			}
		}
	}

	/// <summary>
	/// Puts the default variant first: the one without keywords, or else the first one with the fewest keywords.
	/// </summary>
	private static List<ShaderPassVariant> OrderVariants(IReadOnlyList<ShaderPassVariant> variants)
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
		Dictionary<(ConvertedStage?, ConvertedStage?), Block> byPrograms = [];
		foreach (ShaderPassVariant variant in variants)
		{
			VariantReport variantReport = new(variant.Keywords.Keywords);
			variantReport.Emitted = true;
			variantReport.Defines.AddRange(variant.Keywords.Keywords);
			report.Variants.Add(variantReport);

			ConvertedStage? vertex = ConvertStage(variant, ShaderType.Vertex);
			ConvertedStage? fragment = ConvertStage(variant, ShaderType.Fragment);
			if (!byPrograms.TryGetValue((vertex, fragment), out Block? block))
			{
				block = new Block(blocks.Count, vertex, fragment);
				try
				{
					block.Writer = CreateWriter(vertex?.Translation, fragment?.Translation, vertex is { Translation: null }, fragment is { Translation: null });
				}
				catch (Exception ex)
				{
					Logger.Verbose(LogCategory.Export, $"Combining Metal stages failed: {ex}");
					// Stubs for both entry points keep the branch compilable whatever stages its variants have, as in PassProgramWriter.
					block.Writer = new MetalVariantWriter(null, null, vertexFailed: true, fragmentFailed: true);
					block.WriteFailure = $"Writing HLSL failed: {ex.GetType().Name}: {ex.Message}";
				}
				blocks.Add(block);
				byPrograms.Add((vertex, fragment), block);
			}
			block.Variants.Add((variant, variantReport));
		}
		return blocks;
	}

	private static void FinishReports(Block block, string profileSuffix)
	{
		foreach ((ShaderPassVariant variant, VariantReport report) in block.Variants)
		{
			AddStageReport(report, block.Vertex, "vs_" + profileSuffix, HlslVariantWriter.VertexFunctionName);
			AddStageReport(report, block.Fragment, "ps_" + profileSuffix, HlslVariantWriter.FragmentFunctionName);
			if (block.WriteFailure is not null)
			{
				// The branch holds only stubs, so every variant written into it failed, whatever its stages reported.
				foreach (StageReport stage in report.Stages)
				{
					stage.Status = DecompilationStatus.Failed;
				}
				report.Status = DecompilationStatus.Failed;
				report.Reasons.Add(block.WriteFailure);
				report.Reasons.Add("Stubs were written for the vertex and fragment programs.");
				continue;
			}
			report.Status = DecompilationStatusExtensions.Combine(report.Stages.Select(s => s.Status));
			if (report.Stages.Count == 0)
			{
				report.Status = DecompilationStatus.Failed;
				report.Reasons.Add("The variant has no vertex or fragment program.");
			}
			if (block.Writer is { Conflicts.Count: > 0 } writer)
			{
				report.Reasons.AddRange(writer.Conflicts);
				if (report.Status == DecompilationStatus.Ok)
				{
					report.Status = DecompilationStatus.Partial;
				}
			}
			if ((block.Vertex?.Translation is null && variant.GetStage(ShaderType.Vertex) is not null)
				|| (block.Fragment?.Translation is null && variant.GetStage(ShaderType.Fragment) is not null))
			{
				report.Reasons.Add(block.Vertex?.Translation is null ? "The vertex program failed; a stub was written." : "The fragment program failed; a stub was written.");
			}
			if ((block.Vertex is null) != (block.Fragment is null))
			{
				// The build has no Metal program for this stage, as when Unity could not compile it; the stub renders nothing.
				report.Reasons.Add(block.Vertex is null ? "The variant has no Metal vertex program; a stub was written." : "The variant has no Metal fragment program; a stub was written.");
				if (report.Status == DecompilationStatus.Ok)
				{
					report.Status = DecompilationStatus.Partial;
				}
			}
		}
	}

	private static void AddStageReport(VariantReport report, ConvertedStage? stage, string profile, string entryPoint)
	{
		if (stage is null)
		{
			return;
		}
		StageReport copy = stage.Report.Clone();
		if (stage.Translation is not null)
		{
			copy.Profile = profile;
			copy.EntryPoint = entryPoint;
		}
		report.Stages.Add(copy);
	}

	/// <summary>
	/// Writes the chain that sets <see cref="PassProgramWriter.VariantMacro"/> from the defined keywords.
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
			List<string> conditions = block.Variants.Select(v => PassProgramWriter.GetCondition(v.Variant.Keywords, passKeywords)).ToList();
			string condition = conditions.Count == 1 ? conditions[0] : string.Join(" || ", conditions.Select(c => $"({c})"));
			program.AppendLine($"{(first ? "#if" : "#elif")} {condition}");
			program.AppendLine($"#define {PassProgramWriter.VariantMacro} {block.Number.ToString(CultureInfo.InvariantCulture)}");
			first = false;
		}
		if (first)
		{
			program.AppendLine($"#define {PassProgramWriter.VariantMacro} 0");
		}
		else
		{
			program.AppendLine("#else");
			program.AppendLine($"#define {PassProgramWriter.VariantMacro} 0");
			program.AppendLine("#endif");
		}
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
		MetalStageTranslation? translation;
		try
		{
			ShaderSubProgramData data = blob.GetSubProgram(subProgram.BlobIndex);
			ShaderParameters parameters = subProgram.ParameterBlobIndex is { } parameterIndex
				? blob.GetParameterEntry(parameterIndex)
				: data.EmbeddedParameters ?? new ShaderParameters();
			ISerializedProgram serializedProgram = stage == ShaderType.Vertex ? pass.ProgVertex : pass.ProgFragment;
			parameters = CommonParameterMerger.Merge(parameters, serializedProgram.Has_CommonParameters() ? serializedProgram.CommonParameters : null, nameTable);
			UnityMetalProgram metalProgram = UnityMetalProgram.Read(data.ProgramData);
			MslProgram parsed = MslParser.Parse(metalProgram.Source);
			translation = stage == ShaderType.Vertex
				? MslStageTranslator.Translate(parsed, metalProgram.EntryPoint, stage, MetalVariantWriter.VertexInputName, MetalVariantWriter.VertexOutputName, parameters, normalMaps)
				: MslStageTranslator.Translate(parsed, metalProgram.EntryPoint, stage, MetalVariantWriter.FragmentInputName, MetalVariantWriter.FragmentOutputName, parameters, normalMaps);
			if (translation.Unsupported.Count > 0)
			{
				stageReport.UnsupportedInstructions.AddRange(translation.Unsupported);
				stageReport.Status = DecompilationStatus.Partial;
				stageReport.Reasons.Add($"{translation.Unsupported.Count.ToString(CultureInfo.InvariantCulture)} MSL constructs could not be translated.");
			}
			if (translation.Assumptions.Count > 0)
			{
				// Code behind an unknown function constant was translated for one assumed value only.
				stageReport.Status = DecompilationStatus.Partial;
				stageReport.Reasons.AddRange(translation.Assumptions);
			}
		}
		catch (Exception ex)
		{
			translation = null;
			stageReport.Status = DecompilationStatus.Failed;
			stageReport.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Verbose(LogCategory.Export, $"Metal shader stage {stage} (blob {subProgram.BlobIndex}) failed: {ex}");
		}
		ConvertedStage result = new(translation, stageReport);
		conversions.Add(key, result);
		return result;
	}
}
