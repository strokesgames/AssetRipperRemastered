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
	/// Runs the mode with the arguments that follow <see cref="Switch"/>.
	/// </summary>
	public static int Run(string[] args)
	{
		List<string> inputs = [];
		string? output = null;
		string? filter = null;
		for (int i = 0; i < args.Length; i++)
		{
			switch (args[i])
			{
				case "--out" when i + 1 < args.Length:
					output = args[++i];
					break;
				case "--filter" when i + 1 < args.Length:
					filter = args[++i];
					break;
				default:
					inputs.Add(args[i]);
					break;
			}
		}
		if (output is null || inputs.Count == 0)
		{
			Console.Error.WriteLine(Usage);
			return 1;
		}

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
			ShaderGraphReconstructionResult result = ShaderGraphReconstruction.Reconstruct(shader);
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
