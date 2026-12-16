using AssetRipper.Import.Logging;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// Decompiles every shader of a game and checks the output with D3DCompile.
/// </summary>
internal static class Program
{
	private const string Usage = """
		Usage: AssetRipper.Tools.ShaderDecompilerTester <game path>... --out <folder> [options]
		  --platform <name>     GPUPlatform to decompile (default: best per shader, D3D11 first)
		  --max-variants <n>    Variants written per pass (default 0: all)
		  --filter <text>       Only shaders whose name contains the text
		  --parallel <n>        Shaders processed in parallel (default: processor count)
		  --compile-flags <hex> D3DCOMPILE flags for the check (default 1000, backwards compatibility)
		  --no-compile          Skip the D3DCompile check
		  --compute             Test compute shaders instead of shaders (kernels compiled as cs_5_0)
		  --reference <path>    With --compute: compare kernels decompiled from other graphics APIs with the
		                        Direct3D kernels of this build of the same project
		  --dump-programs       Write the original and recompiled DXBC of every compiled stage to <folder>/programs
		  --dxc                 Compile stages decompiled from DXIL, and with --reference kernels whose reference
		                        kernel is DXIL, with DXC for the original profile and compare the DXIL
		                        (dxcompiler.dll from ASSETRIPPER_DXC_PATH, a Unity editor or the Windows SDK)
		  --no-shared-layouts   Declare UnityPerMaterial and UnityPerDraw per pass, not with the sub-shader's layout
		  --library-includes    Let passes include Unity's shader libraries; compile them from these folders:
		  --package-cache <dir> A folder with Unity packages, such as a project's Library/PackageCache (repeatable)
		  --cgincludes <dir>    The CGIncludes folder of a Unity editor
		Writes one .shader file per shader to <folder>/shaders, plus report.json and summary.txt.
		""";

	/// <summary>
	/// The entry point.
	/// </summary>
	public static int Main(string[] args)
	{
		if (args.Length > 0 && args[0] == ShaderGraphCommand.Switch)
		{
			return ShaderGraphCommand.Run(args[1..]);
		}
		TesterOptions? options = TesterOptions.Parse(args);
		if (options is null)
		{
			Console.Error.WriteLine(Usage);
			return 1;
		}

		Directory.CreateDirectory(options.Output);
		Logger.Add(new ConsoleLogger(false));
		Logger.Add(new FileLogger(Path.Combine(options.Output, "tester.log")));

		List<ShaderTestResult> results = ShaderTestRunner.Run(options);
		ReportWriter.Write(options, results);
		Console.WriteLine(File.ReadAllText(Path.Combine(options.Output, "summary.txt")));
		if (!options.Compute)
		{
			Console.WriteLine(SrpBatcherReport.Write(options.Output, results));
		}
		return 0;
	}
}
