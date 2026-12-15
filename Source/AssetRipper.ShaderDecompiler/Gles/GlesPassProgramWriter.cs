using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Decompiles the OpenGL ES and OpenGL core programs of one pass (Unity's GLSL text) into one HLSLPROGRAM block.
/// </summary>
/// <remarks>
/// <para>
/// The block has the same shape as the Direct3D one (see <see cref="PassProgramWriter"/>): pragmas, keyword pragmas, declarations shared
/// by all variants, the <c>DECOMPILED_VARIANT</c> selection chain and one branch per distinct program. One GLSL sub-program holds both
/// stages, so variants that use the same sub-program share a branch. Each program is translated by <see cref="GlesProgramTranslator"/>.
/// </para>
/// <para>
/// A program that cannot be translated is replaced by a stub that compiles, and the variant is reported as failed with the reason.
/// The Direct3D comparison of <see cref="Validation.ProgramComparer"/> does not apply, since there is no original Direct3D program.
/// </para>
/// </remarks>
/// <param name="shader">The parsed shader.</param>
/// <param name="pass">The pass.</param>
/// <param name="blob">The selected platform's blob.</param>
/// <param name="platform">The selected platform.</param>
/// <param name="version">The Unity version.</param>
/// <param name="buildTarget">The build target.</param>
/// <param name="options">The options.</param>
internal sealed class GlesPassProgramWriter(ISerializedShader shader, ISerializedPass pass, ShaderPlatformBlob blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options)
{
	private const int MaxListedKeywordSets = 8;

	private readonly List<string> normalMaps = NormalMapSamples.GetTextures(shader);

	/// <summary>
	/// The programs of one branch.
	/// </summary>
	private sealed class Branch(int number, ShaderSubProgramReference vertex, ShaderSubProgramReference? fragment)
	{
		public int Number { get; } = number;

		public ShaderSubProgramReference Vertex { get; } = vertex;

		public ShaderSubProgramReference? Fragment { get; } = fragment;

		public GlesTranslatedProgram? Program { get; set; }

		public string? Failure { get; set; }

		public List<(ShaderPassVariant Variant, VariantReport Report)> Variants { get; } = [];
	}

	/// <summary>
	/// Whether this writer decompiles <paramref name="platform"/>.
	/// </summary>
	public static bool Handles(GPUPlatform platform)
	{
		return platform is GPUPlatform.Gles3x or GPUPlatform.GlCore or GPUPlatform.Gles20;
	}

	/// <summary>
	/// Writes the pass program, containing any failure in <paramref name="report"/>.
	/// </summary>
	public static void WriteContained(ISerializedShader shader, ISerializedPass pass, ShaderPlatformBlob blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, ShaderDecompilerOptions options, IndentedTextBuilder writer, PassReport report)
	{
		try
		{
			new GlesPassProgramWriter(shader, pass, blob, platform, version, buildTarget, options).Write(writer, report);
		}
		catch (Exception ex)
		{
			report.Status = DecompilationStatus.Failed;
			report.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Verbose(LogCategory.Export, $"GLSL pass of '{shader.Name}' failed: {ex}");
		}
	}

	/// <summary>
	/// Writes the program block of the pass into <paramref name="writer"/> and fills <paramref name="report"/>.
	/// </summary>
	public void Write(IndentedTextBuilder writer, PassReport report)
	{
		ShaderPassPrograms programs = ShaderVariantCollector.Collect(shader, pass, platform, version, buildTarget, blob);
		report.SubProgramsFound = programs.SubPrograms.Count;
		report.VariantsFound = programs.Variants.Count;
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
		List<Branch> branches = BuildBranches(written, report);
		foreach (Branch branch in branches)
		{
			Translate(branch);
		}

		bool shaderModel5 = branches.Any(b => b.Program?.NeedsShaderModel5 == true) || programs.SubPrograms.Any(s => s.ProgramType is ShaderGpuProgramType.GLES31 or ShaderGpuProgramType.GLES31AEP or ShaderGpuProgramType.GLCore43);
		report.Target = shaderModel5 ? "4.5" : "3.5";
		report.VertexEntryPoint = HlslVariantWriter.VertexFunctionName;
		report.FragmentEntryPoint = HlslVariantWriter.FragmentFunctionName;

		IndentedTextBuilder program = new();
		program.Indent = writer.Indent;
		program.AppendLine($"#pragma vertex {report.VertexEntryPoint}");
		program.AppendLine($"#pragma fragment {report.FragmentEntryPoint}");
		program.AppendLine($"#pragma target {report.Target}");
		ShaderKeywordInfo keywordInfo = ShaderKeywordInfo.Create(shader, pass, programs, blob);
		foreach (string line in KeywordPragmaBuilder.Build(written.Select(v => v.Keywords).ToList(), keywordInfo.GetOrder, keywordInfo.IsLocal))
		{
			program.AppendLine(line);
		}
		string? glslVersion = branches.Select(b => b.Program?.GlslVersion).FirstOrDefault(v => v is not null);
		program.AppendLine($"// Translated from GLSL {glslVersion ?? "(unknown version)"}. {programs.Variants.Count} variants found, {written.Count} written in {branches.Count} branches.");

		List<HlslDeclaration> shared = GlesDeclarationMerger.Merge(branches.Select(b => (IReadOnlyList<HlslDeclaration>?)b.Program?.Declarations ?? []).ToList(), out List<List<HlslDeclaration>> perBranch);
		WriteDeclarations(program, shared);

		List<string> passKeywords = written.SelectMany(v => v.Keywords.Keywords).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
		WriteSelection(program, branches, passKeywords);
		foreach (Branch branch in branches)
		{
			program.AppendLine($"{(branch.Number == 0 ? "#if" : "#elif")} {PassProgramWriter.VariantMacro} == {branch.Number.ToString(CultureInfo.InvariantCulture)}");
			foreach ((ShaderPassVariant variant, VariantReport _) in branch.Variants.Take(MaxListedKeywordSets))
			{
				program.AppendLine($"// Keywords: {variant.Keywords}");
			}
			if (branch.Variants.Count > MaxListedKeywordSets)
			{
				program.AppendLine($"// and {(branch.Variants.Count - MaxListedKeywordSets).ToString(CultureInfo.InvariantCulture)} more keyword sets");
			}
			WriteDeclarations(program, perBranch[branch.Number]);
			WriteCode(program, branch.Program is null ? GetStub(branch.Failure) : branch.Program.Code);
			FillReports(branch, shaderModel5);
		}
		program.AppendLine("#endif");

		foreach (ShaderPassVariant skipped in ordered.Skip(written.Count))
		{
			VariantReport skippedReport = new(skipped.Keywords.Keywords);
			skippedReport.Status = DecompilationStatus.Skipped;
			skippedReport.Reasons.Add("Not written because of the variant limit.");
			report.Variants.Add(skippedReport);
		}

		foreach (string stage in branches.Where(b => b.Program is not null).SelectMany(b => b.Program!.UnsupportedStages).Distinct(StringComparer.Ordinal))
		{
			report.UnsupportedStages.Add(stage);
			report.Reasons.Add($"{stage} programs are not decompiled.");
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
		List<ShaderPassVariant> result = [variants[defaultIndex]];
		result.AddRange(variants.Where((_, i) => i != defaultIndex));
		return result;
	}

	private static List<Branch> BuildBranches(List<ShaderPassVariant> variants, PassReport report)
	{
		List<Branch> branches = [];
		Dictionary<(uint, uint?), Branch> byProgram = [];
		foreach (ShaderPassVariant variant in variants)
		{
			VariantReport variantReport = new(variant.Keywords.Keywords);
			variantReport.Emitted = true;
			variantReport.Defines.AddRange(variant.Keywords.Keywords);
			report.Variants.Add(variantReport);

			ShaderSubProgramReference? vertex = variant.GetStage(ShaderType.Vertex) ?? variant.GetStage(ShaderType.Fragment);
			if (vertex is null)
			{
				variantReport.Status = DecompilationStatus.Failed;
				variantReport.Reasons.Add("The variant has no GLSL program.");
				variantReport.Emitted = false;
				continue;
			}
			ShaderSubProgramReference? fragment = variant.GetStage(ShaderType.Fragment);
			if (fragment == vertex)
			{
				fragment = null;
			}
			(uint, uint?) key = (vertex.BlobIndex, fragment?.BlobIndex);
			if (!byProgram.TryGetValue(key, out Branch? branch))
			{
				branch = new Branch(branches.Count, vertex, fragment);
				branches.Add(branch);
				byProgram.Add(key, branch);
			}
			branch.Variants.Add((variant, variantReport));
		}
		return branches;
	}

	private void Translate(Branch branch)
	{
		try
		{
			string vertexText = GlesProgramSource.GetText(blob.GetSubProgram(branch.Vertex.BlobIndex));
			string fragmentText = vertexText;
			if (branch.Fragment is not null)
			{
				string text = GlesProgramSource.GetText(blob.GetSubProgram(branch.Fragment.BlobIndex));
				if (GlesProgramSource.HasFragmentStage(text))
				{
					fragmentText = text;
				}
			}
			bool cullsNothing = !pass.State.Culling.HasName && pass.State.CullingValue == CullMode.Off;
			branch.Program = GlesProgramTranslator.Translate(vertexText, fragmentText, new GlesTranslationOptions(GetBufferNames(branch.Vertex), normalMaps, NormalMapSamples.IsMobile(buildTarget), cullsNothing));
		}
		catch (Exception ex) when (ex is GlslTranslationException or ShaderBlobException)
		{
			branch.Failure = ex.Message;
		}
		catch (Exception ex)
		{
			branch.Failure = $"{ex.GetType().Name}: {ex.Message}";
			Logger.Verbose(LogCategory.Export, $"GLSL program {branch.Vertex.BlobIndex} of '{shader.Name}' failed: {ex}");
		}
	}

	/// <summary>
	/// The constant buffer names in Unity's parameter metadata of a sub-program, or none when it cannot be read.
	/// </summary>
	private List<string> GetBufferNames(ShaderSubProgramReference subProgram)
	{
		try
		{
			ShaderParameters? parameters = subProgram.ParameterBlobIndex is { } index
				? blob.GetParameterEntry(index)
				: blob.GetSubProgram(subProgram.BlobIndex).EmbeddedParameters;
			return parameters?.ConstantBuffers.Select(b => b.Name).ToList() ?? [];
		}
		catch (ShaderBlobException)
		{
			// The names only confirm block names; the program translates without them.
			return [];
		}
	}

	private static void WriteDeclarations(IndentedTextBuilder program, List<HlslDeclaration> declarations)
	{
		foreach (HlslDeclaration declaration in declarations)
		{
			foreach (string line in declaration.Text.Split('\n'))
			{
				program.AppendLine(line);
			}
		}
	}

	private static void WriteCode(IndentedTextBuilder program, string code)
	{
		foreach (string line in code.TrimEnd('\n').Split('\n'))
		{
			program.AppendLine(line);
		}
	}

	/// <summary>
	/// A branch for a program that could not be translated: it compiles and outputs nothing useful.
	/// </summary>
	private static string GetStub(string? failure)
	{
		string reason = (failure ?? "unknown error").Replace('\n', ' ');
		return $$"""
			// The GLSL program could not be translated: {{reason}}
			struct v2f
			{
				float4 position : SV_POSITION;
			};

			v2f vert()
			{
				v2f o = (v2f)0;
				return o;
			}

			float4 frag(v2f i) : SV_Target0
			{
				return 0;
			}
			""";
	}

	private static void WriteSelection(IndentedTextBuilder program, List<Branch> branches, List<string> passKeywords)
	{
		bool first = true;
		foreach (Branch branch in branches)
		{
			if (branch.Number == 0)
			{
				continue;
			}
			List<string> conditions = branch.Variants.Select(v => PassProgramWriter.GetCondition(v.Variant.Keywords, passKeywords)).ToList();
			string condition = conditions.Count == 1 ? conditions[0] : string.Join(" || ", conditions.Select(c => $"({c})"));
			program.AppendLine($"{(first ? "#if" : "#elif")} {condition}");
			program.AppendLine($"#define {PassProgramWriter.VariantMacro} {branch.Number.ToString(CultureInfo.InvariantCulture)}");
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

	private static void FillReports(Branch branch, bool shaderModel5)
	{
		string suffix = shaderModel5 ? "5_0" : "4_0";
		foreach ((ShaderPassVariant _, VariantReport report) in branch.Variants)
		{
			StageReport vertex = CreateStage("Vertex", branch.Vertex, $"vs_{suffix}", HlslVariantWriter.VertexFunctionName);
			StageReport fragment = CreateStage("Fragment", branch.Fragment ?? branch.Vertex, $"ps_{suffix}", HlslVariantWriter.FragmentFunctionName);
			if (branch.Program is null)
			{
				string reason = $"The GLSL program could not be translated: {branch.Failure}";
				vertex.Status = DecompilationStatus.Failed;
				vertex.Reasons.Add(reason);
				fragment.Status = DecompilationStatus.Failed;
				fragment.Reasons.Add(reason);
				report.Reasons.Add("A stub was written.");
			}
			else
			{
				AddIssues(vertex, branch.Program.VertexIssues);
				AddIssues(fragment, branch.Program.FragmentIssues);
			}
			report.Stages.Add(vertex);
			report.Stages.Add(fragment);
			report.Status = DecompilationStatusExtensions.Combine(report.Stages.Select(s => s.Status));
		}
	}

	private static StageReport CreateStage(string stage, ShaderSubProgramReference subProgram, string profile, string entryPoint)
	{
		StageReport report = new(stage, subProgram.ProgramType.ToString(), subProgram.BlobIndex);
		report.Profile = profile;
		report.EntryPoint = entryPoint;
		return report;
	}

	private static void AddIssues(StageReport stage, List<string> issues)
	{
		if (issues.Count == 0)
		{
			return;
		}
		stage.Status = DecompilationStatus.Partial;
		stage.Reasons.AddRange(issues);
	}
}
