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
	/// Resolves the includes of passes that include Unity's shader libraries, or null when no pass does.
	/// </summary>
	internal static UnityIncludeResolver? IncludeResolver { get; set; }

	/// <summary>
	/// Runs the test and returns the results in a stable order.
	/// </summary>
	public static List<ShaderTestResult> Run(TesterOptions options)
	{
		Logger.Info(LogCategory.General, $"Loading {string.Join(", ", options.Inputs)}");
		using GameStructure gameStructure = GameStructure.Load(options.Inputs, LocalFileSystem.Instance, new CoreConfiguration());
		if (options.Compute)
		{
			return ComputeShaderTestRunner.Run(options, gameStructure);
		}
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
		decompilerOptions.ShareSubShaderBufferLayouts = options.SharedLayouts;
		decompilerOptions.LibraryIncludes = options.LibraryIncludes;
		IncludeResolver = options.LibraryIncludes ? new UnityIncludeResolver(options.PackageFolders, options.CgIncludes) : null;

		bool compile = options.Compile && D3DShaderCompiler.IsAvailable;
		if (options.Compile && !compile)
		{
			Logger.Warning(LogCategory.General, "d3dcompiler_47.dll is not available; skipping the compile check.");
		}
		if (compile && options.Dxc && !DxcShaderCompiler.IsAvailable)
		{
			Logger.Warning(LogCategory.General, $"{DxcShaderCompiler.Requirement} Stages from DXIL programs are compiled with FXC.");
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
			if (shader.Has_ParsedForm())
			{
				testResult.MaterialProperties = SrpBatcherCheck.GetMaterialPropertyNames(shader.ParsedForm);
			}
			CheckSamplerNames(testResult);
			if (compile)
			{
				CompilePasses(testResult, options.CompileFlags, options.DumpPrograms ? Path.Combine(options.Output, "programs") : null, options.Dxc);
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
	public static void CheckSamplerNames(ShaderTestResult testResult)
	{
		foreach (PassReport pass in testResult.Result.Passes)
		{
			if (pass.HlslProgram.Length > 0)
			{
				testResult.RejectedSamplers[pass] = UnitySamplerNameValidator.FindRejectedSamplers(pass.HlslProgram);
			}
		}
	}

	/// <summary>
	/// Compiles every stage of every written variant, compares it with the original program and records the results in
	/// <see cref="ShaderTestResult.Compiles"/>.
	/// </summary>
	/// <param name="testResult">The decompiled shader.</param>
	/// <param name="flags">The D3DCOMPILE flags.</param>
	/// <param name="dumpFolder">The folder for the original and recompiled containers, or null to write none.</param>
	/// <param name="dxc">Whether stages decompiled from DXIL programs are compiled with DXC, see <see cref="DxcStageCompiler"/>.</param>
	internal static void CompilePasses(ShaderTestResult testResult, uint flags, string? dumpFolder, bool dxc = false)
	{
		int passNumber = 0;
		foreach (PassReport pass in testResult.Result.Passes)
		{
			passNumber++;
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
					CompileStage(pass, variant, "Vertex", pass.VertexEntryPoint, $"vs_{version}", flags, dxc, testResult.MaterialProperties),
					CompileStage(pass, variant, "Fragment", pass.FragmentEntryPoint, $"ps_{version}", flags, dxc, testResult.MaterialProperties),
				];
				// Geometry, hull and domain programs are compiled when the pass writes them, which their entry points show.
				foreach (StageReport stage in variant.Stages.Where(s => s.Stage is "Geometry" or "Hull" or "Domain" && s.EntryPoint.Length > 0 && s.Status != DecompilationStatus.Failed))
				{
					compiles.Add(CompileStage(pass, variant, stage.Stage, stage.EntryPoint, stage.Profile, flags, dxc, testResult.MaterialProperties));
				}
				lock (CompilesLock)
				{
					testResult.Compiles[variant] = compiles;
				}
				if (dumpFolder is not null)
				{
					DumpPrograms(dumpFolder, testResult, passNumber, pass.Variants.IndexOf(variant), variant, compiles, flags);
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

	private static CompileResult CompileStage(PassReport pass, VariantReport variant, string stageName, string entryPoint, string fallbackProfile, uint flags, bool dxc, IReadOnlySet<string> materialProperties)
	{
		StageReport? stage = variant.Stages.FirstOrDefault(s => string.Equals(s.Stage, stageName, StringComparison.Ordinal));
		string profile = stage is not null && stage.Profile.Length > 0 ? stage.Profile : fallbackProfile;
		string entry = stage is not null && stage.EntryPoint.Length > 0 ? stage.EntryPoint : entryPoint;
		if (dxc && DxcStageCompiler.Applies(stage))
		{
			// The SRP Batcher check reads DXBC reflection, so stages compiled with DXC are not part of it.
			return DxcStageCompiler.Compile(pass.HlslProgram, stage!, stageName.ToLowerInvariant(), entry, variant.Defines, IncludeResolver);
		}
		D3DCompileResult result = CompileProgram(pass, entry, profile, variant.Defines, flags);
		ProgramMatch? match = result.Success && stage is not null ? ProgramComparer.Compare(stage, result.Bytecode) : null;
		CompileResult compile = new(stageName.ToLowerInvariant(), profile, result.Success, result.Messages, match);
		if (result.Success)
		{
			compile.Buffers = SrpBatcherCheck.KeepRelevant(SrpBatcherCheck.Reflect(result.Bytecode), materialProperties);
		}
		return compile;
	}

	/// <summary>
	/// Writes the original and recompiled container of each compiled stage, for disassembly with fxc /dumpbin.
	/// </summary>
	private static void DumpPrograms(string folder, ShaderTestResult testResult, int passNumber, int variantIndex, VariantReport variant, List<CompileResult> compiles, uint flags)
	{
		Directory.CreateDirectory(folder);
		string stem = $"{Path.GetFileNameWithoutExtension(testResult.File)}_p{passNumber}_v{variantIndex}";
		PassReport pass = testResult.Result.Passes[passNumber - 1];
		foreach (CompileResult compile in compiles)
		{
			StageReport? stage = variant.Stages.FirstOrDefault(s => string.Equals(s.Stage, compile.Stage, StringComparison.OrdinalIgnoreCase));
			if (stage?.GetOriginalProgram() is { } original)
			{
				File.WriteAllBytes(Path.Combine(folder, $"{stem}_{compile.Stage}.original.dxbc"), original);
			}
			if (compile.Success && stage is not null)
			{
				byte[] recompiled = string.Equals(compile.Compiler, DxcStageCompiler.CompilerName, StringComparison.Ordinal)
					? DxcStageCompiler.CompileProgram(pass.HlslProgram, stage.EntryPoint, compile.Profile, variant.Defines, IncludeResolver)
					: CompileProgram(pass, stage.EntryPoint, compile.Profile, variant.Defines, flags).Bytecode;
				File.WriteAllBytes(Path.Combine(folder, $"{stem}_{compile.Stage}.recompiled.dxbc"), recompiled);
			}
		}
	}

	/// <summary>
	/// Compiles the program block of a pass; one that includes Unity's libraries is compiled with the defines Unity sets
	/// and the includes resolved from the folders of the options.
	/// </summary>
	private static D3DCompileResult CompileProgram(PassReport pass, string entryPoint, string profile, IReadOnlyList<string> defines, uint flags)
	{
		if (IncludeResolver is { } resolver && pass.HlslProgram.Contains("#include \"", StringComparison.Ordinal))
		{
			return D3DShaderCompiler.Compile(pass.HlslProgram, entryPoint, profile, UnityIncludeResolver.GetDirect3D11Defines(profile, defines), resolver.Resolve, flags);
		}
		return D3DShaderCompiler.Compile(pass.HlslProgram, entryPoint, profile, defines, flags);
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
