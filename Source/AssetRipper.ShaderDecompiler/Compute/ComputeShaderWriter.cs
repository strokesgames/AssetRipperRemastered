using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Hlsl.Naming;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Writes the kernels of a compute shader as one <c>.compute</c> source file.
/// </summary>
/// <remarks>
/// <para>
/// Each kernel gets a <c>#pragma kernel</c> line with a kernel macro, <c>DECOMPILED_KERNEL_n</c>, that Unity defines only
/// while it compiles that kernel. The keyword pragmas cover the keyword sets of every kernel, with
/// <c>multi_compile_local</c> for local keywords, because compute shaders have no <c>shader_feature</c>. A preprocessor
/// chain maps the kernel macro and the kernel's keywords to a branch number in <c>DECOMPILED_VARIANT</c>, and one branch
/// per distinct program holds its declarations, thread group memory and kernel function, as the pass writer does for
/// shader variants. Keyword sets the build did not contain select the kernel's default branch, the one with the fewest keywords.
/// </para>
/// <para>
/// Declarations that are the same in every program are written once, see <see cref="HlslDeclarationBuilder"/> for programs
/// converted to USIL and <see cref="ComputeTextDeclarationMerger"/> for kernels a translator wrote as HLSL text; since every
/// kernel was compiled from the same source, that is usually all of them. A program that cannot be converted gets an empty
/// kernel and is reported as failed. Kernels that need Shader Model 6 add the pragmas that compile the file with DXC.
/// </para>
/// </remarks>
internal sealed class ComputeShaderWriter
{
	/// <summary>
	/// The macro the selection chain defines to the number of the branch.
	/// </summary>
	public const string VariantMacro = "DECOMPILED_VARIANT";

	/// <summary>
	/// The prefix of the macro that the <c>#pragma kernel</c> line of each kernel defines.
	/// </summary>
	public const string KernelMacroPrefix = "DECOMPILED_KERNEL_";

	/// <summary>
	/// The stage name of kernel programs in the reports.
	/// </summary>
	public const string StageName = "Compute";

	/// <summary>
	/// The pass kind of kernels in the reports.
	/// </summary>
	public const string KernelKind = "Kernel";

	private const int MaxListedKeywordSets = 8;

	private readonly IReadOnlyList<ComputeKernelSource> kernels;
	private readonly IComputeKernelBackend backend;
	private readonly ShaderDecompilerOptions options;
	private readonly string rendererName;

	/// <summary>
	/// Creates a writer.
	/// </summary>
	/// <param name="kernels">The kernels of the selected renderer.</param>
	/// <param name="backend">The backend that converts their programs.</param>
	/// <param name="options">The options.</param>
	/// <param name="rendererName">The name of the renderer the programs come from, for the header comment.</param>
	public ComputeShaderWriter(IReadOnlyList<ComputeKernelSource> kernels, IComputeKernelBackend backend, ShaderDecompilerOptions options, string rendererName)
	{
		this.kernels = kernels;
		this.backend = backend;
		this.options = options;
		this.rendererName = rendererName;
	}

	/// <summary>
	/// One branch: one program of one kernel.
	/// </summary>
	private sealed class Block(int number, ComputeKernelSource kernel, ComputeKernelProgram program, ComputeConvertedKernel? converted, StageReport report)
	{
		public int Number { get; } = number;
		public ComputeKernelSource Kernel { get; } = kernel;
		public ComputeKernelProgram Program { get; } = program;
		public ComputeConvertedKernel? Converted { get; private set; } = converted;
		public StageReport Report { get; private set; } = report;
		public List<VariantReport> Variants { get; } = [];

		/// <summary>
		/// Replaces the conversion with another one of the same program.
		/// </summary>
		public void Replace(ComputeConvertedKernel? converted, StageReport report)
		{
			Converted = converted;
			Report = report;
		}
	}

