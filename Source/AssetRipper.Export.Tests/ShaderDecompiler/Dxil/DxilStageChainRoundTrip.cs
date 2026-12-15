using AssetRipper.Export.Tests.ShaderDecompiler.Geometry;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Compiles a pipeline with geometry, or hull and domain, programs with DXC, decompiles every stage from its DXIL, writes
/// them with the stage chain writer and compiles the output again: with DXC, comparing each stage with its original DXIL,
/// and with FXC for Shader Model 5, as Unity compiles the decompiled pass.
/// </summary>
/// <remarks>
/// The source must use the decompiler's entry point names: <c>vert</c>, <c>hull</c>, <c>domain</c>, <c>geom</c> and
/// <c>frag</c>. The tests that use this skip without DXC or FXC.
/// </remarks>
internal static class DxilStageChainRoundTrip
{
	/// <summary>
	/// The result of a round trip.
	/// </summary>
	/// <param name="Hlsl">The decompiled source.</param>
	/// <param name="Matches">The comparison of each stage recompiled with DXC with its original, by entry point.</param>
	/// <param name="Programs">The converted programs, by entry point.</param>
	/// <param name="Originals">The original DXIL programs, by entry point.</param>
	/// <param name="Recompiled">The DXIL programs DXC compiled from the decompiled source, by entry point.</param>
	public sealed record class Result(string Hlsl, IReadOnlyDictionary<string, ProgramMatch> Matches, IReadOnlyDictionary<string, UShaderProgram> Programs,
		IReadOnlyDictionary<string, byte[]> Originals, IReadOnlyDictionary<string, byte[]> Recompiled);

	/// <summary>
	/// Runs the round trip for a vertex, geometry and fragment pipeline.
	/// </summary>
	public static Result RunGeometry(string source)
	{
		return Run(source, [("vert", "vs"), ("geom", "gs"), ("frag", "ps")]);
	}

	/// <summary>
	/// Runs the round trip for a vertex, hull, domain and fragment pipeline.
	/// </summary>
	public static Result RunTessellation(string source)
	{
		return Run(source, [("vert", "vs"), ("hull", "hs"), ("domain", "ds"), ("frag", "ps")]);
	}

	private static Result Run(string source, IReadOnlyList<(string Entry, string Stage)> stages)
	{
		Skip.Unless(DxcCompiler.IsAvailable, DxcCompiler.Requirement);
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		Dictionary<string, byte[]> originals = new(StringComparer.Ordinal);
		Dictionary<string, UShaderProgram> programs = new(StringComparer.Ordinal);
		Dictionary<string, ShaderParameters> parameters = new(StringComparer.Ordinal);
		foreach ((string entry, string stage) in stages)
		{
			byte[] original = DxilRoundTrip.CompileDxil(source, entry, $"{stage}_6_0");
			originals.Add(entry, original);
			parameters.Add(entry, new ShaderParameters());
			programs.Add(entry, DxilProgramConverter.Convert(original, parameters[entry]).Program);
		}

		string hlsl = StageChainRoundTrip.Write(programs, parameters);
		Dictionary<string, ProgramMatch> matches = new(StringComparer.Ordinal);
		Dictionary<string, byte[]> recompiled = new(StringComparer.Ordinal);
		foreach ((string entry, string stage) in stages)
		{
			DxcCompiler.Result dxc = DxcCompiler.Compile(hlsl, entry, $"{stage}_6_0");
			if (!dxc.Success)
			{
				throw new InvalidOperationException($"DXC failed to compile {entry}:\n{dxc.Messages}\n{hlsl}");
			}
			D3DCompileResult fxc = D3DShaderCompiler.Compile(hlsl, entry, $"{stage}_5_0", []);
			if (!fxc.Success)
			{
				throw new InvalidOperationException($"FXC failed to compile {entry}:\n{fxc.Messages}\n{hlsl}");
			}
			recompiled.Add(entry, dxc.Program);
			matches.Add(entry, DxilProgramComparer.Compare(originals[entry], dxc.Program, parameters[entry])
				?? throw new InvalidOperationException($"The recompiled {entry} program could not be compared."));
		}
		return new Result(hlsl, matches, programs, originals, recompiled);
	}

	/// <summary>
	/// Asserts that a recompiled stage has the original interface and stage properties, the same count of each of
	/// <paramref name="operations"/> and at least <paramref name="minimumSimilarity"/> of the original operations.
	/// </summary>
	public static async Task AssertSameStage(Result result, string entry, double minimumSimilarity, params DxilOpCode[] operations)
	{
		ProgramMatch match = result.Matches[entry];
		string differences = string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"));
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{entry}: {string.Join("; ", match.Mismatches)}\n{result.Hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsGreaterThanOrEqualTo(minimumSimilarity).Because($"{entry}: {differences}\n{result.Hlsl}");
		Dictionary<DxilOpCode, int> original = DxilRoundTrip.CountOperations(result.Originals[entry]);
		Dictionary<DxilOpCode, int> recompiled = DxilRoundTrip.CountOperations(result.Recompiled[entry]);
		foreach (DxilOpCode operation in operations)
		{
			await Assert.That(recompiled.GetValueOrDefault(operation)).IsEqualTo(original.GetValueOrDefault(operation)).Because($"{entry}: {operation}");
			await Assert.That(original.GetValueOrDefault(operation)).IsGreaterThan(0).Because($"{entry}: the original program uses {operation}");
		}
	}
}
