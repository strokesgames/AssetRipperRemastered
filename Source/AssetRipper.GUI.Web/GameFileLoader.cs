using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.NativeDialogs;
using AssetRipper.Primitives;
using AssetRipper.Processing;

namespace AssetRipper.GUI.Web;

public static class GameFileLoader
{
	private static GameData? GameData { get; set; }
	[MemberNotNullWhen(true, nameof(GameData))]
	public static bool IsLoaded => GameData is not null;
	public static GameBundle GameBundle => GameData!.GameBundle;
	public static IAssemblyManager AssemblyManager => GameData!.AssemblyManager;
	/// <summary>
	/// The Unity version of a project exported from the loaded game, or null if no game is loaded.
	/// </summary>
	public static UnityVersion? ProjectVersion => GameData?.ProjectVersion;
	/// <summary>
	/// The loaded game, or null. Whoever needs more than one thing of it takes this once, because another game can be loaded in between.
	/// </summary>
	internal static GameData? Current => GameData;
	public static FullConfiguration Settings { get; } = LoadSettings();
	public static bool Headless { get; set; }

	public static ExportHandler ExportHandler
	{
		private get;
		set
		{
			ArgumentNullException.ThrowIfNull(value);
			value.ThrowIfSettingsDontMatch(Settings);
			field = value;
		}
	} = new(Settings);

	/// <summary>
	/// Is this the premium edition?
	/// </summary>
	/// <remarks>
	/// This is purely for UI functionality and has no direct effect on the presense of features.
	/// </remarks>
	public static bool Premium => ExportHandler.GetType() != typeof(ExportHandler);

	public static void Reset()
	{
		if (GameData is not null)
		{
			GameData = null;
			GC.Collect();
			Logger.Info(LogCategory.General, "Data was reset.");
		}
	}

	public static void LoadAndProcess(IReadOnlyList<string> paths)
	{
		Reset();
		Settings.LogConfigurationValues();
		GameData = ExportHandler.LoadAndProcess(paths, LocalFileSystem.Instance);
		UnityVersionSupport.LogWarning(GameData);
	}

	public static async Task ExportUnityProject(string path)
	{
		if (IsLoaded && IsValidExportDirectory(path))
		{
			if (IsNonEmptyDirectory(path))
			{
				if (!await UserConsentsToDeletion())
				{
					Logger.Info(LogCategory.Export, "User declined to delete existing export directory. Aborting export.");
					return;
				}
			}

			GameData gameData = GameData;
			ExportJobStatus status = await ExportJobRunner.Shared.RunAsync(path, (control, stagingPath) => ExportHandler.Export(gameData, stagingPath, LocalFileSystem.Instance, control));
			await ProjectRepairJob.RunAfterExportAsync(status, gameData, ExportHandler, Settings.ExportSettings, ExportJobRunner.Shared);
		}
	}

	/// <summary>
	/// Repairs the scripts of a project that was exported from the loaded game.
	/// </summary>
	/// <param name="path">The folder of the export.</param>
	/// <param name="useUnity">Whether somebody agreed that Unity opens a copy of the scripts at the end.</param>
	/// <param name="editorPath">The folder of the Unity editor, null to use the one from the settings or an installed one, or an empty text to use an installed one.</param>
	public static async Task RepairProject(string path, bool useUnity, string? editorPath)
	{
		ProjectRepairOptions options = new(path, editorPath ?? Settings.ExportSettings.UnityEditorPath, useUnity);
		await ProjectRepairJob.RunAsync(GameData, ExportHandler, options, ExportJobRunner.Shared);
	}

	public static async Task ExportPrimaryContent(string path)
	{
		if (IsLoaded && IsValidExportDirectory(path))
		{
			if (IsNonEmptyDirectory(path))
			{
				if (!await UserConsentsToDeletion())
				{
					Logger.Info(LogCategory.Export, "User declined to delete existing export directory. Aborting export.");
					return;
				}
			}

			GameData gameData = GameData;
			await ExportJobRunner.Shared.RunAsync(path, (control, stagingPath) => PrimaryContentExportJob.Export(gameData, Settings, stagingPath, LocalFileSystem.Instance, control));
		}
	}

	public static async Task ExportUnityPackage(string path)
	{
		if (IsLoaded)
		{
			await UnityPackageExport.ExportAsync(GameData, ExportHandler, path, Headless);
		}
	}

	private static FullConfiguration LoadSettings()
	{
		FullConfiguration settings = new();
		settings.LoadFromDefaultPath();
		return settings;
	}

	private static bool IsValidExportDirectory(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			Logger.Error(LogCategory.Export, "Export path is empty");
			return false;
		}
		string directoryName = Path.GetFileName(path);
		if (directoryName is "Desktop" or "Documents" or "Downloads")
		{
			Logger.Error(LogCategory.Export, $"Export path '{path}' is a system directory");
			return false;
		}
		return true;
	}

	private static bool IsNonEmptyDirectory(string path)
	{
		return Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
	}

	private static async Task<bool> UserConsentsToDeletion()
	{
		if (Headless)
		{
			return true;
		}
		ConfirmationDialog.Options options = new()
		{
			Message = Localization.ExportDirectoryDeleteUserConfirmation,
			Type = ConfirmationDialog.Type.YesNo,
		};
		bool? result = await ConfirmationDialog.Confirm(options);
		return result ?? false;
	}
}
