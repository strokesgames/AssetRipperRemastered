using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Compiles the kernels of a compute shader source with d3dcompiler_47, decompiles them into one <c>.compute</c> source,
/// compiles every kernel of that source again and compares each with its original program.
/// </summary>
/// <remarks>
/// Unity's binding metadata is rebuilt from the reflection data of the original programs, as <see cref="ShaderRoundTrip"/>
/// does for shaders; the converter itself never reads the reflection data, which Unity strips from compute kernels.
/// </remarks>
internal static class ComputeRoundTrip
{
	/// <summary>
	/// The result of a round trip.
	/// </summary>
	/// <param name="Source">The decompiled source.</param>
	/// <param name="Decompilation">The decompiler's report.</param>
	/// <param name="Kernels">The comparison of each recompiled kernel with its original, in kernel order.</param>
	/// <param name="Recompiled">The recompiled programs, in kernel order.</param>
	public sealed record class Result(string Source, ShaderDecompilationResult Decompilation, IReadOnlyList<ProgramMatch> Kernels, IReadOnlyList<DxbcContainer> Recompiled);

	/// <summary>
	/// Runs the round trip for the kernels <paramref name="kernelNames"/> of <paramref name="source"/>.
	/// </summary>
	public static Result Run(string source, params string[] kernelNames)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		List<ComputeKernelSource> kernels = [];
		List<(DxbcContainer Original, ShaderParameters Parameters)> originals = [];
		for (int i = 0; i < kernelNames.Length; i++)
		{
			byte[] code = Compile(source, kernelNames[i], []);
			DxbcContainer original = DxbcContainer.Parse(code);
			ShaderParameters parameters = ShaderRoundTrip.CreateParameters(original);
			originals.Add((original, parameters));
			ComputeKernelProgram program = new(code, parameters, [ShaderKeywordSet.Empty], []);
			kernels.Add(new ComputeKernelSource(i, kernelNames[i], [program], new HashSet<string>(StringComparer.Ordinal), []));
		}

		(string text, ShaderDecompilationResult result) = Decompile(kernels);
		List<ProgramMatch> matches = [];
		List<DxbcContainer> recompiled = [];
		for (int i = 0; i < kernels.Count; i++)
		{
			DxbcContainer container = DxbcContainer.Parse(Compile(text, kernelNames[i], [ComputeShaderWriter.GetKernelMacro(kernels[i])]));
			recompiled.Add(container);
			matches.Add(ProgramComparer.Compare(originals[i].Original, container, originals[i].Parameters));
		}
		return new Result(text, result, matches, recompiled);
	}

	/// <summary>
	/// Writes kernels as one compute source.
	/// </summary>
	public static (string Text, ShaderDecompilationResult Result) Decompile(IReadOnlyList<ComputeKernelSource> kernels)
	{
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = new("Test");
		ComputeShaderWriter writer = new(kernels, new DirectXComputeKernelBackend(), options, "Direct3D 11");
		string text = writer.Write(result);
		return (text, result);
	}

	/// <summary>
	/// Compiles one kernel for cs_5_0.
	/// </summary>
	public static byte[] Compile(string source, string kernel, IReadOnlyList<string> defines)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		D3DCompileResult result = D3DShaderCompiler.Compile(source, kernel, "cs_5_0", defines);
		if (!result.Success)
		{
			throw new InvalidOperationException($"{result.Messages}\n{source}");
		}
		return result.Bytecode;
	}

	/// <summary>
	/// Asserts that a recompiled kernel has the interface and exactly the instructions of the original.
	/// </summary>
	public static async Task AssertSameProgram(ProgramMatch match, string source)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{source}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{source}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}

	/// <summary>
	/// The declarations of a program with an opcode.
	/// </summary>
	public static List<ShdrInstruction> Find(DxbcContainer container, Opcode opcode)
	{
		return container.Program.Instructions.Where(i => i.Opcode == opcode).ToList();
	}
}
