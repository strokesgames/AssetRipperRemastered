using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.PathIdMapping;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure;
using AssetRipper.Processing;
using AssetRipper.Processing.AnimatorControllers;
using AssetRipper.Processing.Assemblies;
using AssetRipper.Processing.AudioMixers;
using AssetRipper.Processing.Editor;
using AssetRipper.Processing.Prefabs;
using AssetRipper.Processing.Scenes;
using AssetRipper.Processing.ScriptableObject;
using AssetRipper.Processing.StaticMeshes;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.Processing.Textures;
using AssetRipper.Export.UnityProjects.Shaders.Decompilation;
using AssetRipper.Export.UnityProjects.XrSettings;

namespace AssetRipper.Export.UnityProjects;

public class ExportHandler
{
	static ExportHandler()
	{
		// Level 3 method recovery for IL2CPP games. A host that installs its own recovery format keeps it.
		IL2CppManager.RecoveryOutputFormat ??= () => new Level3OutputFormat();
	}

	protected FullConfiguration Settings { get; }

	public ExportHandler(FullConfiguration settings)
	{
		Settings = settings;
	}

	public GameData Load(IReadOnlyList<string> paths, FileSystem fileSystem)
	{
		if (paths.Count == 1)
		{
			Logger.Info(LogCategory.Import, $"Attempting to read files from {paths[0]}");
		}
		else
		{
			Logger.Info(LogCategory.Import, $"Attempting to read files from {paths.Count} paths...");
		}

		GameStructure gameStructure = GameStructure.Load(paths, fileSystem, Settings);
		GameData gameData = GameData.FromGameStructure(gameStructure);
		Logger.Info(LogCategory.Import, "Finished reading files");
		return gameData;
	}

	public void Process(GameData gameData)
	{
		Logger.Info(LogCategory.Processing, "Processing loaded assets...");
		foreach (IAssetProcessor processor in GetProcessors())
		{
			ContainedProcessor.Run(processor, gameData);
		}
		Logger.Info(LogCategory.Processing, "Finished processing assets");
	}

	protected virtual IEnumerable<IAssetProcessor> GetProcessors()
	{
		// Assembly processors
		yield return new AttributePolyfillGenerator();
		yield return new MonoExplicitPropertyRepairProcessor();
		foreach (IAssetProcessor processor in SourceFixProcessors.BeforeObfuscationRepair(Settings))
		{
			yield return processor;
		}
		yield return new ObfuscationRepairProcessor();
		yield return new ForwardingAssemblyGenerator();
		if (Settings.ImportSettings.ScriptContentLevel == ScriptContentLevel.Level1)
		{
			yield return new MethodStubbingProcessor();
		}
		if (Settings.ImportSettings.ScriptContentLevel == ScriptContentLevel.Level3)
		{
			yield return new IndexerRecoveryProcessor();
			yield return new Level3Processor(Settings);
		}
		if (Settings.ExportSettings.JustMakeItCompile)
		{
			// After any method recovery, so shells keep everything that was recovered about the types.
			yield return new JustMakeItCompileProcessor(Settings);
		}
		yield return new NullRefReturnProcessor(Settings.ImportSettings.ScriptContentLevel);
		yield return new UnmanagedConstraintRecoveryProcessor();
		foreach (IAssetProcessor processor in SourceFixProcessors.AfterRecovery(Settings))
		{
			yield return processor;
		}
		foreach (IAssetProcessor processor in LibraryFixProcessors.AfterRecovery(Settings))
		{
			yield return processor;
		}
		if (Settings.ProcessingSettings.RemoveNullableAttributes)
		{
			yield return new NullableRemovalProcessor();
		}
		if (Settings.ProcessingSettings.PublicizeAssemblies)
		{
			yield return new SafeAssemblyPublicizingProcessor();
		}
		yield return new RemoveAssemblyKeyFileAttributeProcessor();
		yield return new InternalsVisibileToPublicKeyRemover();
		yield return new IncompleteMonoScriptInfoRemovalProcessor();

		// Asset processors
		yield return new HierarchyRepairProcessor();
		yield return new SceneDefinitionProcessor();
		yield return new OriginalPathProcessor(Settings.ProcessingSettings.BundledAssetsExportMode);
		yield return new MainAssetProcessor();
		yield return new AnimatorControllerProcessor();
		yield return new AudioMixerProcessor();
		yield return new EditorFormatProcessor(Settings.ProcessingSettings.BundledAssetsExportMode);
		if (Settings.ProcessingSettings.EnableStaticMeshSeparation)
		{
			yield return new StaticMeshSeparationProcessor();
		}
		yield return new LightingDataProcessor();//Needs to be after static mesh separation
		yield return new PrefabProcessor();
		yield return new PackedSpriteProcessor();
		yield return new SharedSpriteProcessor(Settings.ExportSettings.SpriteExportMode is not SpriteExportMode.Yaml);
		yield return new SpriteProcessor();
		yield return new ScriptableObjectProcessor();
	}

	public void Export(GameData gameData, string outputPath, FileSystem fileSystem)
	{
		Export(gameData, outputPath, fileSystem, null);
	}

