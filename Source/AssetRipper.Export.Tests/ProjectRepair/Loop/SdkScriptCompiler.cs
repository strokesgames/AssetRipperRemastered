using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Compiles the scripts of a small project with the compiler of the .NET SDK that runs the tests, so no Unity editor is needed.
/// </summary>
internal sealed partial class SdkScriptCompiler : IScriptCompiler
{
	private readonly ProjectFiles files;
	private readonly IReadOnlyList<string> references;
	private readonly string languageVersion;

	/// <param name="files">The project.</param>
	/// <param name="references">The libraries that all scripts can use.</param>
	/// <param name="languageVersion">The version of C#.</param>
	public SdkScriptCompiler(ProjectFiles files, IReadOnlyList<string> references, string languageVersion)
	{
		this.files = files;
		this.references = references;
		this.languageVersion = languageVersion;
		string[] sources = [.. Directory.EnumerateFiles(Path.Combine(files.ProjectPath, "Assets"), "*.cs", SearchOption.AllDirectories).Select(file => files.GetRelativePath(file)!)];
		Project = new ScriptProject("2022.3.62f3", [new ScriptAssembly("Assembly-CSharp", null, sources, [], [], true)], [], new HashSet<string>(), false, []);
	}

	public ScriptProject Project { get; }

	public void ReadProjectAgain()
	{
	}

	public void UseUnityResults(string shadowProject)
	{
	}

	public IReadOnlyDictionary<string, AssemblyCompilation> Compile(IReadOnlyCollection<string>? assemblies, ExportControl? control)
	{
		ScriptAssembly assembly = Project.Assemblies.Single();
		string folder = Path.Combine(files.WorkPath, "built");
		Directory.CreateDirectory(folder);
		string library = Path.Combine(folder, $"{assembly.Name}.dll");
		string arguments = Path.Combine(folder, $"{assembly.Name}.rsp");
		File.WriteAllLines(arguments,
		[
			"-target:library", "-nostdlib+", "-unsafe+", "-optimize+", $"-langversion:{languageVersion}", "-warn:0", "-nologo", "-utf8output", "-preferreduilang:en-US",
			$"-out:\"{library}\"",
			.. references.Select(reference => $"-reference:\"{reference}\""),
			.. assembly.Sources.Select(source => $"\"{files.GetPhysicalPath(source)}\""),
		]);

		string root = new DirectoryInfo(Path.GetDirectoryName(typeof(object).Assembly.Location)!).Parent!.Parent!.Parent!.FullName;
		string compiler = Directory.EnumerateFiles(Path.Combine(root, "sdk"), "csc.dll", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Last();
		ToolResult result = ToolProcess.Run(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"), ["exec", compiler, "-noconfig", $"@{arguments}"], folder, control?.CancellationToken ?? CancellationToken.None);
		List<CompilerMessage> errors = [.. ErrorPattern.Matches(result.Output).Select(match => new CompilerMessage(
			files.GetRelativePath(match.Groups[1].Value),
			int.Parse(match.Groups[2].Value),
			int.Parse(match.Groups[3].Value),
			match.Groups[4].Value,
			match.Groups[5].Value.Trim()))];
		if (errors.Count == 0 && result.ExitCode != 0)
		{
			throw new InvalidOperationException(result.Output);
		}
		Dictionary<string, AssemblyCompilation> results = new(StringComparer.Ordinal);
		results.Add(assembly.Name, new AssemblyCompilation(assembly.Name, errors.Count == 0 ? library : null, errors, []));
		return results;
	}

	[GeneratedRegex(@"^(.+)\((\d+),(\d+)\): error (CS\d+): (.*)$", RegexOptions.Multiline)]
	private static partial Regex ErrorPattern { get; }
}