	/// <summary>
	/// Writes the source and adds one pass report per kernel to <paramref name="result"/>.
	/// </summary>
	public string Write(ShaderDecompilationResult result)
	{
		List<Block> blocks = [];
		List<ComputeKernelSource> stripped = [];
		List<(ComputeKernelSource Kernel, PassReport Report, List<Block> Blocks)> written = [];
		foreach (ComputeKernelSource kernel in kernels)
		{
			PassReport report = new(0, kernel.Index, KernelKind, kernel.Name);
			report.SubProgramsFound = kernel.Programs.Count;
			report.VariantsFound = kernel.Programs.Sum(p => p.KeywordSets.Count);
			result.Passes.Add(report);
			if (kernel.Programs.Count == 0)
			{
				// Unity strips the programs of kernels that no build variant uses; the kernel stays so that kernel indices do not move.
				report.Status = DecompilationStatus.Skipped;
				report.Reasons.Add("The kernel has no programs in the build; an empty kernel is written so that the kernel indices stay the same.");
				stripped.Add(kernel);
				continue;
			}
			List<ComputeKernelProgram> ordered = [.. kernel.Programs.OrderBy(p => p.DefaultKeywords.Count)];
			int limit = options.MaxVariantsPerPass > 0 ? Math.Min(options.MaxVariantsPerPass, ordered.Count) : ordered.Count;
			List<Block> kernelBlocks = [];
			for (int i = 0; i < ordered.Count; i++)
			{
				ComputeKernelProgram program = ordered[i];
				if (i >= limit)
				{
					foreach (ShaderKeywordSet keywords in program.KeywordSets)
					{
						VariantReport skipped = new(keywords.Keywords);
						skipped.Status = DecompilationStatus.Skipped;
						skipped.Reasons.Add("Not written because of the variant limit.");
						report.Variants.Add(skipped);
					}
					continue;
				}
				Block block = Convert(blocks.Count, kernel, program, IndexOf(kernel.Programs, program));
				blocks.Add(block);
				kernelBlocks.Add(block);
				foreach (ShaderKeywordSet keywords in program.KeywordSets)
				{
					VariantReport variant = new(keywords.Keywords);
					variant.Emitted = true;
					variant.Defines.AddRange(keywords.Keywords);
					variant.Defines.Add(GetKernelMacro(kernel));
					report.Variants.Add(variant);
					block.Variants.Add(variant);
				}
			}
			report.VariantsEmitted = kernelBlocks.Sum(b => b.Variants.Count);
			report.Target = GetTarget(kernelBlocks);
			written.Add((kernel, report, kernelBlocks));
		}
		ConvertCounterBuffersUsedOtherwise(blocks);
		ComputeViewComponentConsensus.Apply([.. blocks.Select(b => b.Converted).OfType<UsilComputeKernel>().Select(k => (k.Program, k.Parameters))]);

		IndentedTextBuilder text = new();
		text.AppendLine($"// Compute shader decompiled from its {rendererName} programs: {Count(kernels.Count, "kernel")}, {Count(blocks.Count, "program")} written.");
		foreach (ComputeKernelSource kernel in kernels)
		{
			text.AppendLine($"#pragma kernel {kernel.Name} {GetKernelMacro(kernel)}");
		}
		foreach (string line in BuildKeywordPragmas())
		{
			text.AppendLine(line);
		}
		foreach (string line in ShaderModel6Pragmas.BuildForFeatures(GetRequiredFeatures(blocks)))
		{
			text.AppendLine(line);
		}
		text.AppendLine(string.Empty);

		Dictionary<Block, ShaderParameters> declarationParameters = MergeGlobals(blocks);
		HlslDeclarationBuilder declarations = new(blocks.Select(b => GetStages(b, declarationParameters)).ToList());
		declarations.Build(0);
		List<ComputeTextDeclaration> sharedText = ComputeTextDeclarationMerger.Merge(
			blocks.Select(b => b.Converted is TextComputeKernel t ? t.Declarations : []).ToList(), out List<List<ComputeTextDeclaration>> ownText);
		text.AppendRaw(declarations.GlobalDeclarations);
		text.AppendRaw(WriteTextDeclarations(sharedText));
		WriteSelection(text, written);

		foreach (Block block in blocks)
		{
			text.AppendLine($"{(block.Number == 0 ? "#if" : "#elif")} {VariantMacro} == {block.Number.ToString(CultureInfo.InvariantCulture)}");
			text.AppendLine($"// Kernel {block.Kernel.Name}");
			foreach (VariantReport variant in block.Variants.Take(MaxListedKeywordSets))
			{
				text.AppendLine($"// Keywords: {(variant.Keywords.Count == 0 ? "<none>" : string.Join(' ', variant.Keywords))}");
			}
			if (block.Variants.Count > MaxListedKeywordSets)
			{
				text.AppendLine($"// and {(block.Variants.Count - MaxListedKeywordSets).ToString(CultureInfo.InvariantCulture)} more keyword sets");
			}
			text.AppendRaw(declarations.VariantDeclarations[block.Number]);
			text.AppendRaw(WriteTextDeclarations(ownText[block.Number]));
			text.AppendRaw(WriteKernel(block));
		}
		if (blocks.Count > 0)
		{
			text.AppendLine("#endif");
		}
		foreach (ComputeKernelSource kernel in stripped)
		{
			StringBuilder stub = new();
			HlslComputeKernelWriter.WriteStub(stub, 0, kernel.Name, []);
			text.AppendLine($"#if defined({GetKernelMacro(kernel)})");
			text.AppendLine($"// Kernel {kernel.Name} has no programs in the build.");
			text.AppendRaw(stub.ToString());
			text.AppendLine("#endif");
		}

		string source = ShaderDecompilation.NormalizeLineEndings(text.ToString());
		foreach ((ComputeKernelSource _, PassReport report, List<Block> kernelBlocks) in written)
		{
			report.HlslProgram = source;
			report.Status = DecompilationStatusExtensions.Combine(report.Variants.Where(v => v.Emitted).Select(v => v.Status));
		}
		return source;
	}

	private static string Count(int count, string noun)
	{
		return $"{count.ToString(CultureInfo.InvariantCulture)} {noun}{(count == 1 ? string.Empty : "s")}";
	}

	/// <summary>
	/// The macro the <c>#pragma kernel</c> line of a kernel defines.
	/// </summary>
	public static string GetKernelMacro(ComputeKernelSource kernel)
	{
		return $"{KernelMacroPrefix}{kernel.Index.ToString(CultureInfo.InvariantCulture)}";
	}

	private Block Convert(int number, ComputeKernelSource kernel, ComputeKernelProgram program, int programIndex)
	{
		(ComputeConvertedKernel? converted, StageReport report) = ConvertProgram(kernel, program, programIndex, null);
		return new Block(number, kernel, program, converted, report);
	}

	/// <summary>
	/// Converts again the programs that use a view as an append or consume buffer while other programs use the view of the same
	/// name otherwise, keeping it a <c>RWStructuredBuffer</c> (see <see cref="ComputeCounterBufferConsensus"/>).
	/// </summary>
	private void ConvertCounterBuffersUsedOtherwise(List<Block> blocks)
	{
		List<(Block Block, UsilComputeKernel Kernel)> converted = [.. blocks.Where(b => b.Converted is UsilComputeKernel).Select(b => (b, (UsilComputeKernel)b.Converted!))];
		HashSet<string> plain = ComputeCounterBufferConsensus.FindViewsUsedOtherwise([.. converted.Select(c => (c.Kernel.Program, c.Kernel.Parameters))]);
		if (plain.Count == 0)
		{
			return;
		}
		foreach ((Block block, UsilComputeKernel kernel) in converted)
		{
			if (ComputeCounterBufferConsensus.UsesAsCounterBuffer(kernel.Program, kernel.Parameters, plain))
			{
				(ComputeConvertedKernel? again, StageReport report) = ConvertProgram(block.Kernel, block.Program, IndexOf(block.Kernel.Programs, block.Program), plain);
				block.Replace(again, report);
			}
		}
	}

	/// <summary>
	/// Converts one program of a kernel and reports how it went.
	/// </summary>
	/// <param name="kernel">The kernel.</param>
	/// <param name="program">The program.</param>
	/// <param name="programIndex">The position of the program in the kernel, for the report.</param>
	/// <param name="plainCounterViews">The views to keep <c>RWStructuredBuffer</c>s, or null.</param>
	private (ComputeConvertedKernel? Converted, StageReport Report) ConvertProgram(ComputeKernelSource kernel, ComputeKernelProgram program, int programIndex, IReadOnlySet<string>? plainCounterViews)
	{
		StageReport report = new(StageName, "Compute", unchecked((uint)programIndex));
		report.EntryPoint = kernel.Name;
		ComputeConvertedKernel? converted;
		try
		{
			converted = plainCounterViews is null ? backend.Convert(kernel, program) : backend.Convert(kernel, program, plainCounterViews);
			report.Profile = converted.Profile;
			if (options.KeepOriginalPrograms && converted.OriginalContainer is not null)
			{
				report.OriginalProgram = converted.OriginalContainer;
				report.Parameters = program.Parameters;
			}
			switch (converted)
			{
				case UsilComputeKernel usil:
					if (usil.Program.UnsupportedInstructions.Count > 0)
					{
						report.UnsupportedInstructions.AddRange(usil.Program.UnsupportedInstructions);
						report.Status = DecompilationStatus.Partial;
						report.Reasons.Add($"{usil.Program.UnsupportedInstructions.Count.ToString(CultureInfo.InvariantCulture)} unsupported instructions.");
					}
					if (usil.Notes.Count > 0)
					{
						report.Status = DecompilationStatus.Partial;
						report.Reasons.AddRange(usil.Notes);
					}
					break;
				case TextComputeKernel translated:
					if (translated.Unsupported.Count > 0)
					{
						report.UnsupportedInstructions.AddRange(translated.Unsupported);
						report.Status = DecompilationStatus.Partial;
						report.Reasons.Add($"{translated.Unsupported.Count.ToString(CultureInfo.InvariantCulture)} constructs could not be translated.");
					}
					if (translated.Assumptions.Count > 0)
					{
						// The code the assumed values guard can differ from the original.
						report.Status = DecompilationStatus.Partial;
						report.Reasons.AddRange(translated.Assumptions);
					}
					break;
			}
		}
		catch (Exception ex)
		{
			converted = null;
			report.Status = DecompilationStatus.Failed;
			report.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Verbose(LogCategory.Export, $"Compute kernel {kernel.Name} (program {programIndex}) failed: {ex}");
		}
		return (converted, report);
	}

	private static int IndexOf(IReadOnlyList<ComputeKernelProgram> programs, ComputeKernelProgram program)
	{
		for (int i = 0; i < programs.Count; i++)
		{
			if (ReferenceEquals(programs[i], program))
			{
				return i;
			}
		}
		return -1;
	}

	private static IReadOnlyList<HlslDeclarationBuilder.Stage> GetStages(Block block, Dictionary<Block, ShaderParameters> declarationParameters)
	{
		return block.Converted is UsilComputeKernel converted
			? [new HlslDeclarationBuilder.Stage(converted.Program, declarationParameters.GetValueOrDefault(block) ?? converted.Parameters)]
			: [];
	}

	/// <summary>
	/// The parameters that declare the kernels whose compiler laid out <c>$Globals</c> for each kernel alone, with one layout for
	/// all of them (see <see cref="ComputeGlobalsLayout"/>); empty when there are none or their layouts cannot be merged.
	/// </summary>
	private static Dictionary<Block, ShaderParameters> MergeGlobals(List<Block> blocks)
	{
		Dictionary<Block, ShaderParameters> result = [];
		List<(Block Block, UsilComputeKernel Kernel)> packed = [.. blocks.Where(b => b.Converted is UsilComputeKernel { PackedGlobals: true }).Select(b => (b, (UsilComputeKernel)b.Converted!))];
		if (ComputeGlobalsLayout.Merge([.. packed.Select(p => (p.Kernel.Program, p.Kernel.Parameters))]) is { } merged)
		{
			for (int i = 0; i < packed.Count; i++)
			{
				result[packed[i].Block] = merged[i];
			}
		}
		return result;
	}

	/// <summary>
	/// The <c>#pragma require</c> features of every written kernel, which need Shader Model 6 and DXC.
	/// </summary>
	private static SortedSet<string> GetRequiredFeatures(List<Block> blocks)
	{
		SortedSet<string> features = new(StringComparer.Ordinal);
		foreach (Block block in blocks)
		{
			switch (block.Converted)
			{
				case UsilComputeKernel usil:
					features.UnionWith(usil.Program.RequiredFeatures);
					break;
				case TextComputeKernel translated:
					features.UnionWith(translated.RequiredFeatures);
					break;
			}
		}
		return features;
	}

	private static string WriteTextDeclarations(List<ComputeTextDeclaration> declarations)
	{
		StringBuilder builder = new();
		foreach (ComputeTextDeclaration declaration in declarations)
		{
			builder.Append(declaration.Text).Append('\n');
		}
		return builder.ToString();
	}

	private static string GetTarget(List<Block> blocks)
	{
		string? profile = blocks.Select(b => b.Report.Profile).FirstOrDefault(p => p.Length > 0);
		return profile is { Length: >= 4 } ? profile[3..].Replace('_', '.') : "5.0";
	}

	private List<string> BuildKeywordPragmas()
	{
		List<ShaderKeywordSet> sets = [.. kernels.SelectMany(k => k.Programs).SelectMany(p => p.KeywordSets)];
		Dictionary<string, int> order = new(StringComparer.Ordinal);
		HashSet<string> local = new(StringComparer.Ordinal);
		foreach (ComputeKernelSource kernel in kernels)
		{
			foreach (string keyword in kernel.KeywordOrder)
			{
				order.TryAdd(keyword, order.Count);
			}
			local.UnionWith(kernel.LocalKeywords);
		}
		return KeywordPragmaBuilder.Build(sets, k => order.GetValueOrDefault(k, int.MaxValue), local.Contains, "multi_compile_local");
	}

	/// <summary>
	/// Writes the chain that sets <see cref="VariantMacro"/> from the kernel macro and the kernel's keywords.
	/// </summary>
	private static void WriteSelection(IndentedTextBuilder text, List<(ComputeKernelSource Kernel, PassReport Report, List<Block> Blocks)> written)
	{
		bool firstKernel = true;
		foreach ((ComputeKernelSource kernel, PassReport _, List<Block> blocks) in written)
		{
			if (blocks.Count == 0)
			{
				continue;
			}
			text.AppendLine($"{(firstKernel ? "#if" : "#elif")} defined({GetKernelMacro(kernel)})");
			firstKernel = false;
			List<string> kernelKeywords = [.. blocks.SelectMany(b => b.Program.KeywordSets).SelectMany(s => s.Keywords).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
			if (blocks.Count == 1)
			{
				text.AppendLine($"#define {VariantMacro} {blocks[0].Number.ToString(CultureInfo.InvariantCulture)}");
				continue;
			}
			// The first block is the default: it has the fewest keywords and takes every combination not listed.
			bool firstBlock = true;
			foreach (Block block in blocks.Skip(1))
			{
				List<string> conditions = block.Program.KeywordSets.Select(s => PassProgramWriter.GetCondition(s, kernelKeywords)).ToList();
				string condition = conditions.Count == 1 ? conditions[0] : string.Join(" || ", conditions.Select(c => $"({c})"));
				text.AppendLine($"{(firstBlock ? "#if" : "#elif")} {condition}");
				text.AppendLine($"#define {VariantMacro} {block.Number.ToString(CultureInfo.InvariantCulture)}");
				firstBlock = false;
			}
			text.AppendLine("#else");
			text.AppendLine($"#define {VariantMacro} {blocks[0].Number.ToString(CultureInfo.InvariantCulture)}");
			text.AppendLine("#endif");
		}
		if (firstKernel)
		{
			return;
		}
		// Without a kernel macro nothing is selected; an undefined macro would read as branch 0.
		text.AppendLine("#else");
		text.AppendLine($"#define {VariantMacro} -1");
		text.AppendLine("#endif");
	}

	private static string WriteKernel(Block block)
	{
		StringBuilder builder = new();
		if (block.Converted is TextComputeKernel translated)
		{
			if (translated.Lines.Count > 0)
			{
				// HLSLcc's temporaries that only hold samples of one texture are named after it, as in the vertex and
				// fragment programs translated from text.
				builder.Append(HlslTextLocalNamer.Apply(string.Join('\n', translated.Lines))).Append('\n');
			}
			CopyReports(block, []);
			return builder.ToString();
		}
		if (block.Converted is not UsilComputeKernel converted)
		{
			// The stage report says why; the kernel is empty, so the variant is reported as failed.
			HlslComputeKernelWriter.WriteStub(builder, 0, block.Kernel.Name, block.Program.ThreadGroupSize);
			CopyReports(block, []);
			return builder.ToString();
		}
		try
		{
			HlslComputeKernelWriter writer = new(converted.Program, block.Kernel.Name, block.Program.ThreadGroupSize);
			writer.Write(builder, 0);
			CopyReports(block, writer.Unhandled);
		}
		catch (Exception ex)
		{
			Logger.Verbose(LogCategory.Export, $"Writing compute kernel {block.Kernel.Name} failed: {ex}");
			builder.Clear();
			HlslComputeKernelWriter.WriteStub(builder, 0, block.Kernel.Name, block.Program.ThreadGroupSize);
			block.Report.Status = DecompilationStatus.Failed;
			block.Report.Reasons.Add($"Writing HLSL failed: {ex.GetType().Name}: {ex.Message}");
			CopyReports(block, []);
		}
		return builder.ToString();
	}

	private static void CopyReports(Block block, List<string> unhandled)
	{
		foreach (VariantReport variant in block.Variants)
		{
			StageReport stage = block.Report.Clone();
			if (unhandled.Count > 0)
			{
				stage.UnhandledInstructions.AddRange(unhandled);
				if (stage.Status == DecompilationStatus.Ok)
				{
					stage.Status = DecompilationStatus.Partial;
				}
				stage.Reasons.Add($"{unhandled.Count.ToString(CultureInfo.InvariantCulture)} instructions have no HLSL writer.");
			}
			variant.Stages.Add(stage);
			variant.Status = stage.Status;
		}
	}
}
