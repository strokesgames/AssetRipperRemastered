using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Logging;
using AssetRipper.Processing;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.UnityProjects.UnityPackages;

/// <summary>
/// Exports a loaded game as a single .unitypackage on the local disk.
/// </summary>
/// <remarks>
/// The game is first exported as a normal Unity project into a staging folder beside the package, so the
/// intermediate files stay on the destination drive and never go to the system temp folder.
/// <see cref="UnityPackageWriter"/> then packs its Assets folder into a temporary file beside the package,
/// which replaces the package only once it is complete. The staging folder and the temporary file are
/// deleted afterwards, also when the export fails.
/// </remarks>
public static class UnityPackageExporter
{
	/// <summary>
	/// The file extension of a Unity package.
	/// </summary>
	public const string FileExtension = ".unitypackage";

	/// <summary>
	/// The package name used when the game has no usable product or folder name.
	/// </summary>
	public const string DefaultPackageName = "ExportedProject";

	/// <summary>
	/// The prefix of the staging folder that receives the intermediate Unity project.
	/// </summary>
	public const string StagingFolderPrefix = "AssetRipper_staging_";

	/// <summary>
	/// The project folder inside an export root, as created by <see cref="ExportHandler.Export"/>.
	/// </summary>
	private const string ProjectFolderName = "ExportedProject";
	private const string BuiltInModulePrefix = "com.unity.modules.";
	private const int MaxPackageNameLength = 100;
	/// <summary>
	/// Linux file systems limit a file name to 255 bytes. The package name gets the extension and, while it is written, a 13-character temporary suffix.
	/// </summary>
	private const int MaxPackageNameByteLength = 200;

	/// <summary>
	/// Chooses the package file name for a game: its product name, else the name of its game folder, else <see cref="DefaultPackageName"/>.
	/// </summary>
	/// <param name="gameData">The loaded game.</param>
	/// <returns>A file name ending in <see cref="FileExtension"/>.</returns>
	public static string GetPackageFileName(GameData gameData)
	{
		ArgumentNullException.ThrowIfNull(gameData);
		return GetPackageFileName(GetProductName(gameData) ?? gameData.PlatformStructure?.Name);
	}

	/// <summary>
	/// Turns a name into a package file name that is valid on every platform.
	/// </summary>
	/// <param name="name">The preferred name, which may be null or contain invalid characters.</param>
	/// <returns>A file name ending in <see cref="FileExtension"/>.</returns>
	public static string GetPackageFileName(string? name)
	{
		string sanitized = Shorten(TrimName(FileSystem.FixInvalidFileNameCharacters(name ?? string.Empty)));
		return (sanitized.Length == 0 ? DefaultPackageName : sanitized) + FileExtension;
	}

	/// <summary>
	/// Exports <paramref name="gameData"/> as a Unity project and packs its Assets folder into <paramref name="packagePath"/>.
	/// </summary>
	/// <remarks>
	/// An existing file at <paramref name="packagePath"/> is replaced only after the new package is fully written.
	/// The caller decides beforehand whether replacing it is acceptable.
	/// </remarks>
	/// <param name="exportHandler">The handler that runs the normal Unity project export.</param>
	/// <param name="gameData">The loaded game.</param>
	/// <param name="packagePath">The path of the .unitypackage to write.</param>
	/// <returns>The packaged entries and the skipped paths.</returns>
	public static UnityPackageWriteResult Export(ExportHandler exportHandler, GameData gameData, string packagePath)
	{
		return Export(exportHandler, gameData, packagePath, null);
	}