	/// <summary>
	/// Exports a Unity project that <paramref name="control"/> can pause, resume or cancel.
	/// </summary>
	/// <param name="control">
	/// Checked after preparation, after every export collection and before every post-exporter.
	/// When null, the export runs exactly like <see cref="Export(GameData, string, FileSystem)"/>.
	/// </param>
	/// <exception cref="OperationCanceledException">The export was cancelled through <paramref name="control"/>.</exception>
	public void Export(GameData gameData, string outputPath, FileSystem fileSystem, ExportControl? control)
	{
		Logger.Info(LogCategory.Export, "Starting export");
		Logger.Info(LogCategory.Export, $"Attempting to export assets to {outputPath}...");
		Logger.Info(LogCategory.Export, $"Game files have these Unity versions: {GetListOfVersions(gameData.GameBundle)}");
		Logger.Info(LogCategory.Export, $"Exporting to Unity version {gameData.ProjectVersion}");

		SkipReport skipped = SkipReport.StartExport(gameData.GameBundle);
		control?.Skipped = skipped;
		Settings.ExportRootPath = outputPath;
		Settings.SetProjectSettings(gameData.ProjectVersion);

		ProjectExporter projectExporter = new(Settings, gameData.AssemblyManager);
		ProjectExportControl.Attach(projectExporter, control);
		ShaderRecoveryExport.Attach(projectExporter, gameData, Settings);
		ScriptExporter? recoveryScriptExporter = null;
		if (ScriptRecoveryReportPostExporter.IsNeeded(Settings))
		{
			// Package restoration redirects MonoScript pointers, and shells change how scripts are decompiled.
			ExportSteps.PrepareScriptRecovery(gameData, () =>
			{
				recoveryScriptExporter = CreateScriptExporter(gameData, Settings);
				projectExporter.OverrideExporter<IMonoScript>(recoveryScriptExporter);
				XrSettingsExport.Attach(projectExporter, gameData, ScriptRecoveryContext.Get(gameData, Settings).EnsurePackagePlan(Settings));
			});
		}
		BeforeExport(projectExporter);
		projectExporter.DoFinalOverrides(Settings);
		projectExporter.Export(gameData.GameBundle, Settings, fileSystem);
		if (recoveryScriptExporter is not null)
		{
			// The context lives as long as the loaded game, which can be exported more than once.
			List<string> errors = ScriptRecoveryContext.Get(gameData, Settings).DecompilerErrors;
			errors.Clear();
			errors.AddRange(recoveryScriptExporter.Decompiler.Errors);
		}

		Logger.Info(LogCategory.Export, "Finished exporting assets");

		foreach (IPostExporter postExporter in GetPostExporters())
		{
			ProjectExportControl.BeforePostExporter(control, postExporter);
			ExportSteps.Run(postExporter, gameData, Settings, fileSystem);
		}
		Logger.Info(LogCategory.Export, "Finished post-export");
		UnreadableScriptFields.AddTo(skipped, gameData.GameBundle);
		skipped.LogCount("left out or changed while exporting the game");

		static string GetListOfVersions(GameBundle gameBundle)
		{
			return string.Join(' ', gameBundle
				.FetchAssetCollections()
				.Select(c => c.Version)
				.Distinct()
				.Select(v => v.ToString()));
		}
	}

	/// <summary>
	/// Creates the exporter that a project export uses for the scripts of a game.
	/// </summary>
	internal static ScriptExporter CreateScriptExporter(GameData gameData, FullConfiguration settings)
	{
		if (!ScriptRecoveryReportPostExporter.IsNeeded(settings))
		{
			return new ScriptExporter(gameData.AssemblyManager, settings);
		}
		ScriptRecoveryContext recovery = ScriptRecoveryContext.Get(gameData, settings);
		HashSet<string>? shelled = recovery.ShellReport?.Assemblies.Where(a => a.Shelled).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
		HashSet<string>? compiled = recovery.ShellReport?.Assemblies.Where(a => a.KeptCompiled).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
		return new ScriptExporter(gameData.AssemblyManager, settings, recovery.EnsurePackagePlan(settings), shelled, compiled);
	}

	/// <summary>
	/// Repairs the scripts of a project that was exported from this game with the same settings.
	/// </summary>
	/// <param name="gameData">The game, processed by this handler.</param>
	/// <param name="options">The project and the editor.</param>
	/// <param name="control">Pauses and cancels the repair and gets its progress, or null.</param>
	/// <returns>What was done. A failure of the repair is a result too and not an exception.</returns>
	/// <exception cref="OperationCanceledException">The repair was cancelled through <paramref name="control"/>.</exception>
	public ProjectRepairResult RepairProject(GameData gameData, ProjectRepairOptions options, ExportControl? control = null)
	{
		// The language version of the scripts depends on the version of the project, which only an export sets.
		Settings.SetProjectSettings(gameData.ProjectVersion);
		return new ProjectRepairer(gameData, Settings).Repair(options, control);
	}

	protected virtual void BeforeExport(ProjectExporter projectExporter)
	{
		// Needed for the premium edition
	}

	protected virtual IEnumerable<IPostExporter> GetPostExporters()
	{
		yield return new ProjectVersionPostExporter();
		yield return new PackageManifestPostExporter();
		yield return new StreamingAssetsPostExporter();
		yield return new DllPostExporter();
		yield return new PathIdMapExporter();
		yield return new ScriptRecoveryReportPostExporter();
		yield return new ShaderRecoveryReportPostExporter();
	}

	public GameData LoadAndProcess(IReadOnlyList<string> paths, FileSystem fileSystem)
	{
		GameData gameData = Load(paths, fileSystem);
		if (gameData.GameBundle.HasAnyAssetCollections())
		{
			Process(gameData);
		}
		SkipReport.ForLoading(gameData.GameBundle).LogCount("left out or repaired while loading the game");
		return gameData;
	}

	public void LoadProcessAndExport(IReadOnlyList<string> inputPaths, string outputPath, FileSystem fileSystem)
	{
		GameData gameData = LoadAndProcess(inputPaths, fileSystem);
		Export(gameData, outputPath, fileSystem);
	}

	public void ThrowIfSettingsDontMatch(FullConfiguration settings)
	{
		if (Settings != settings)
		{
			throw new ArgumentException("Settings don't match");
		}
	}
}
