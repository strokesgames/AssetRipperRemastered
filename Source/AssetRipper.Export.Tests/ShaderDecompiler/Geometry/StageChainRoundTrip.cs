using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Compiles a pipeline with geometry, or hull and domain, programs with d3dcompiler_47, decompiles every stage, compiles
/// the decompiled source again and compares each stage with its original program.
/// </summary>
/// <remarks>
/// The source must use the decompiler's entry point names: <c>vert</c>, <c>hull</c>, <c>domain</c>, <c>geom</c> and
/// <c>frag</c>. The compiler only exists on Windows, so the tests that use this skip elsewhere.
/// </remarks>
internal static class StageChainRoundTrip
{
	/// <summary>
	/// The result of a round trip.
	/// </summary>
	/// <param name="Hlsl">The decompiled source.</param>
	/// <param name="Matches">The comparison of each recompiled stage with its original, by entry point.</param>
	/// <param name="Programs">The converted programs, by entry point.</param>
	public sealed record class Result(string Hlsl, IReadOnlyDictionary<string, ProgramMatch> Matches, IReadOnlyDictionary<string, UShaderProgram> Programs);

	/// <summary>
	/// Runs the round trip for a vertex, geometry and fragment pipeline.
	/// </summary>
	/// <param name="source">The HLSL source.</param>
	/// <param name="profileSuffix">The shader model of the profiles, such as 5_0.</param>
	public static Result RunGeometry(string source, string profileSuffix = "5_0")
	{
		return Run(source, [("vert", $"vs_{profileSuffix}"), ("geom", $"gs_{profileSuffix}"), ("frag", $"ps_{profileSuffix}")]);
	}

	/// <summary>
	/// Runs the round trip for a vertex, hull, domain and fragment pipeline, optionally with a geometry program.
	/// </summary>
	public static Result RunTessellation(string source, bool withGeometry = false)
	{
		List<(string, string)> stages = [("vert", "vs_5_0"), ("hull", "hs_5_0"), ("domain", "ds_5_0")];
		if (withGeometry)
		{
			stages.Add(("geom", "gs_5_0"));
		}
		stages.Add(("frag", "ps_5_0"));
		return Run(source, stages);
	}

	private static Result Run(string source, IReadOnlyList<(string Entry, string Profile)> stages)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		Dictionary<string, DxbcContainer> originals = new(StringComparer.Ordinal);
		Dictionary<string, ShaderParameters> parameters = new(StringComparer.Ordinal);
		Dictionary<string, UShaderProgram> programs = new(StringComparer.Ordinal);
		foreach ((string entry, string profile) in stages)
		{
			DxbcContainer container = ShaderRoundTrip.Compile(source, entry, profile);
			ShaderParameters stageParameters = ShaderRoundTrip.CreateParameters(container);
			originals.Add(entry, container);
			parameters.Add(entry, stageParameters);
			programs.Add(entry, Convert(container, stageParameters));
		}

		string hlsl = Write(programs, parameters);
		Dictionary<string, ProgramMatch> matches = new(StringComparer.Ordinal);
		foreach ((string entry, string profile) in stages)
		{
			DxbcContainer recompiled = ShaderRoundTrip.Compile(hlsl, entry, profile);
			matches.Add(entry, ProgramComparer.Compare(originals[entry], recompiled, parameters[entry]));
		}
		return new Result(hlsl, matches, programs);
	}

	/// <summary>
	/// Converts a program to USIL and runs the USIL passes on it and on the phases of a hull program, as the converter does.
	/// </summary>
	public static UShaderProgram Convert(DxbcContainer container, ShaderParameters parameters)
	{
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		UsilOptimizerApplier.Apply(converter.Shader, parameters);
		foreach (UsilHullPhase phase in converter.Shader.StageInfo?.Phases ?? [])
		{
			UsilOptimizerApplier.Apply(phase.Program, parameters);
		}
		return converter.Shader;
	}

	/// <summary>
	/// Writes the declarations, structs and entry functions of one variant, as the pass writer does.
	/// </summary>
	public static string Write(IReadOnlyDictionary<string, UShaderProgram> programs, IReadOnlyDictionary<string, ShaderParameters> parameters)
	{
		List<HlslDeclarationBuilder.Stage> stages = [];
		foreach ((string entry, UShaderProgram program) in programs)
		{
			stages.Add(new HlslDeclarationBuilder.Stage(program, parameters[entry]));
		}
		HlslDeclarationBuilder declarations = new([stages]);
		declarations.Build(0);
		StringBuilder builder = new();
		builder.Append(declarations.GlobalDeclarations);
		builder.Append(declarations.VariantDeclarations[0]);
		HlslStageChainWriter writer = new(
			programs.GetValueOrDefault("vert"),
			programs.GetValueOrDefault("hull"),
			programs.GetValueOrDefault("domain"),
			programs.GetValueOrDefault("geom"),
			programs.GetValueOrDefault("frag"));
		writer.Write(builder, 0);
		return builder.ToString();
	}

	/// <summary>
	/// Asserts that a recompiled stage has the original interface and exactly the original instructions.
	/// </summary>
	public static async Task AssertSameProgram(Result result, string entry)
	{
		ProgramMatch match = result.Matches[entry];
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{entry}: {string.Join("; ", match.Mismatches)}\n{result.Hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{entry}: {string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{result.Hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount).Because(entry);
	}

	/// <summary>
	/// Asserts that every stage of the round trip has its original interface and instructions.
	/// </summary>
	public static async Task AssertSamePrograms(Result result)
	{
		foreach (string entry in result.Matches.Keys)
		{
			await AssertSameProgram(result, entry);
		}
	}
}
