using AssetRipper.Import.Logging;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// The tool of a Unity editor that collects the <c>[MovedFrom]</c> attributes of a library.
/// </summary>
/// <remarks>
/// Unity runs it on every library while it compiles the scripts, and if it fails once, no script is compiled at all. The compiler cannot
/// notice that. The tool only reads the metadata of the library.
/// </remarks>
/// <param name="host">The program that runs the tool.</param>
/// <param name="arguments">The first arguments of the program, which are the path of the tool.</param>
internal sealed class MovedFromTool(string host, IReadOnlyList<string> arguments)
{
	private const int MaxReasonLength = 300;

	/// <summary>
	/// Where the tool is: from 2021.2 to 2022.3, in 6000.0 and 6000.2, and since 6000.3.
	/// </summary>
	private static readonly string[] ToolPaths =
	[
		"Tools/ScriptUpdater/ApiUpdater.MovedFromExtractor.exe",
		"Tools/Compilation/ApiUpdater/ApiUpdater.MovedFromExtractor.dll",
		"Tools/BuildPipeline/Compilation/ApiUpdater/ApiUpdater.MovedFromExtractor.dll",
	];

	/// <summary>
	/// Where its runtime is: until 6000.2 and since 6000.3. Unity 7 has the tool but not the runtime, and does not run it.
	/// </summary>
	private static readonly string[] HostPaths =
	[
		"Tools/netcorerun/netcorerun",
		"netcorerun/netcorerun",
	];

	/// <summary>
	/// Looks for the tool of an editor.
	/// </summary>
	/// <param name="dataFolder">The folder with the tools of the editor.</param>
	/// <returns>The tool, or null if the editor does not have it. Then Unity does not run it either.</returns>
	public static MovedFromTool? Find(string dataFolder)
	{
		string extension = OperatingSystem.IsWindows() ? ".exe" : "";
		string? tool = ToolPaths.Select(path => Path.Join(dataFolder, path)).FirstOrDefault(File.Exists);
		string? host = HostPaths.Select(path => Path.Join(dataFolder, path + extension)).FirstOrDefault(File.Exists);
		return tool is null || host is null ? null : new MovedFromTool(host, [tool]);
	}

	/// <summary>
	/// Runs the tool on a library.
	/// </summary>
	/// <param name="library">The absolute path of the library.</param>
	/// <param name="output">A file that the tool may write.</param>
	/// <param name="token">Ends the tool.</param>
	/// <returns>Why the tool failed, or null if it accepts the library.</returns>
	/// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
	public string? Check(string library, string output, CancellationToken token)
	{
		ToolResult result;
		try
		{
			result = ToolProcess.Run(host, [.. arguments, output, library], Path.GetDirectoryName(output)!, token);
		}
		finally
		{
			File.Delete(output);
		}
		if (result.ExitCode == 0)
		{
			return null;
		}
		string reason = result.Output.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? $"exit code {result.ExitCode}";
		Logger.Verbose(LogCategory.Export, $"{Path.GetFileName(arguments.LastOrDefault() ?? host)} failed for {library}:\n{result.Output}");
		return reason.Length > MaxReasonLength ? reason[..MaxReasonLength] : reason;
	}
}
