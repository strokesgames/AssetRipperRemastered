using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Reports;
using AssetRipper.Export.UnityProjects.ProjectRepair.Saving;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Processing;
using System.Diagnostics;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// One repair of one project, from the first compilation to the report.
/// </summary>
/// <remarks>
/// Until <see cref="ProjectWriter.Save"/> everything is written below <c>AuxiliaryFiles/ProjectRepair</c>. Disposing it deletes the folders that
/// only the repair itself needs, also after a cancel or a failure.
/// </remarks>
internal sealed class RepairRun : IDisposable
{
	/// <summary>
	/// The folder of an export that has the Unity project.
	/// </summary>
	public const string ProjectFolder = "ExportedProject";

	/// <summary>
	/// The name of the file that is open as long as a repair runs.
	/// </summary>
	public const string GateFile = "Running.lock";

	/// <summary>
	/// How often Unity is started at most.
	/// </summary>
	private const int MaxUnityStarts = 3;

	/// <summary>
	/// How often the loop may start again because a method did something else. Every time something is barred for good, so this is only for a mistake in the program.
	/// </summary>
	private const int MaxReviews = 300;

	private readonly GameData gameData;
	private readonly FullConfiguration settings;
	private readonly ProjectRepairParts parts;
	private readonly ProjectRepairOptions options;
	private readonly UnityEditorInstallation editor;
	private readonly ExportControl? control;
	private readonly string repairFolder;
	private readonly string gameFolder;
	private readonly HashSet<string> temporaryFolders;
	private readonly FileStream gate;
	private IReadOnlyList<string> libraryNotes = [];

	/// <param name="gameData">The loaded game.</param>
	/// <param name="settings">The settings of the export.</param>
	/// <param name="parts">The compiler, the repairs and the checks.</param>
	/// <param name="options">The project.</param>
	/// <param name="editor">The editor whose compiler is used.</param>
	/// <param name="control">Pauses and cancels the repair and gets its progress, or null.</param>
	/// <exception cref="ProjectRepairException">Another program repairs the same project.</exception>
	public RepairRun(GameData gameData, FullConfiguration settings, ProjectRepairParts parts, ProjectRepairOptions options, UnityEditorInstallation editor, ExportControl? control)
	{
		this.gameData = gameData;
		this.settings = settings;
		this.parts = parts;
		this.options = options;
		this.editor = editor;
		this.control = control;
		repairFolder = Path.GetFullPath(Path.Join(options.ExportPath, "AuxiliaryFiles", "ProjectRepair"));
		gameFolder = Path.Join(repairFolder, "Game");
		temporaryFolders = [Path.Join(repairFolder, "Work"), gameFolder, Path.Join(repairFolder, "Unity")];
		// The files of two repairs would get mixed up, so this comes before anything is deleted.
		gate = OpenGate(repairFolder);
		// They are still there if the program was ended in the middle of the last repair.
		DeleteTemporaryFolders();
	}

	/// <summary>
	/// Repairs the project, saves it and writes the report.
	/// </summary>
	/// <param name="isOtherVersion">Whether the editor has another version than the project.</param>
	/// <param name="start">The timestamp of the start.</param>
	/// <exception cref="OperationCanceledException">The repair was cancelled. The project is as before.</exception>
	/// <exception cref="ProjectRepairException">The project cannot be repaired. It is as before.</exception>
	public ProjectRepairResult Repair(bool isOtherVersion, long start)
	{
		control?.SetPhase("Preparing the repair");
		ProjectFiles files = new(Path.Join(options.ExportPath, ProjectFolder), Path.Join(repairFolder, "Work"));
		ProjectWriter writer = new(files, repairFolder);
		GameLibraries.Write(gameData.AssemblyManager, gameFolder, control);
		writer.StartFromExport();

		IScriptCompiler compiler = parts.CreateCompiler.Invoke(editor, files, gameFolder);
		if (compiler.Project.Assemblies.Count == 0)
		{
			throw new ProjectRepairException("The project has no scripts, so there is nothing to repair. With the script export mode Hybrid or Decompiled, it would have some.");
		}

		using GameLibraries libraries = new(gameFolder);
		using EditorTypes editorTypes = new(new EditorReferences(editor));
		StubTokens stubs = new(gameData.AssemblyManager, libraries, StubTokens.CreateRule(gameData.AssemblyManager, settings));
		ScriptSources sources = new(CreateOpener(), files);
		RepairContext context = new(compiler, files, libraries, stubs, new SavedMembers(gameData), editorTypes);
		RepairLoop loop = new(compiler, parts.Repairs, context, sources, files);
		LogicReview review = new(CreateLogicCheck(compiler, files), loop, compiler, sources, stubs, libraries);
		RepairUnity unity = RunLoop(loop, review, compiler, files);

		control?.SetPhase("Saving the repaired scripts");
		// This is the last moment to cancel. After it the project changes, and that takes only a moment.
		control?.Checkpoint();
		writer.Save();

		PathCleaner paths = PathCleaner.Create(options.ExportPath, editor.Folder);
		RepairResults results = new(loop, review, stubs, paths);
		ProjectRepairResult result = new(
			ProjectRepairResult.CurrentFormat,
			GetOutcome(loop, unity),
			"",
			gameData.ProjectVersion.ToString(),
			editor.Version,
			isOtherVersion,
			loop.Rounds,
			(int)Stopwatch.GetElapsedTime(start).TotalSeconds,
			loop.Assemblies.FirstErrorCount,
			loop.Assemblies.ErrorCount,
			results.GetAssemblies(),
			results.CountMethods(),
			results.GetChanges(),
			results.GetErrors(),
			unity with { Message = unity.Message is null ? null : paths.Clean(unity.Message), Refusals = [.. unity.Refusals.Select(paths.Clean)] },
			[.. GetNotes(loop, results, compiler.Project).Concat(libraryNotes).Select(paths.Clean)],
			results.GetDifferent(),
			results.GetUndecided());
		result = result with { Message = RepairMessage.Create(result, !review.HasFailed) };
		RepairReportWriter.Write(result, repairFolder);
		return result;
	}

