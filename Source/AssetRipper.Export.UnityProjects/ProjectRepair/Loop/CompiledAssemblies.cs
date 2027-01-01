using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The result of the last compilation of every assembly, and which of them have to be compiled again.
/// </summary>
/// <param name="compiler">The compiler.</param>
internal sealed class CompiledAssemblies(IScriptCompiler compiler)
{
	private readonly Dictionary<string, State> states = new(StringComparer.Ordinal);
	private bool projectChanged;

	/// <summary>
	/// The names of all assemblies.
	/// </summary>
	public IReadOnlyList<string> Names => [.. compiler.Project.Assemblies.Select(assembly => assembly.Name).Order(StringComparer.Ordinal)];

	/// <summary>
	/// Those that do not compile.
	/// </summary>
	public IReadOnlyList<string> Failing => [.. Names.Where(name => GetErrors(name).Count > 0)];

	/// <summary>
	/// The number of all errors.
	/// </summary>
	public int ErrorCount => Names.Sum(name => GetErrors(name).Count);

	/// <summary>
	/// The number of all errors of the first compilation.
	/// </summary>
	public int FirstErrorCount => Names.Sum(GetFirstErrorCount);

	/// <summary>
	/// Whether an assembly changed, or used a stand-in that is not needed any more.
	/// </summary>
	public bool HasWork => projectChanged || Names.Any(NeedsCompilation);

	/// <summary>
	/// The errors of an assembly.
	/// </summary>
	public IReadOnlyList<CompilerMessage> GetErrors(string assembly) => states.TryGetValue(assembly, out State? state) ? state.Errors : [];

	/// <summary>
	/// The number of errors that an assembly had at first.
	/// </summary>
	public int GetFirstErrorCount(string assembly) => states.TryGetValue(assembly, out State? state) ? state.FirstErrorCount ?? 0 : 0;

	/// <summary>
	/// The assemblies with source for which the game's own library was used, because they do not compile yet.
	/// </summary>
	public IReadOnlyList<string> GetStandIns(string assembly) => states.TryGetValue(assembly, out State? state) ? [.. state.StandIns.Intersect(Names, StringComparer.Ordinal)] : [];

	/// <summary>
	/// The library of an assembly that compiles, or null.
	/// </summary>
	public string? GetLibrary(string assembly) => states.TryGetValue(assembly, out State? state) && state.Errors.Count == 0 ? state.Library : null;

	/// <summary>
	/// A number that is another one after each compilation without errors.
	/// </summary>
	public int GetBuild(string assembly) => states.TryGetValue(assembly, out State? state) ? state.Build : 0;

	/// <summary>
	/// Says that a source file of an assembly changed, or its references.
	/// </summary>
	public void MarkChanged(string assembly)
	{
		if (states.TryGetValue(assembly, out State? state))
		{
			state.IsChanged = true;
		}
	}

	/// <summary>
	/// Says that something changed that is no script. The project is read again before the next compilation.
	/// </summary>
	/// <param name="assembly">The assembly that the file belongs to, or null if it belongs to all.</param>
	public void MarkProjectChanged(string? assembly)
	{
		projectChanged = true;
		foreach (string name in assembly is null ? Failing : [assembly])
		{
			MarkChanged(name);
		}
	}

	/// <summary>
	/// Says that all assemblies have to be compiled again, because their libraries are other ones now.
	/// </summary>
	public void MarkAllChanged()
	{
		foreach (State state in states.Values)
		{
			state.IsChanged = true;
		}
	}

