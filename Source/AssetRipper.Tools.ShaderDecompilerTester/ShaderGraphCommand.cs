using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure;
using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using System.Globalization;
using System.Text;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// The <c>--shadergraph</c> mode: reconstructs a <c>.shadergraph</c> for every Shader Graph shader of a game and reports how
/// each block was rebuilt.
/// </summary>
internal static class ShaderGraphCommand
{
	/// <summary>
	/// The argument that selects this mode.
	/// </summary>
	public const string Switch = "--shadergraph";

	private const string Usage = """
		Usage: AssetRipper.Tools.ShaderDecompilerTester --shadergraph <game path>... --out <folder> [--filter <text>]
		Writes <folder>/graphs/<shader>.shadergraph and <shader>.report.txt for every Shader Graph shader, plus summary.txt.
		""";

	/// <summary>
	/// The arguments of the mode.
	/// </summary>
	/// <param name="Inputs">The game paths.</param>
	/// <param name="Output">The output folder.</param>
	/// <param name="Filter">Only shaders whose name contains this text are reconstructed, or null for all.</param>
	internal sealed record class Arguments(IReadOnlyList<string> Inputs, string Output, string? Filter);

	/// <summary>
	/// Parses the arguments that follow <see cref="Switch"/>.
	/// </summary>
	/// <remarks>
	/// Like the main mode, an unknown option or an option without its value is an error rather than a game path.
	/// </remarks>
	/// <param name="args">The arguments.</param>
	/// <param name="error">What is wrong with the arguments, or null when they are only incomplete.</param>
	/// <returns>The arguments, or null when they are wrong or incomplete.</returns>
	internal static Arguments? Parse(string[] args, out string? error)
	{
		List<string> inputs = [];
		string? output = null;
		string? filter = null;
		error = null;
		for (int i = 0; i < args.Length; i++)
		{
			string arg = args[i];
			switch (arg)
			{
				case "--out" when i + 1 < args.Length:
					output = args[++i];
					break;
				case "--filter" when i + 1 < args.Length:
					filter = args[++i];
					break;
				case "--out" or "--filter":
					error = $"Option '{arg}' needs a value.";
					return null;
				default:
					if (arg.StartsWith("--", StringComparison.Ordinal))
					{
						error = $"Unknown option '{arg}'.";
						return null;
					}
					inputs.Add(arg);
					break;
			}
		}
		return output is null || inputs.Count == 0 ? null : new Arguments(inputs, output, filter);
	}

	/// <summary>
	/// Runs the mode with the arguments that follow <see cref="Switch"/>.
	/// </summary>
	public static int Run(string[] args)
	{
		Arguments? arguments = Parse(args, out string? error);
		if (arguments is null)
		{
			if (error is not null)
			{
				Console.Error.WriteLine(error);
			}
			Console.Error.WriteLine(Usage);
			return 1;
		}
		IReadOnlyList<string> inputs = arguments.Inputs;
		string output = arguments.Output;
		string? filter = arguments.Filter;

		string graphFolder = Path.Combine(output, "graphs");
		Directory.CreateDirectory(graphFolder);
		Logger.Add(new ConsoleLogger(false));
		Logger.Add(new FileLogger(Path.Combine(output, "shadergraph.log")));
		using GameStructure gameStructure = GameStructure.Load(inputs, LocalFileSystem.Instance, new CoreConfiguration());
		List<IShader> shaders = gameStructure.FileCollection.FetchAssets().OfType<IShader>()
			.Where(ShaderGraphReconstruction.IsShaderGraph)
			.Where(s => filter is null || s.ParsedForm!.Name.String.Contains(filter, StringComparison.OrdinalIgnoreCase))
			.OrderBy(s => s.ParsedForm!.Name.String, StringComparer.Ordinal)
			.ToList();

		StringBuilder summary = new();
		summary.Append($"Shader Graph shaders: {shaders.Count.ToString(CultureInfo.InvariantCulture)}\n");
		Dictionary<ShaderGraphReconstructionStatus, int> statuses = [];
		Dictionary<(string, BlockReconstruction), int> methods = [];
		HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
		foreach (IShader shader in shaders)
		{
			ShaderGraphReconstructionReport result = ShaderGraphReconstruction.Reconstruct(shader);
			statuses[result.Status] = statuses.GetValueOrDefault(result.Status) + 1;
			foreach (ShaderGraphBlockReport block in result.Blocks)
			{
				(string, BlockReconstruction) key = (block.Block.ToString(), block.Method);
				methods[key] = methods.GetValueOrDefault(key) + 1;
			}
			string baseName = ShaderTestRunner.SanitizeFileName(result.ShaderName);
			string fileName = baseName;
			for (int n = 1; !usedNames.Add(fileName); n++)
			{
				fileName = $"{baseName}_{n.ToString(CultureInfo.InvariantCulture)}";
			}
			if (result.HasGraph)
			{
				File.WriteAllText(Path.Combine(graphFolder, $"{fileName}.shadergraph"), result.Text, new UTF8Encoding(false));
			}
			File.WriteAllText(Path.Combine(graphFolder, $"{fileName}.report.txt"), result.ToReport(), new UTF8Encoding(false));
			summary.Append($"  {result.ShaderName}: {result.Status} ({string.Join(", ", result.Blocks.Select(b => $"{b.Block} {b.Method}"))})\n");
		}

		summary.Append("\nStatus:\n");
		foreach ((ShaderGraphReconstructionStatus status, int count) in statuses.OrderBy(p => p.Key))
		{
			summary.Append($"  {status}: {count.ToString(CultureInfo.InvariantCulture)}\n");
		}
		summary.Append("\nBlocks:\n");
		foreach (((string block, BlockReconstruction method), int count) in methods.OrderBy(p => p.Key.Item1, StringComparer.Ordinal).ThenBy(p => p.Key.Item2))
		{
			summary.Append($"  {block} {method}: {count.ToString(CultureInfo.InvariantCulture)}\n");
		}
		File.WriteAllText(Path.Combine(output, "summary.txt"), summary.ToString(), new UTF8Encoding(false));
		Console.WriteLine(summary.ToString());
		return 0;
	}
}
