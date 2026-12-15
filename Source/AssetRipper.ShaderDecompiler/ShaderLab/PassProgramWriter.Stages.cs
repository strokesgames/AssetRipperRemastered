using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// The geometry, hull and domain stages of <see cref="PassProgramWriter"/>.
/// </summary>
/// <remarks>
/// <para>
/// Direct3D 11 geometry, hull and domain programs are converted like vertex and fragment programs and written by
/// <see cref="HlslStageChainWriter"/>, with <c>#pragma geometry</c>, <c>#pragma hull</c> and <c>#pragma domain</c> and the
/// matching <c>#pragma require</c> lines, so that Unity compiles the pass with the same stages. Unity skips such a pass on
/// graphics APIs without those stages.
/// </para>
/// <para>
/// The pragmas name the entry functions for every variant, so the stages are written only when every variant of the pass
/// has the same set of them and all of them were converted. Otherwise the pass is written as before, with its vertex and
/// fragment programs only, and the stages are reported as unsupported with the reason.
/// </para>
/// </remarks>
internal sealed partial class PassProgramWriter
{
	/// <summary>
	/// Whether the geometry, hull and domain programs of the blocks are written.
	/// </summary>
	private bool writeStageChains;

	/// <summary>
	/// The geometry, hull and domain programs of one variant.
	/// </summary>
	/// <param name="Hull">The hull program, or null.</param>
	/// <param name="Domain">The domain program, or null.</param>
	/// <param name="Geometry">The geometry program, or null.</param>
	private sealed record class StageChain(ConvertedStage? Hull, ConvertedStage? Domain, ConvertedStage? Geometry)
	{
		public IEnumerable<(ShaderType Stage, ConvertedStage Converted)> Stages
		{
			get
			{
				if (Hull is not null)
				{
					yield return (ShaderType.Hull, Hull);
				}
				if (Domain is not null)
				{
					yield return (ShaderType.Domain, Domain);
				}
				if (Geometry is not null)
				{
					yield return (ShaderType.Geometry, Geometry);
				}
			}
		}
	}

	/// <summary>
	/// Whether this writer converts programs of <paramref name="stage"/> besides the vertex and fragment programs.
	/// </summary>
	private bool ConvertsStage(ShaderType stage)
	{
		return platform == GPUPlatform.D3D11 && stage is ShaderType.Geometry or ShaderType.Hull or ShaderType.Domain;
	}

	/// <summary>
	/// The serialized program whose common parameters a stage's sub-programs use.
	/// </summary>
	private ISerializedProgram GetSerializedProgram(ShaderType stage)
	{
		if (platform == GPUPlatform.Vulkan)
		{
			// Unity files every Vulkan sub-program under the vertex program.
			return pass.ProgVertex;
		}
		return stage switch
		{
			ShaderType.Vertex => pass.ProgVertex,
			ShaderType.Geometry => pass.ProgGeometry,
			ShaderType.Hull => pass.ProgHull,
			ShaderType.Domain => pass.ProgDomain,
			_ => pass.ProgFragment,
		};
	}

	/// <summary>
	/// The name of the entry function of a stage.
	/// </summary>
	internal static string GetEntryPoint(ShaderType stage)
	{
		return stage switch
		{
			ShaderType.Vertex => HlslVariantWriter.VertexFunctionName,
			ShaderType.Geometry => HlslStageChainWriter.GeometryFunctionName,
			ShaderType.Hull => HlslStageChainWriter.HullFunctionName,
			ShaderType.Domain => HlslStageChainWriter.DomainFunctionName,
			_ => HlslVariantWriter.FragmentFunctionName,
		};
	}

	private StageChain? ConvertChain(ShaderPassVariant variant)
	{
		if (!ConvertsStage(ShaderType.Geometry))
		{
			return null;
		}
		ConvertedStage? hull = ConvertStage(variant, ShaderType.Hull);
		ConvertedStage? domain = ConvertStage(variant, ShaderType.Domain);
		ConvertedStage? geometry = ConvertStage(variant, ShaderType.Geometry);
		return hull is null && domain is null && geometry is null ? null : new StageChain(hull, domain, geometry);
	}