	/// <inheritdoc cref="Export(ExportHandler, GameData, string)"/>
	/// <param name="exportHandler">The handler that runs the normal Unity project export.</param>
	/// <param name="gameData">The loaded game.</param>
	/// <param name="packagePath">The path of the .unitypackage to write.</param>
	/// <param name="control">
	/// Pauses or cancels the export at safe points, or null. A cancelled export deletes its staging folder and temporary
	/// file and leaves an existing package at <paramref name="packagePath"/> unchanged.
	/// </param>
	/// <exception cref="OperationCanceledException">The export was cancelled through <paramref name="control"/>.</exception>
	public static UnityPackageWriteResult Export(ExportHandler exportHandler, GameData gameData, string packagePath, ExportControl? control)
	{
		ArgumentNullException.ThrowIfNull(exportHandler);
		ArgumentNullException.ThrowIfNull(gameData);
		ArgumentException.ThrowIfNullOrEmpty(packagePath);

		string fullPackagePath = Path.GetFullPath(packagePath);
		string directory = Path.GetDirectoryName(fullPackagePath)
			?? throw new ArgumentException("The package path has no parent folder.", nameof(packagePath));
		string stagingPath;
		string temporaryPath;
		do
		{
			// Both paths are deleted afterwards, so they must not belong to anything that already exists.
			string token = Guid.NewGuid().ToString("N")[..8];
			stagingPath = Path.Join(directory, StagingFolderPrefix + token);
			temporaryPath = $"{fullPackagePath}.{token}.tmp";
		}
		while (Path.Exists(stagingPath) || Path.Exists(temporaryPath));

		Logger.Info(LogCategory.Export, $"Exporting a Unity package to {fullPackagePath}...");
		Directory.CreateDirectory(stagingPath);
		bool createdTemporaryFile = false;
		try
		{
			exportHandler.Export(gameData, stagingPath, LocalFileSystem.Instance, control);

			string projectRootPath = Path.Join(stagingPath, ProjectFolderName);
			control?.SetPhase("Packing the Unity package");
			control?.Checkpoint();
			Logger.Info(LogCategory.Export, "Packing the Assets folder into the Unity package...");
			UnityPackageWriteResult result;
			using (FileStream stream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write))
			{
				createdTemporaryFile = true;
				result = UnityPackageWriter.Write(LocalFileSystem.Instance, projectRootPath, stream, control);
			}
			// A cancel requested while packing is honored before the existing package is replaced.
			control?.Checkpoint();
			// A rename within one folder swaps the finished package in at once, so an existing package is never left half written.
			File.Move(temporaryPath, fullPackagePath, true);

			Logger.Info(LogCategory.Export, $"Finished the Unity package with {result.AssetCount} assets and {result.FolderCount} folders: {fullPackagePath}");
			LogPackagesToInstall(GetPackagesToInstall(LocalFileSystem.Instance, projectRootPath));
			return result;
		}
		finally
		{
			if (createdTemporaryFile)
			{
				DeleteTemporaryFile(temporaryPath);
			}
			DeleteStagingFolder(stagingPath);
		}
	}

	/// <summary>
	/// Lists the packages that the exported project's Packages/manifest.json requires, apart from the built-in modules.
	/// </summary>
	/// <remarks>
	/// A .unitypackage cannot carry the package manifest, so these must be installed in the target project
	/// for references into them to resolve. The built-in modules (<c>com.unity.modules.*</c>) are enabled in new projects by default.
	/// </remarks>
	/// <param name="fileSystem">The file system that holds the exported project.</param>
	/// <param name="projectRootPath">The project folder, which contains the Packages folder.</param>
	/// <returns>Entries of the form <c>name@version</c>, sorted by name. Empty if there is no readable manifest.</returns>
	public static IReadOnlyList<string> GetPackagesToInstall(FileSystem fileSystem, string projectRootPath)
	{
		ArgumentNullException.ThrowIfNull(fileSystem);
		string manifestPath = fileSystem.Path.Join(projectRootPath, "Packages", "manifest.json");
		if (!fileSystem.File.Exists(manifestPath))
		{
			return [];
		}

		PackageManifest? manifest;
		try
		{
			manifest = JsonSerializer.Deserialize(fileSystem.File.ReadAllBytes(manifestPath), PackageManifestSerializerContext.Default.PackageManifest);
		}
		catch (JsonException e)
		{
			Logger.Warning(LogCategory.Export, $"Could not read {manifestPath}: {e.Message}");
			return [];
		}

		if (manifest?.Dependencies is null)
		{
			return [];
		}
		return manifest.Dependencies
			.Where(pair => !pair.Key.StartsWith(BuiltInModulePrefix, StringComparison.Ordinal))
			.OrderBy(pair => pair.Key, StringComparer.Ordinal)
			.Select(pair => $"{pair.Key}@{pair.Value}")
			.ToList();
	}

	private static string? GetProductName(GameData gameData)
	{
		foreach (TypeTreeObject asset in gameData.GameBundle.FetchAssets().OfType<TypeTreeObject>())
		{
			if (asset.IsPlayerSettings && asset.ReleaseFields.TryGetField("productName") is { } field && !string.IsNullOrWhiteSpace(field.AsString))
			{
				return field.AsString;
			}
		}
		return null;
	}

	private static string Shorten(string name)
	{
		int chars = 0;
		int bytes = 0;
		foreach (Rune rune in name.EnumerateRunes())
		{
			chars += rune.Utf16SequenceLength;
			bytes += rune.Utf8SequenceLength;
			if (chars > MaxPackageNameLength || bytes > MaxPackageNameByteLength)
			{
				// Cutting at a rune boundary never splits a surrogate pair.
				return TrimName(name[..(chars - rune.Utf16SequenceLength)]);
			}
		}
		return name;
	}

	private static string TrimName(string name)
	{
		// Windows drops trailing dots and spaces from file names, which would change the name on disk.
		return name.Trim().TrimEnd('.', ' ');
	}

	private static void LogPackagesToInstall(IReadOnlyList<string> packages)
	{
		Logger.Info(LogCategory.Export, "A Unity package holds only the Assets folder. ProjectSettings and Packages/manifest.json are not part of it.");
		if (packages.Count > 0)
		{
			Logger.Info(LogCategory.Export, $"Install these packages in the target project before importing: {string.Join(", ", packages)}");
		}
	}

	private static void DeleteTemporaryFile(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Cleanup must not hide the exception of a failed export.
			Logger.Warning(LogCategory.Export, $"Could not delete the temporary file {path}: {e.Message}");
		}
	}

	private static void DeleteStagingFolder(string path)
	{
		try
		{
			if (Directory.Exists(path))
			{
				Directory.Delete(path, true);
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Cleanup must not hide the exception of a failed export.
			Logger.Warning(LogCategory.Export, $"Could not delete the staging folder {path}: {e.Message}");
		}
	}
}
