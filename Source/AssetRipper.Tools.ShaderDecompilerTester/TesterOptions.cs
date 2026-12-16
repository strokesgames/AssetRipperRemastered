using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// The command line options.
/// </summary>
internal sealed class TesterOptions
{
	/// <summary>
	/// The game files or folders to load.
	/// </summary>
	public List<string> Inputs { get; } = [];

	/// <summary>
	/// The output folder.
	/// </summary>
	public string Output { get; set; } = string.Empty;

	/// <summary>
	/// The platform to decompile, or null for the best one per shader.
	/// </summary>
	public GPUPlatform? Platform { get; set; }

	/// <summary>
	/// The maximum number of variants written per pass, 0 for all.
	/// </summary>
	public int MaxVariants { get; set; }

	/// <summary>
	/// Whether to compile the output with D3DCompile.
	/// </summary>
	public bool Compile { get; set; } = true;

	/// <summary>
	/// Only shaders whose name contains this text, or null for all.
	/// </summary>
	public string? Filter { get; set; }

	/// <summary>
	/// The D3DCOMPILE flags for the compile check.
	/// </summary>
	public uint CompileFlags { get; set; } = AssetRipper.ShaderDecompiler.Validation.D3DShaderCompiler.EnableBackwardsCompatibility;

	/// <summary>
	/// Whether to write the original and recompiled program of every compiled stage to the programs folder.
	/// </summary>
	public bool DumpPrograms { get; set; }

	/// <summary>
	/// The number of shaders processed in parallel.
	/// </summary>
	public int Parallelism { get; set; } = Environment.ProcessorCount;

	/// <summary>
	/// Whether compute shaders are tested instead of shaders.
	/// </summary>
	public bool Compute { get; set; }

	/// <summary>
	/// Whether stages whose original program is DXIL are compiled with DXC and compared with the original DXIL, see
	/// <see cref="DxcStageCompiler"/>.
	/// </summary>
	public bool Dxc { get; set; }

	/// <summary>
	/// A Direct3D build of the same project whose compute kernels the recompiled kernels are compared with when they were not
	/// decompiled from Direct3D programs themselves, or null.
	/// </summary>
	public string? Reference { get; set; }

	/// <summary>
	/// Whether UnityPerMaterial and UnityPerDraw are declared with the layout of the whole sub-shader, see
	/// <see cref="AssetRipper.ShaderDecompiler.ShaderDecompilerOptions.ShareSubShaderBufferLayouts"/>.
	/// </summary>
	public bool SharedLayouts { get; set; } = true;

	/// <summary>
	/// Whether passes may include Unity's shader libraries, see
	/// <see cref="AssetRipper.ShaderDecompiler.ShaderDecompilerOptions.LibraryIncludes"/>.
	/// </summary>
	public bool LibraryIncludes { get; set; }

	/// <summary>
	/// The folders with Unity packages that included libraries are compiled from, such as a project's Library/PackageCache.
	/// </summary>
	public List<string> PackageFolders { get; } = [];

	/// <summary>
	/// The CGIncludes folder of the Unity editor that included libraries are compiled from, or null.
	/// </summary>
	public string? CgIncludes { get; set; }

	/// <summary>
	/// Parses the arguments.
	/// </summary>
	/// <returns>The options, or null when the arguments are invalid.</returns>
	public static TesterOptions? Parse(string[] args)
	{
		TesterOptions options = new();
		for (int i = 0; i < args.Length; i++)
		{
			string arg = args[i];
			switch (arg)
			{
				case "--out" when i + 1 < args.Length:
					options.Output = args[++i];
					break;
				case "--platform" when i + 1 < args.Length:
					if (!Enum.TryParse(args[++i], true, out GPUPlatform platform))
					{
						Console.Error.WriteLine($"Unknown platform '{args[i]}'.");
						return null;
					}
					options.Platform = platform;
					break;
				case "--max-variants" when i + 1 < args.Length:
					options.MaxVariants = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
					break;
				case "--filter" when i + 1 < args.Length:
					options.Filter = args[++i];
					break;
				case "--parallel" when i + 1 < args.Length:
					options.Parallelism = Math.Max(1, int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture));
					break;
				case "--compile-flags" when i + 1 < args.Length:
					options.CompileFlags = Convert.ToUInt32(args[++i], 16);
					break;
				case "--no-compile":
					options.Compile = false;
					break;
				case "--compute":
					options.Compute = true;
					break;
				case "--reference" when i + 1 < args.Length:
					options.Reference = args[++i];
					break;
				case "--dump-programs":
					options.DumpPrograms = true;
					break;
				case "--dxc":
					options.Dxc = true;
					break;
				case "--no-shared-layouts":
					options.SharedLayouts = false;
					break;
				case "--library-includes":
					options.LibraryIncludes = true;
					break;
				case "--package-cache" when i + 1 < args.Length:
					options.PackageFolders.Add(args[++i]);
					break;
				case "--cgincludes" when i + 1 < args.Length:
					options.CgIncludes = args[++i];
					break;
				default:
					if (arg.StartsWith("--", StringComparison.Ordinal))
					{
						Console.Error.WriteLine($"Unknown option '{arg}'.");
						return null;
					}
					options.Inputs.Add(arg);
					break;
			}
		}
		return options.Inputs.Count > 0 && options.Output.Length > 0 ? options : null;
	}
}