	/// <summary>
	/// Decides whether the blocks' geometry, hull and domain programs can be written, and reports why not.
	/// </summary>
	private void ResolveStageChains(List<Block> blocks, PassReport report)
	{
		writeStageChains = false;
		List<StageChain> chains = blocks.Where(b => b.Chain is not null).Select(b => b.Chain!).ToList();
		if (chains.Count == 0)
		{
			return;
		}

		HashSet<ShaderType> stages = chains.SelectMany(c => c.Stages).Select(s => s.Stage).ToHashSet();
		string? problem = null;
		if (chains.Count != blocks.Count || chains.Any(c => !c.Stages.Select(s => s.Stage).ToHashSet().SetEquals(stages)))
		{
			problem = "Its variants do not all have the same geometry, hull and domain programs.";
		}
		else if (stages.Contains(ShaderType.Hull) != stages.Contains(ShaderType.Domain))
		{
			problem = stages.Contains(ShaderType.Hull) ? "It has a hull program without a domain program." : "It has a domain program without a hull program.";
		}
		else if (chains.SelectMany(c => c.Stages).FirstOrDefault(s => s.Converted.Converted is null) is { Converted: not null } failed)
		{
			problem = $"A {failed.Stage.ToString().ToLowerInvariant()} program could not be decompiled: {string.Join(" ", failed.Converted.Report.Reasons)}";
		}
		else
		{
			problem = chains.SelectMany(c => c.Stages)
				.Select(s => HlslStageChainWriter.FindMissingDeclaration(s.Converted.Converted!.Program, ToFunctionType(s.Stage)))
				.FirstOrDefault(m => m is not null);
		}

		if (problem is null)
		{
			writeStageChains = true;
			return;
		}
		foreach (ShaderType stage in (ReadOnlySpan<ShaderType>)[ShaderType.Hull, ShaderType.Domain, ShaderType.Geometry])
		{
			string name = stage.ToString();
			if (stages.Contains(stage) && !report.UnsupportedStages.Contains(name))
			{
				report.UnsupportedStages.Add(name);
			}
		}
		report.Reasons.Add($"The pass is written without its {string.Join(" and ", stages.Order().Select(s => s.ToString().ToLowerInvariant()))} programs. {problem}");
	}

	/// <summary>
	/// The converted programs the blocks are written with: vertex and fragment programs, and the geometry, hull and domain
	/// programs and hull phases when the stages are written.
	/// </summary>
	private IEnumerable<UShaderProgram?> GetWrittenPrograms(List<Block> blocks)
	{
		foreach (Block block in blocks)
		{
			yield return block.Vertex?.Converted?.Program;
			yield return block.Fragment?.Converted?.Program;
			if (!writeStageChains || block.Chain is null)
			{
				continue;
			}
			foreach ((ShaderType _, ConvertedStage stage) in block.Chain.Stages)
			{
				if (stage.Converted?.Program is not { } program)
				{
					continue;
				}
				yield return program;
				foreach (UsilHullPhase phase in program.StageInfo?.Phases ?? [])
				{
					yield return phase.Program;
				}
			}
		}
	}

	/// <summary>
	/// Writes the entry point and requirement pragmas of the geometry, hull and domain stages.
	/// </summary>
	private void AppendStagePragmas(IndentedTextBuilder program, List<Block> blocks)
	{
		if (!writeStageChains)
		{
			return;
		}
		StageChain? chain = blocks.Select(b => b.Chain).FirstOrDefault(c => c is not null);
		if (chain is null)
		{
			return;
		}
		if (chain.Hull is not null)
		{
			program.AppendLine($"#pragma hull {HlslStageChainWriter.HullFunctionName}");
			program.AppendLine($"#pragma domain {HlslStageChainWriter.DomainFunctionName}");
		}
		if (chain.Geometry is not null)
		{
			program.AppendLine($"#pragma geometry {HlslStageChainWriter.GeometryFunctionName}");
		}
		if (chain.Hull is not null)
		{
			program.AppendLine("#pragma require tessellation tessHW");
		}
		if (chain.Geometry is not null)
		{
			program.AppendLine("#pragma require geometry");
		}
	}

	private void AddChainStages(List<HlslDeclarationBuilder.Stage> stages, Block block)
	{
		if (!writeStageChains || block.Chain is null)
		{
			return;
		}
		foreach ((ShaderType _, ConvertedStage stage) in block.Chain.Stages)
		{
			if (stage.Converted is { } converted)
			{
				stages.Add(new HlslDeclarationBuilder.Stage(converted.Program, converted.Parameters));
			}
		}
	}

	/// <summary>
	/// Writes a block whose variants have geometry, hull or domain programs.
	/// </summary>
	private static string WriteChainBlock(Block block, int indent)
	{
		StageChain chain = block.Chain!;
		UShaderProgram? vertex = block.Vertex?.Converted?.Program;
		UShaderProgram? fragment = block.Fragment?.Converted?.Program;
		UShaderProgram? hull = chain.Hull?.Converted?.Program;
		UShaderProgram? domain = chain.Domain?.Converted?.Program;
		UShaderProgram? geometry = chain.Geometry?.Converted?.Program;
		StringBuilder builder = new();
		HlslStageChainWriter writer;
		try
		{
			writer = new HlslStageChainWriter(vertex, hull, domain, geometry, fragment);
			writer.Write(builder, indent);
		}
		catch (Exception ex)
		{
			Logger.Verbose(LogCategory.Export, $"Writing shader variant HLSL failed: {ex}");
			List<StageReport> stages = [];
			if (block.Vertex is not null)
			{
				stages.Add(block.Vertex.Report);
			}
			stages.AddRange(chain.Stages.Select(s => s.Converted.Report));
			if (block.Fragment is not null)
			{
				stages.Add(block.Fragment.Report);
			}
			return WriteFailedChain(block.Variants.Select(v => v.Report).ToList(), stages, hull, domain, geometry, ex, indent);
		}

		foreach ((ShaderPassVariant variant, VariantReport report) in block.Variants)
		{
			AddStageReport(report, block.Vertex, writer.VertexUnhandled);
			AddStageReport(report, chain.Hull, writer.HullUnhandled);
			AddStageReport(report, chain.Domain, writer.DomainUnhandled);
			AddStageReport(report, chain.Geometry, writer.GeometryUnhandled);
			AddStageReport(report, block.Fragment, writer.FragmentUnhandled);
			report.Status = DecompilationStatusExtensions.Combine(report.Stages.Select(s => s.Status));
			if ((vertex is null && variant.GetStage(ShaderType.Vertex) is not null) || (fragment is null && variant.GetStage(ShaderType.Fragment) is not null))
			{
				report.Reasons.Add(vertex is null ? "The vertex program failed; a stub was written." : "The fragment program failed; a stub was written.");
			}
		}
		return builder.ToString();
	}