	/// <summary>
	/// Marks the assemblies that were compiled with an older version of another one than the last.
	/// </summary>
	/// <remarks>
	/// While there are errors to repair, that is not worth the time. At the end every library has to fit to the others.
	/// </remarks>
	/// <returns>Whether there are any.</returns>
	public bool MarkOutdated()
	{
		HashSet<string> outdated = new(StringComparer.Ordinal);
		bool found = true;
		while (found)
		{
			found = false;
			foreach (ScriptAssembly assembly in compiler.Project.Assemblies)
			{
				if (states.TryGetValue(assembly.Name, out State? state) && !outdated.Contains(assembly.Name)
					&& state.Uses.Any(use => outdated.Contains(use.Key) || GetBuild(use.Key) != use.Value && GetLibrary(use.Key) is not null))
				{
					outdated.Add(assembly.Name);
					found = true;
				}
			}
		}
		foreach (string assembly in outdated)
		{
			MarkChanged(assembly);
		}
		return outdated.Count > 0;
	}

	/// <summary>
	/// Adds errors that only Unity found. They stay until their assembly changes.
	/// </summary>
	/// <returns>Whether there are errors that this compiler did not find by itself.</returns>
	public bool AddErrors(IReadOnlyList<CompilerMessage> errors)
	{
		bool added = false;
		foreach (ScriptAssembly assembly in compiler.Project.Assemblies.Where(assembly => GetErrors(assembly.Name).Count == 0))
		{
			HashSet<string> sources = new(assembly.Sources, StringComparer.Ordinal);
			List<CompilerMessage> found = [.. errors.Where(error => error.File is not null && sources.Contains(error.File)).Distinct()];
			if (found.Count > 0 && states.TryGetValue(assembly.Name, out State? state))
			{
				state.Errors = found;
				added = true;
			}
		}
		return added;
	}

	/// <summary>
	/// Compiles everything that has to be compiled.
	/// </summary>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	public void Compile(ExportControl? control)
	{
		if (projectChanged)
		{
			compiler.ReadProjectAgain();
			projectChanged = false;
		}
		bool isFirst = states.Count == 0;
		HashSet<string> names = [.. Names.Where(NeedsCompilation)];
		if (names.Count == 0)
		{
			return;
		}
		IReadOnlyDictionary<string, AssemblyCompilation> results = compiler.Compile(isFirst ? null : names, control);
		foreach (string name in names)
		{
			if (!results.TryGetValue(name, out AssemblyCompilation? result))
			{
				throw new ProjectRepairException($"The compiler gave no result for {name}.");
			}
			if (!states.TryGetValue(name, out State? state))
			{
				state = new();
				states.Add(name, state);
			}
			state.IsChanged = false;
			state.StandIns = result.StandIns;
			state.Library = result.Library;
			state.Errors = [.. result.Errors.Distinct()];
			if (state.Errors.Count == 0 && state.Library is null)
			{
				// Without this, an assembly that nobody built would count as one without errors.
				state.Errors = [new CompilerMessage(null, 0, 0, "", "The compiler wrote no library and gave no reason.")];
			}
			if (state.Errors.Count == 0)
			{
				state.Build++;
			}
			state.FirstErrorCount ??= state.Errors.Count;
		}
		// The others were compiled in the same run, so the numbers are only right now.
		foreach (ScriptAssembly assembly in compiler.Project.Assemblies.Where(assembly => names.Contains(assembly.Name)))
		{
			State state = states[assembly.Name];
			state.Uses = assembly.References.Distinct(StringComparer.Ordinal).ToDictionary(name => name, name => state.StandIns.Contains(name) ? 0 : GetBuild(name), StringComparer.Ordinal);
		}
	}

	private bool NeedsCompilation(string assembly)
	{
		return !states.TryGetValue(assembly, out State? state) || state.IsChanged || state.StandIns.Any(name => GetLibrary(name) is not null);
	}

	private sealed class State
	{
		public bool IsChanged { get; set; }
		public string? Library { get; set; }
		public int Build { get; set; }
		public int? FirstErrorCount { get; set; }
		public IReadOnlyList<CompilerMessage> Errors { get; set; } = [];
		public IReadOnlyList<string> StandIns { get; set; } = [];

		/// <summary>
		/// The number of the build of every assembly that this one was compiled with, or 0 for a stand-in.
		/// </summary>
		public IReadOnlyDictionary<string, int> Uses { get; set; } = new Dictionary<string, int>();
	}
}
