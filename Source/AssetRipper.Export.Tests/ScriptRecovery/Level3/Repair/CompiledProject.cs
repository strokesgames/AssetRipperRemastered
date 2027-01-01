namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// The compiled scripts of an exported project in one folder with everything that they need.
/// </summary>
/// <param name="compiler">The compiler.</param>
/// <param name="assemblies">The scripts, sorted so that each assembly comes after those that it needs.</param>
/// <param name="exported">The folder with the assemblies of the export. Those that have no scripts and are not part of the editor are libraries of
/// the project.</param>
/// <param name="folder">Where to put everything.</param>
internal sealed class CompiledProject(UnityScriptCompiler compiler, IReadOnlyList<ScriptAssembly> assemblies, string exported, string folder)
{
	/// <summary>
	/// The folder with all assemblies.
	/// </summary>
	public string Folder => folder;

	/// <summary>
	/// Compiles what has changed.
	/// </summary>
	/// <param name="log">Gets one line per assembly.</param>
	/// <returns>The errors.</returns>
	public async Task<IReadOnlyList<string>> Compile(Action<string> log)
	{
		Directory.CreateDirectory(folder);
		HashSet<string> names = [.. assemblies.Select(a => a.Name)];
		string[] libraries = [.. Directory.EnumerateFiles(exported, "*.dll").Where(f => !names.Contains(Path.GetFileNameWithoutExtension(f)) && !compiler.IsPartOfEditor(Path.GetFileNameWithoutExtension(f)))];
		foreach (string file in Directory.EnumerateFiles(compiler.ClassLibrary, "*.dll").Concat(compiler.EngineAssemblies).Concat(libraries))
		{
			CopyIfNewer(file);
		}

		List<string> errors = [];
		foreach (ScriptAssembly assembly in assemblies)
		{
			string output = Path.Combine(folder, $"{assembly.Name}.dll");
			string[] needed = [.. assembly.FindNeeded(assemblies).Select(a => Path.Combine(folder, $"{a.Name}.dll"))];
			DateTime newest = Directory.EnumerateFiles(assembly.Folder, "*", SearchOption.AllDirectories).Concat(needed).Where(File.Exists).Max(File.GetLastWriteTimeUtc);
			if (File.Exists(output) && File.GetLastWriteTimeUtc(output) > newest)
			{
				continue;
			}
			File.Delete(output);
			IReadOnlyList<string> found = await compiler.Compile(assembly, libraries.Concat(needed.Where(File.Exists)), folder, output);
			errors.AddRange(found.Select(e => $"{assembly.Name}: {e}"));
			log.Invoke($"{assembly.Name}: {found.Count} errors");
		}
		return errors;
	}

	private void CopyIfNewer(string file)
	{
		string copy = Path.Combine(folder, Path.GetFileName(file));
		if (!File.Exists(copy))
		{
			File.Copy(file, copy);
		}
	}
}
