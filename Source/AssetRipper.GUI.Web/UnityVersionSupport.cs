using AssetRipper.Import.Logging;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using System.Globalization;

namespace AssetRipper.GUI.Web;

/// <summary>
/// Warns when the loaded game was made with a Unity version that AssetRipper does not fully support yet.
/// </summary>
/// <remarks>
/// AssetRipper reads engine assets with class layouts generated from Unity's type information, which currently ends at
/// <see cref="NewestFullySupported"/>. Newer games use the newest known layouts, so assets whose layout changed are missing or wrong.
/// Unity 7 gets its own warning because its support is experimental: the new file formats and CoreCLR scripts are read,
/// but some engine classes (shaders, compute shaders, animation clips) changed layout.
/// </remarks>
public static class UnityVersionSupport
{
	/// <summary>
	/// The newest Unity version (major and minor) that the class layouts cover. Update it when the type information is regenerated.
	/// </summary>
	public static UnityVersion NewestFullySupported { get; } = new(6000, 7);

	private const ushort FirstUnity7Major = 7000;

	/// <summary>
	/// Decides which warning, if any, applies to games made with <paramref name="versions"/>.
	/// </summary>
	/// <param name="versions">The Unity versions of the loaded files.</param>
	/// <returns>The warning for the newest of them, or null if every version is fully supported.</returns>
	public static UnityVersionWarning? Evaluate(IEnumerable<UnityVersion> versions)
	{
		ArgumentNullException.ThrowIfNull(versions);
		UnityVersion? newest = null;
		foreach (UnityVersion version in versions)
		{
			if (newest is null || version.CompareTo(newest.Value) > 0)
			{
				newest = version;
			}
		}
		if (newest is not { } found)
		{
			return null;
		}
		if (found.Major >= FirstUnity7Major)
		{
			return new UnityVersionWarning(UnityVersionWarningKind.Unity7Experimental, found);
		}
		if (found.Major > NewestFullySupported.Major || found.Major == NewestFullySupported.Major && found.Minor > NewestFullySupported.Minor)
		{
			return new UnityVersionWarning(UnityVersionWarningKind.NewerThanTypeInformation, found);
		}
		return null;
	}

	/// <summary>
	/// The warning for the loaded game, or null if there is no game or nothing to warn about.
	/// </summary>
	public static UnityVersionWarning? Current => GameFileLoader.IsLoaded ? Evaluate(GetVersions(GameFileLoader.GameBundle.FetchAssetCollections().Select(c => c.Version))) : null;

	/// <summary>
	/// Logs the warning for a game that was just loaded.
	/// </summary>
	/// <param name="gameData">The loaded game.</param>
	public static void LogWarning(GameData gameData)
	{
		ArgumentNullException.ThrowIfNull(gameData);
		if (Evaluate(GetVersions(gameData.GameBundle.FetchAssetCollections().Select(c => c.Version))) is { } warning)
		{
			Logger.Warning(LogCategory.Import, GetMessage(warning));
		}
	}

	/// <summary>
	/// The localized text of <paramref name="warning"/>.
	/// </summary>
	/// <param name="warning">The warning.</param>
	public static string GetMessage(UnityVersionWarning warning)
	{
		return warning.Kind switch
		{
			UnityVersionWarningKind.Unity7Experimental => string.Format(CultureInfo.InvariantCulture, Localization.Unity7ExperimentalWarning, warning.Version),
			_ => string.Format(CultureInfo.InvariantCulture, Localization.NewerUnityVersionWarning, warning.Version, $"{NewestFullySupported.Major}.{NewestFullySupported.Minor}"),
		};
	}

	/// <summary>
	/// Leaves out the placeholder version that files without a version string report.
	/// </summary>
	private static IEnumerable<UnityVersion> GetVersions(IEnumerable<UnityVersion> versions)
	{
		return versions.Where(version => version.Major != 0);
	}
}

/// <summary>
/// Why a loaded game is not fully supported.
/// </summary>
public enum UnityVersionWarningKind
{
	/// <summary>
	/// The game was made with Unity 7, whose support is experimental.
	/// </summary>
	Unity7Experimental,
	/// <summary>
	/// The game was made with a Unity version newer than the class layouts cover.
	/// </summary>
	NewerThanTypeInformation,
}

/// <summary>
/// A warning about the Unity version of the loaded game.
/// </summary>
/// <param name="Kind">Why the version is not fully supported.</param>
/// <param name="Version">The newest Unity version among the loaded files.</param>
public sealed record UnityVersionWarning(UnityVersionWarningKind Kind, UnityVersion Version);
