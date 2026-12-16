using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure;
using AssetRipper.IO.Files;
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
/// Unity compiles it, for the original program's profile. Kernels decompiled from another graphics API have no Direct3D
/// program of their own; with <see cref="TesterOptions.Reference"/>, they are compared with the Direct3D program of the same
/// compute shader, kernel and keywords in a Direct3D build of the same project.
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
		decompilerOptions.Platform = options.Platform;
		decompilerOptions.MaxVariantsPerPass = options.MaxVariants;
		decompilerOptions.KeepOriginalPrograms = options.Compile;
		bool compile = options.Compile && D3DShaderCompiler.IsAvailable;
		Dictionary<string, StageReport> reference = compile && options.Reference is not null ? LoadReference(options) : [];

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
			ShaderTestResult testResult = Test(shaders[i], $"shaders/{fileNames[i]}", decompilerOptions, compile, options.CompileFlags, reference, options.Dxc);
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
	/// <param name="reference">The Direct3D kernel stages of a reference build by <see cref="GetReferenceKey"/>, for kernels
	/// without an original Direct3D program, or null.</param>
	/// <param name="dxc">Whether kernels whose original (or reference) program is DXIL are compiled with DXC, see
	/// <see cref="DxcStageCompiler"/>.</param>
	public static ShaderTestResult Test(IComputeShader shader, string file, ShaderDecompilerOptions decompilerOptions, bool compile, uint flags, IReadOnlyDictionary<string, StageReport>? reference = null, bool dxc = false)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, decompilerOptions);
		stopwatch.Stop();
		ShaderTestResult testResult = new(result, shader.Collection.Name, shader.PathID, file, stopwatch.Elapsed.TotalSeconds);
		ShaderTestRunner.CheckSamplerNames(testResult);
		if (compile && result.Status != DecompilationStatus.Failed)
		{
			CompileKernels(testResult, flags, reference, dxc);
		}
		return testResult;
	}

	/// <summary>
	/// The key of a kernel variant in a reference build: the compute shader, the kernel's position and name, and its keywords.
	/// </summary>
	public static string GetReferenceKey(string shader, int kernel, string name, IEnumerable<string> keywords)
	{
		return $"{shader}|{kernel.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{name}|{string.Join(' ', keywords.Order(StringComparer.Ordinal))}";
	}

	/// <summary>
	/// Decompiles the compute shaders of the reference build and keeps the Direct3D program of every kernel variant.
	/// </summary>
	private static Dictionary<string, StageReport> LoadReference(TesterOptions options)
	{
		Logger.Info(LogCategory.General, $"Loading the reference build {options.Reference}");
		using GameStructure gameStructure = GameStructure.Load([options.Reference!], LocalFileSystem.Instance, new CoreConfiguration());
		Dictionary<string, StageReport> stages = new(StringComparer.Ordinal);
		foreach (IComputeShader shader in gameStructure.FileCollection.FetchAssets().OfType<IComputeShader>())
		{
			if (options.Filter is null || shader.Name.String.Contains(options.Filter, StringComparison.OrdinalIgnoreCase))
			{
				AddReferenceStages(stages, shader);
			}
		}
		Logger.Info(LogCategory.General, $"The reference build has {stages.Count} Direct3D kernel variants");
		return stages;
	}

	/// <summary>
	/// Decompiles a compute shader of a reference build and adds the Direct3D program of each of its kernel variants to
	/// <paramref name="stages"/>, by <see cref="GetReferenceKey"/>.
	/// </summary>
	public static void AddReferenceStages(Dictionary<string, StageReport> stages, IComputeShader shader)
	{
		ShaderDecompilerOptions decompilerOptions = new();
		decompilerOptions.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, decompilerOptions);
		for (int k = 0; k < result.Passes.Count; k++)
		{
			foreach (VariantReport variant in result.Passes[k].Variants)
			{
				if (variant.Stages.FirstOrDefault() is { HasOriginalProgram: true } stage)
				{
					stages.TryAdd(GetReferenceKey(result.ShaderName, k, result.Passes[k].Name, variant.Keywords), stage);
				}
			}
		}
	}

	private static void CompileKernels(ShaderTestResult testResult, uint flags, IReadOnlyDictionary<string, StageReport>? reference, bool dxc)
	{
		for (int k = 0; k < testResult.Result.Passes.Count; k++)
		{
			PassReport kernel = testResult.Result.Passes[k];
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
				StageReport? original = stage;
				if (stage is { HasOriginalProgram: false } && reference is not null)
				{
					original = reference.GetValueOrDefault(GetReferenceKey(testResult.Result.ShaderName, k, kernel.Name, variant.Keywords));
				}
				CompileResult compile;
				if (dxc && DxcStageCompiler.Applies(original))
				{
					// A kernel decompiled from another API is compiled for the profile of its DXIL reference program.
					compile = DxcStageCompiler.Compile(kernel.HlslProgram, original!, StageName, kernel.Name, variant.Defines);
				}
				else
				{
					string profile = stage is { Profile.Length: > 0 } ? stage.Profile : "cs_5_0";
					D3DCompileResult result = D3DShaderCompiler.Compile(kernel.HlslProgram, kernel.Name, profile, variant.Defines, flags);
					ProgramMatch? match = result.Success && original is not null ? ProgramComparer.Compare(original, result.Bytecode) : null;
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