	/// <summary>
	/// Reports the variants of a block whose HLSL could not be written as failed and writes stubs in its place.
	/// </summary>
	/// <remarks>
	/// The stubs have the signatures and stage declarations of the programs and no code, so the entry points the pass's
	/// pragmas name still exist and the pass still compiles. The programs passed the declaration check of
	/// <see cref="ResolveStageChains"/>, so the stubs can be written; if even they fail, the exception reaches the shader
	/// writer, which reports the whole pass as failed.
	/// </remarks>
	/// <param name="reports">The reports of the block's variants.</param>
	/// <param name="stages">The reports of the block's stages, which every variant copies as failed.</param>
	/// <param name="hull">The hull program, or null.</param>
	/// <param name="domain">The domain program, or null.</param>
	/// <param name="geometry">The geometry program, or null.</param>
	/// <param name="exception">Why the block could not be written.</param>
	/// <param name="indent">The indentation.</param>
	/// <returns>The stub structs and entry functions.</returns>
	internal static string WriteFailedChain(IReadOnlyList<VariantReport> reports, IReadOnlyList<StageReport> stages, UShaderProgram? hull, UShaderProgram? domain, UShaderProgram? geometry, Exception exception, int indent)
	{
		foreach (VariantReport report in reports)
		{
			foreach (StageReport stage in stages)
			{
				StageReport copy = stage.Clone();
				copy.Status = DecompilationStatus.Failed;
				report.Stages.Add(copy);
			}
			report.Status = DecompilationStatus.Failed;
			report.Reasons.Add($"Writing HLSL failed: {exception.GetType().Name}: {exception.Message}");
		}
		StringBuilder builder = new();
		new HlslStageChainWriter(null, CreateStub(hull), CreateStub(domain), CreateStub(geometry), null).Write(builder, indent);
		return builder.ToString();
	}

	/// <summary>
	/// The USIL function type of a geometry, hull or domain stage.
	/// </summary>
	private static UShaderFunctionType ToFunctionType(ShaderType stage)
	{
		return stage switch
		{
			ShaderType.Hull => UShaderFunctionType.Hull,
			ShaderType.Domain => UShaderFunctionType.Domain,
			ShaderType.Geometry => UShaderFunctionType.Geometry,
			_ => UShaderFunctionType.Unknown,
		};
	}

	/// <summary>
	/// Adds the reports of the geometry, hull and domain programs of a block that was written without them.
	/// </summary>
	private void ReportUnwrittenChain(Block block)
	{
		if (writeStageChains || block.Chain is null)
		{
			return;
		}
		foreach ((ShaderPassVariant _, VariantReport report) in block.Variants)
		{
			foreach ((ShaderType _, ConvertedStage stage) in block.Chain.Stages)
			{
				StageReport copy = stage.Report.Clone();
				if (copy.Status != DecompilationStatus.Failed)
				{
					copy.Status = DecompilationStatus.Failed;
					copy.Reasons.Add("Not written, see the pass reasons.");
				}
				report.Stages.Add(copy);
			}
			report.Status = DecompilationStatusExtensions.Combine(report.Stages.Select(s => s.Status));
		}
	}

	/// <summary>
	/// A program with the signatures and declarations of <paramref name="program"/> and no code, or null.
	/// </summary>
	private static UShaderProgram? CreateStub(UShaderProgram? program)
	{
		if (program is null)
		{
			return null;
		}
		UShaderProgram stub = new();
		stub.ShaderFunctionType = program.ShaderFunctionType;
		stub.Inputs.AddRange(program.Inputs);
		stub.Outputs.AddRange(program.Outputs);
		stub.StageInfo = program.StageInfo?.CloneWithoutCode();
		UsilInstruction returnInstruction = new();
		returnInstruction.InstructionType = UsilInstructionType.Return;
		stub.Instructions.Add(returnInstruction);
		return stub;
	}
}