	/// <summary>
	/// Deletes the folders that only the repair itself needs.
	/// </summary>
	public void Dispose()
	{
		DeleteTemporaryFolders();
		gate.Dispose();
	}

	/// <summary>
	/// Opens a file that only one program can have open. The system closes and deletes it when the program ends, also after a crash.
	/// </summary>
	private static FileStream OpenGate(string repairFolder)
	{
		try
		{
			Directory.CreateDirectory(repairFolder);
			return new FileStream(Path.Join(repairFolder, GateFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			throw new ProjectRepairException($"Another program repairs this project right now, or the folder of the export cannot be written. Nothing was changed: {exception.Message}", exception);
		}
	}

	/// <summary>
	/// Repairs and compares, and asks Unity if that is allowed.
	/// </summary>
	private RepairUnity RunLoop(RepairLoop loop, LogicReview review, IScriptCompiler compiler, ProjectFiles files)
	{
		IUnityProof? proof = CreateUnityProof(compiler, files);
		control?.SetPhase("Checking the libraries");
		RepairUnity unity = RepairUnity.NotAsked with { Refusals = CheckLibraries(proof) };
		int reviews = 0;
		for (int starts = 0; ; starts++)
		{
			do
			{
				if (++reviews > MaxReviews)
				{
					throw new ProjectRepairException("The repair did not come to an end, so the project is as before.");
				}
				loop.Run(control);
			}
			while (review.Review(control));

			// Only Unity can fetch the packages, so it is also asked when nothing but them is missing.
			bool canAsk = loop.Assemblies.ErrorCount == 0 || loop.WaitingForPackages > 0 && !loop.HasRealPackages;
			if (!options.UseUnity || unity.Refusals.Count > 0 || !canAsk || starts == MaxUnityStarts)
			{
				return unity;
			}
			if (proof is null)
			{
				return new RepairUnity(UnityProofState.CouldNotCheck, "Unity could not be started.", []);
			}

			control?.SetPhase("Unity opens a copy of the scripts");
			control?.Checkpoint();
			UnityProofResult answer = proof.Run(compiler.Project, control);
			if (answer.ShadowProject is not null)
			{
				temporaryFolders.Add(answer.ShadowProject);
			}
			unity = new RepairUnity(answer.State, answer.Message, answer.Refusals);
			if (answer.State is not UnityProofState.Refused || answer.Errors.Count == 0)
			{
				return unity;
			}
			if (answer.ShadowProject is not null)
			{
				compiler.UseUnityResults(answer.ShadowProject);
				loop.UseRealPackages();
			}
			loop.Assemblies.MarkAllChanged();
			loop.Assemblies.Compile(control);
			if (!loop.Assemblies.AddErrors(answer.Errors) && loop.Assemblies.ErrorCount == 0)
			{
				// They are not in a script of the project, so there is nothing to repair.
				return unity with { Refusals = [.. answer.Refusals, .. answer.Errors.Select(error => $"{error.File}({error.Line},{error.Column}): {error.Code}: {error.Text}")] };
			}
		}
	}

	private static ProjectRepairOutcome GetOutcome(RepairLoop loop, RepairUnity unity)
	{
		if (loop.Assemblies.ErrorCount > 0)
		{
			return ProjectRepairOutcome.ErrorsLeft;
		}
		if (unity.Refusals.Count > 0 || unity.State is UnityProofState.Refused)
		{
			return ProjectRepairOutcome.RefusedByUnity;
		}
		return unity.State is UnityProofState.Accepted ? ProjectRepairOutcome.CompilesInUnity : ProjectRepairOutcome.Compiles;
	}

	private IEnumerable<string> GetNotes(RepairLoop loop, RepairResults results, ScriptProject project)
	{
		string version = gameData.ProjectVersion.ToString();
		if (version != editor.Version && (loop.Assemblies.ErrorCount > 0 || loop.Changes.Any(change => change.TakesAway)))
		{
			yield return $"The game was made with Unity {version} and its scripts were compiled with Unity {editor.Version}. The packages of a game can use members of the engine that are not the same in another version, so what is lost or left can come from that.";
		}
		if (loop.ForeignFiles.Count > 0)
		{
			yield return $"{RepairMessage.Count(loop.ForeignFiles.Count, "file with errors is", "files with errors are")} not what the export writes, because somebody changed them or they belong to no type of the game, and were left alone: {RepairMessage.List(loop.ForeignFiles)}";
		}
		if (loop.WaitingForPackages > 0)
		{
			yield return $"{RepairMessage.Count(loop.WaitingForPackages, "error has", "errors have")} to do with packages that only Unity can fetch ({RepairMessage.List(project.Packages)}). Nothing was taken away because of them. Let Unity open the scripts to repair them.";
		}
		foreach (string note in project.Notes)
		{
			yield return note;
		}
		IReadOnlyList<ComparedMethod> different = results.GetDifferent();
		if (different.Count > 0)
		{
			string[] declarations = [.. loop.Changes.Where(change => change.Level is RepairLevel.Declaration).Select(change => change.Target).Distinct(StringComparer.Ordinal)];
			yield return (different.Count == 1 ? "1 method looks different from the one in the game. The repair did not change it: the export wrote it like that, or the comparison did not understand it" : $"{different.Count} methods look different from the ones in the game. The repair did not change them: the export wrote them like that, or the comparison did not understand them")
				+ $": {RepairMessage.List([.. different.Select(method => method.Method)])}"
				+ (declarations.Length == 0 ? "" : $". The repair also changed declarations that other code can use, in {RepairMessage.List(declarations)}");
		}
		IReadOnlyList<string> onlyCompiled = results.GetOnlyCompiled();
		if (onlyCompiled.Count > 0)
		{
			yield return $"{RepairMessage.Count(onlyCompiled.Count, "repaired method compiles", "repaired methods compile")}, but nobody could show that the code still does the same: {RepairMessage.List(onlyCompiled)}";
		}
	}

	/// <summary>
	/// The decompiler of the export with the same settings.
	/// </summary>
	private Func<string, string, string, OpenedScript?> CreateOpener()
	{
		ScriptDecompiler decompiler = ExportHandler.CreateScriptExporter(gameData, settings).Decompiler;
		Dictionary<string, AssemblyDefinition> assemblies = new(StringComparer.Ordinal);
		foreach (AssemblyDefinition assembly in gameData.AssemblyManager.GetAssemblies())
		{
			assemblies.TryAdd(assembly.Name?.ToString() ?? "", assembly);
		}
		return (assembly, file, path) => assemblies.TryGetValue(assembly, out AssemblyDefinition? definition) ? decompiler.OpenFile(definition, file, path) : null;
	}

	private ILogicCheck? CreateLogicCheck(IScriptCompiler compiler, ProjectFiles files)
	{
		try
		{
			return parts.CreateLogicCheck.Invoke(editor, compiler.Project, files, gameFolder);
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			Logger.Error(LogCategory.Export, "The repaired methods cannot be compared with the ones before the repair.", exception);
			return null;
		}
	}

	private IUnityProof? CreateUnityProof(IScriptCompiler compiler, ProjectFiles files)
	{
		try
		{
			return parts.CreateUnityProof.Invoke(editor, files, compiler.Project);
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			Logger.Error(LogCategory.Export, "It cannot be checked if Unity accepts the project.", exception);
			return null;
		}
	}

	private IReadOnlyList<string> CheckLibraries(IUnityProof? proof)
	{
		try
		{
			IReadOnlyList<string> refusals = proof?.CheckLibraries(control) ?? [];
			libraryNotes = proof?.LibraryNotes ?? [];
			return refusals;
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			Logger.Error(LogCategory.Export, "The libraries of the project could not be checked.", exception);
			return [];
		}
	}

	private void DeleteTemporaryFolders()
	{
		foreach (string folder in temporaryFolders)
		{
			try
			{
				if (Directory.Exists(folder))
				{
					// A read-only file would stay, and the next repair could not write there.
					EnumerationOptions files = new();
					files.RecurseSubdirectories = true;
					// What a link leads to belongs to somebody else.
					files.AttributesToSkip = FileAttributes.ReparsePoint;
					foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*", files).Where(file => file.IsReadOnly))
					{
						file.IsReadOnly = false;
					}
					Directory.Delete(folder, true);
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				Logger.Warning(LogCategory.Export, $"{folder} could not be deleted: {exception.Message}");
			}
		}
	}
}
