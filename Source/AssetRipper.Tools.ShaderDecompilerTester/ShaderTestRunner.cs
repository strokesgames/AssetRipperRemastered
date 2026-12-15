using AssetRipper.Assets;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure;
using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using System.Diagnostics;
using System.Text;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// Loads a game, decompiles every shader and compiles the result.
/// </summary>
internal static class ShaderTestRunner
{
	/// <summary>
	/// Guards writes to <see cref="ShaderTestResult.Compiles"/> from the parallel shader loop.
	/// </summary>
	private static readonly Lock CompilesLock = new();

	/// <summary>
	/// Runs the test and returns the results in a stable order.
	/// </summary>
	public static List<ShaderTestResult> Run(TesterOptions options)
	{
		Logger.Info(LogCategory.General, $"Loading {string.Join(", ", options.Inputs)}");
		using GameStructure gameStructure = GameStructure.Load(options.Inputs, LocalFileSystem.Instance, new CoreConfiguration());
		List<IShader> shaders = gameStructure.FileCollection.FetchAssets().OfType<IShader>()
			.Where(s => options.Filter is null || GetName(s).Contains(options.Filter, StringComparison.OrdinalIgnoreCase))
			.ToList();
		Logger.Info(LogCategory.General, $"Found {shaders.Count} shaders");

		string shaderFolder = Path.Combine(options.Output, "shaders");
		Directory.CreateDirectory(shaderFolder);

		ShaderDecompilerOptions decompilerOptions = new();
		decompilerOptions.Platform = options.Platform;
		decompilerOptions.MaxVariantsPerPass = options.MaxVariants;
		decompilerOptions.KeepOriginalPrograms = options.Compile;

		bool compile = options.Compile && D3DShaderCompiler.IsAvailable;
		if (options.Compile && !compile)
		{
			Logger.Warning(LogCategory.General, "d3dcompiler_47.dll is not available; skipping the compile check.");
		}

		ShaderTestResult[] results = new ShaderTestResult[shaders.Count];
		HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
		string[] fileNames = new string[shaders.Count];
		for (int i = 0; i < shaders.Count; i++)
		{
			string baseName = SanitizeFileName(GetName(shaders[i]));
			string fileName = $"{baseName}.shader";
			for (int n = 1; !usedNames.Add(fileName); n++)
			{
				fileName = $"{baseName}_{n}.shader";
			}
			fileNames[i] = fileName;
		}

		int done = 0;
		ParallelOptions parallelOptions = new();
		parallelOptions.MaxDegreeOfParallelism = options.Parallelism;
		Parallel.For(0, shaders.Count, parallelOptions, i =>
		{
			IShader shader = shaders[i];
			Stopwatch stopwatch = Stopwatch.StartNew();
			ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, decompilerOptions);
			stopwatch.Stop();
			File.WriteAllText(Path.Combine(shaderFolder, fileNames[i]), result.Text, new UTF8Encoding(false));

			ShaderTestResult testResult = new(result, shader.Collection.Name, shader.PathID, $"shaders/{fileNames[i]}", stopwatch.Elapsed.TotalSeconds);
			CheckSamplerNames(testResult);
			if (compile)
			{
				CompilePasses(testResult, options.CompileFlags);
			}
			results[i] = testResult;

			int count = Interlocked.Increment(ref done);
			if (count % 10 == 0 || count == shaders.Count)
			{
				Logger.Info(LogCategory.General, $"{count}/{shaders.Count} shaders");
			}
		});

		return [.. results];
	}

	/// <summary>
	/// Records the sampler names Unity would reject in each pass. D3DCompile accepts any sampler name, so the compile check
	/// alone does not find them.
	/// </summary>
	private static void CheckSamplerNames(ShaderTestResult testResult)
	{
		foreach (PassReport pass in testResult.Result.Passes)
		{
			if (pass.HlslProgram.Length > 0)
			{
				testResult.RejectedSamplers[pass] = UnitySamplerNameValidator.FindRejectedSamplers(pass.HlslProgram);
			}
		}
	}

	private static void CompilePasses(ShaderTestResult testResult, uint flags)
	{
		foreach (PassReport pass in testResult.Result.Passes)
		{
			if (pass.HlslProgram.Length == 0)
			{
				continue;
			}
			string version = GetFallbackProfileVersion(pass.Target);
			foreach (VariantReport variant in pass.Variants)
			{
				if (!variant.Emitted)
				{
					continue;
				}
				List<CompileResult> compiles =
				[
					CompileStage(pass, variant, "Vertex", pass.VertexEntryPoint, $"vs_{version}", flags),
					CompileStage(pass, variant, "Fragment", pass.FragmentEntryPoint, $"ps_{version}", flags),
				];
				lock (CompilesLock)
				{
					testResult.Compiles[variant] = compiles;
				}
			}
		}
	}

	/// <summary>
	/// The Direct3D profile version for stages without a profile of their own (stubs), from Unity's <c>#pragma target</c> level.
	/// </summary>
	/// <remarks>
	/// Levels below 4.0 and 4.5 are not Direct3D profiles; Unity compiles them with the 4.0 and 5.0 profiles.
	/// </remarks>
	internal static string GetFallbackProfileVersion(string target)
	{
		return target switch
		{
			"2.0" or "2.5" or "3.0" or "3.5" => "4_0",
			"4.5" or "4.6" => "5_0",
			_ => target.Replace('.', '_'),
		};
	}

	private static CompileResult CompileStage(PassReport pass, VariantReport variant, string stageName, string entryPoint, string fallbackProfile, uint flags)
	{
		StageReport? stage = variant.Stages.FirstOrDefault(s => string.Equals(s.Stage, stageName, StringComparison.Ordinal));
		string profile = stage is not null && stage.Profile.Length > 0 ? stage.Profile : fallbackProfile;
		string entry = stage is not null && stage.EntryPoint.Length > 0 ? stage.EntryPoint : entryPoint;
		D3DCompileResult result = D3DShaderCompiler.Compile(pass.HlslProgram, entry, profile, variant.Defines, flags);
		ProgramMatch? match = result.Success && stage is not null ? ProgramComparer.Compare(stage, result.Bytecode) : null;
		return new CompileResult(stageName.ToLowerInvariant(), profile, result.Success, result.Messages, match);
	}

	private static string GetName(IShader shader)
	{
		return shader.Has_ParsedForm() ? shader.ParsedForm.Name.String : shader.Name.String;
	}

	/// <summary>
	/// Turns a shader name into a safe file name: path separators and reserved characters become underscores and no ".." remains.
	/// </summary>
	public static string SanitizeFileName(string name)
	{
		StringBuilder builder = new(name.Length);
		char[] invalid = Path.GetInvalidFileNameChars();
		foreach (char c in name)
		{
			builder.Append(c is '/' or '\\' or ':' || invalid.Contains(c) ? '_' : c);
		}
		string result = builder.ToString().Replace("..", "_", StringComparison.Ordinal).Trim(' ', '.');
		return result.Length == 0 ? "unnamed" : result;
	}
}
