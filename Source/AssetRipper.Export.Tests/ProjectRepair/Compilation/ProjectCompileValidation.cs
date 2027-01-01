using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using System.Diagnostics;
using System.Text;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Compiles real projects with the compiler of a real Unity editor.
/// </summary>
internal class ProjectCompileValidation
{
	private const string ProjectVariable = "ASSETRIPPER_REPAIR_PROJECT";
	private const string EditorVariable = "ASSETRIPPER_REPAIR_EDITOR";
	private const string OutputVariable = "ASSETRIPPER_REPAIR_OUTPUT";

	/// <remarks>
	/// The assemblies of the game are those that the export wrote next to the project. A project alone is compiled without them.
	/// </remarks>
	[Test]
	[Explicit]
	public async Task ExportIsCompiledAndAnErrorComesBackWithItsPlace()
	{
		string? export = Environment.GetEnvironmentVariable(ProjectVariable);
		string? output = Environment.GetEnvironmentVariable(OutputVariable);
		Skip.Unless(!string.IsNullOrEmpty(export), $"Needs the folder of an export in {ProjectVariable}, the folder of a Unity editor in {EditorVariable} and an empty folder for the report in {OutputVariable}.");
		Skip.Unless(!string.IsNullOrEmpty(output), $"{OutputVariable} is missing.");
		UnityEditorInstallation editor = OpenEditor();
		string work = Path.Combine(output!, "Work");
		string project = Path.Combine(export!, "ExportedProject");
		ProjectFiles files = new(Directory.Exists(project) ? project : export!, work);
		try
		{
			long start = Stopwatch.GetTimestamp();
			IScriptCompiler compiler = ScriptCompilerFactory.Create(editor, files, Path.Combine(export!, "AuxiliaryFiles", "GameAssemblies"));
			TimeSpan reading = Stopwatch.GetElapsedTime(start);
			IReadOnlyDictionary<string, AssemblyCompilation> results = compiler.Compile(null, null);

			StringBuilder report = new();
			report.Append($"{export} with Unity {editor.Version}: {results.Count} assemblies, {results.Values.Sum(r => r.Errors.Count)} errors, read in {reading.TotalSeconds:F1} s, all in {Stopwatch.GetElapsedTime(start).TotalSeconds:F0} s\n");
			foreach (AssemblyCompilation result in results.Values.OrderBy(result => result.Name, StringComparer.Ordinal))
			{
				report.Append($"{result.Name}: {result.Errors.Count} errors{(result.StandIns.Count > 0 ? $", stand-ins {string.Join(' ', result.StandIns)}" : "")}\n");
				foreach (CompilerMessage error in result.Errors)
				{
					report.Append($"\t{error.File}({error.Line},{error.Column}) {error.Code}: {error.Text}\n");
				}
			}
			foreach (string note in compiler.Project.Notes)
			{
				report.Append($"note: {note}\n");
			}

			// An error in a script that compiles comes back with its place.
			ScriptAssembly assembly = compiler.Project.Assemblies.First(assembly => results[assembly.Name].Errors.Count == 0);
			string script = assembly.Sources[^1];
			string text = files.ReadText(script);
			files.WriteText(script, $"{text}\ninternal static class Canary\n{{\n\tprivate static int Sing() => unknownNote;\n}}\n");
			AssemblyCompilation broken = compiler.Compile([assembly.Name], null)[assembly.Name];
			report.Append($"canary in {script}: {string.Join(", ", broken.Errors)}\n");
			Directory.CreateDirectory(output!);
			await File.WriteAllTextAsync(Path.Combine(output!, "compilation.txt"), report.ToString());

			await Assert.That(broken.Errors).IsEquivalentTo([new CompilerMessage(script, text.Count(c => c == '\n') + 4, 31, "CS0103", "The name 'unknownNote' does not exist in the current context")]);
		}
		finally
		{
			if (Directory.Exists(work))
			{
				Directory.Delete(work, true);
			}
		}
	}

	/// <remarks>
	/// The project has to be one that Unity has opened, with its folder <c>Library</c>.
	/// </remarks>
	[Test]
	[Explicit]
	public async Task ReferencesAreThoseThatUnityUsed()
	{
		string? path = Environment.GetEnvironmentVariable(ProjectVariable);
		Skip.Unless(!string.IsNullOrEmpty(path), $"Needs the folder of a project that Unity has opened in {ProjectVariable} and the folder of the same Unity editor in {EditorVariable}.");
		string work = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"References_{Guid.NewGuid():N}");
		UnityCompilation unity = new(path!);
		// Only a list of the editor has all packages of a project that did not come from an export, so the libraries of packages are left out here.
		string libraries = Path.Combine(path!, "Library");
		try
		{
			ScriptCompiler compiler = new(OpenEditor(), new ProjectFiles(path!, work), Path.Combine(work, "Game"), (_, _) => throw new InvalidOperationException());
			HashSet<string> packages =
			[
				.. ((string[])["ScriptAssemblies", "PackageCache"]).Select(folder => Path.Combine(libraries, folder)).Where(Directory.Exists)
					.SelectMany(folder => Directory.EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories)).Select(file => Path.GetFileNameWithoutExtension(file)),
			];
			packages.ExceptWith(compiler.Project.Assemblies.Select(assembly => assembly.Name));
			packages.UnionWith(compiler.Project.Assemblies.Where(IsForEditor).Select(assembly => assembly.Name));
			ScriptAssembly[] compared = [.. compiler.Project.Assemblies.Where(assembly => unity.FindReferences(assembly.Name) is not null && !IsForEditor(assembly))];
			Directory.CreateDirectory(Path.Combine(work, "Game"));
			foreach (ScriptAssembly assembly in compiler.Project.Assemblies)
			{
				// Without a library that can stand in for the assembly, there would be no reference.
				await File.WriteAllTextAsync(Path.Combine(work, "Game", $"{assembly.Name}.dll"), "");
			}

			string[] differences =
			[
				.. compiler.FindDifferences(unity).Where(difference => compared.Any(assembly => difference.Contains($" gives {assembly.Name} ", StringComparison.Ordinal))
					&& !packages.Any(package => difference.Contains($" the reference {package},", StringComparison.Ordinal))),
			];

			TestContext.Current?.Output.WriteLine($"{compared.Length} assemblies compared: {string.Join(' ', compared.Take(60).Select(assembly => $"{assembly.Name}={unity.FindReferences(assembly.Name)!.Count}"))}");
			await Assert.That(compared.Length).IsGreaterThan(0);
			await Assert.That(string.Join('\n', differences.Take(100))).IsEmpty();
		}
		finally
		{
			if (Directory.Exists(work))
			{
				Directory.Delete(work, true);
			}
		}

		// An export has no scripts for the editor. The corpora have some that come from their own project.
		bool IsForEditor(ScriptAssembly assembly)
		{
			return assembly.DefinitionFile is null ? assembly.Name.Contains("Editor", StringComparison.Ordinal) : File.ReadAllText(Path.Combine(path!, assembly.DefinitionFile)).Contains("\"Editor\"", StringComparison.Ordinal);
		}
	}

	private static UnityEditorInstallation OpenEditor()
	{
		string? path = Environment.GetEnvironmentVariable(EditorVariable);
		Skip.Unless(!string.IsNullOrEmpty(path), $"Needs the folder of a Unity editor in {EditorVariable}.");
		return EditorLayout.Open(path!)?.Installation ?? throw new DirectoryNotFoundException($"{path} is no Unity editor.");
	}
}
