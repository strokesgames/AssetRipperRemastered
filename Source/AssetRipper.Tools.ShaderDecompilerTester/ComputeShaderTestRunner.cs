using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using System.Diagnostics;
using System.Text;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// Decompiles every compute shader of a loaded game, compiles each kernel variant with D3DCompile and compares it with the
/// original program.
/// </summary>
/// <remarks>
/// Each kernel variant is compiled from the whole <c>.compute</c> source with its keywords and its kernel macro defined, as
/// Unity compiles it, for the original program's profile.
/// </remarks>
internal static class ComputeShaderTestRunner
{
	/// <summary>
	/// The stage name of kernels in the compile results.
	/// </summary>
	public const string StageName = "compute";

	private static readonly Lock CompilesLock = new();

	/// <summary>
	/// Runs the test and returns the results in a stable order.
	/// </summary>
	public static List<ShaderTestResult> Run(TesterOptions options, GameStructure gameStructure)
	{
		List<IComputeShader> shaders = gameStructure.FileCollection.FetchAssets().OfType<IComputeShader>()
			.Where(s => options.Filter is null || s.Name.String.Contains(options.Filter, StringComparison.OrdinalIgnoreCase))
			.ToList();
		Logger.Info(LogCategory.General, $"Found {shaders.Count} compute shaders");

		string shaderFolder = Path.Combine(options.Output, "shaders");
		Directory.CreateDirectory(shaderFolder);

		ShaderDecompilerOptions decompilerOptions = new();
		decompilerOptions.MaxVariantsPerPass = options.MaxVariants;
		decompilerOptions.KeepOriginalPrograms = options.Compile;
		bool compile = options.Compile && D3DShaderCompiler.IsAvailable;

		HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
		string[] fileNames = new string[shaders.Count];
		for (int i = 0; i < shaders.Count; i++)
		{
			string baseName = ShaderTestRunner.SanitizeFileName(shaders[i].Name.String);
			string fileName = $"{baseName}.compute";
			for (int n = 1; !usedNames.Add(fileName); n++)
			{
				fileName = $"{baseName}_{n}.compute";
			}
			fileNames[i] = fileName;
		}

		ShaderTestResult[] results = new ShaderTestResult[shaders.Count];
		ParallelOptions parallelOptions = new();
		parallelOptions.MaxDegreeOfParallelism = options.Parallelism;
		Parallel.For(0, shaders.Count, parallelOptions, i =>
		{
			ShaderTestResult testResult = Test(shaders[i], $"shaders/{fileNames[i]}", decompilerOptions, compile, options.CompileFlags, options.Dxc);
			File.WriteAllText(Path.Combine(shaderFolder, fileNames[i]), testResult.Result.Text, new UTF8Encoding(false));
			results[i] = testResult;
		});
		return [.. results];
	}

	/// <summary>
	/// Decompiles one compute shader and, when <paramref name="compile"/> is set, compiles each kernel variant and compares it
	/// with the original program.
	/// </summary>
	/// <param name="shader">The compute shader.</param>
	/// <param name="file">The path of the written source relative to the output folder, for the report.</param>
	/// <param name="decompilerOptions">The decompiler options; the comparison needs <see cref="ShaderDecompilerOptions.KeepOriginalPrograms"/>.</param>
	/// <param name="compile">Whether to compile the kernel variants.</param>
	/// <param name="flags">The D3DCOMPILE flags.</param>
	/// <param name="dxc">Whether kernels decompiled from DXIL programs are compiled with DXC, see <see cref="DxcStageCompiler"/>.</param>
	public static ShaderTestResult Test(IComputeShader shader, string file, ShaderDecompilerOptions decompilerOptions, bool compile, uint flags, bool dxc = false)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, decompilerOptions);
		stopwatch.Stop();
		ShaderTestResult testResult = new(result, shader.Collection.Name, shader.PathID, file, stopwatch.Elapsed.TotalSeconds);
		ShaderTestRunner.CheckSamplerNames(testResult);
		if (compile && result.Status != DecompilationStatus.Failed)
		{
			CompileKernels(testResult, flags, dxc);
		}
		return testResult;
	}

	private static void CompileKernels(ShaderTestResult testResult, uint flags, bool dxc)
	{
		foreach (PassReport kernel in testResult.Result.Passes)
		{
			if (kernel.HlslProgram.Length == 0)
			{
				continue;
			}
			foreach (VariantReport variant in kernel.Variants)
			{
				if (!variant.Emitted)
				{
					continue;
				}
				StageReport? stage = variant.Stages.FirstOrDefault();
				CompileResult compile;
				if (dxc && DxcStageCompiler.Applies(stage))
				{
					compile = DxcStageCompiler.Compile(kernel.HlslProgram, stage!, StageName, kernel.Name, variant.Defines);
				}
				else
				{
					string profile = stage is { Profile.Length: > 0 } ? stage.Profile : "cs_5_0";
					D3DCompileResult result = D3DShaderCompiler.Compile(kernel.HlslProgram, kernel.Name, profile, variant.Defines, flags);
					ProgramMatch? match = result.Success && stage is not null ? ProgramComparer.Compare(stage, result.Bytecode) : null;
					compile = new(StageName, profile, result.Success, result.Messages, match);
				}
				lock (CompilesLock)
				{
					testResult.Compiles[variant] = [compile];
				}
			}
		}
	}
}
