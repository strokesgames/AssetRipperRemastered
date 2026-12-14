using System.Globalization;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// The parts of an APK expansion file name: <c>[main|patch].&lt;versionCode&gt;.&lt;packageName&gt;.obb</c>.
/// </summary>
/// <remarks>
/// Google Play names expansion files this way when it delivers them. The prefix and the extension are matched
/// exactly, in lowercase, because that is how Google Play writes them and because the loader only unpacks files
/// whose extension is exactly <c>.obb</c>.
/// </remarks>
/// <param name="Role">Whether the file is the main or the patch expansion file.</param>
/// <param name="VersionCode">The application version code the file was uploaded with.</param>
/// <param name="PackageName">The package name of the application the file belongs to.</param>
public readonly record struct ObbFileName(ObbRole Role, int VersionCode, string PackageName)
{
	private const string MainPrefix = "main.";
	private const string PatchPrefix = "patch.";
	private const string Extension = ".obb";

	/// <summary>
	/// Parses a file name (without a directory) that follows the expansion file naming convention.
	/// </summary>
	/// <param name="fileName">The file name, for example <c>main.42.com.example.game.obb</c>.</param>
	/// <param name="result">The parsed name, or the default value when parsing fails.</param>
	/// <returns><see langword="true"/> if the name follows the convention.</returns>
	public static bool TryParse(string? fileName, out ObbFileName result)
	{
		result = default;
		if (string.IsNullOrEmpty(fileName))
		{
			return false;
		}

		ReadOnlySpan<char> remaining = fileName;
		ObbRole role;
		if (remaining.StartsWith(MainPrefix, StringComparison.Ordinal))
		{
			role = ObbRole.Main;
			remaining = remaining[MainPrefix.Length..];
		}
		else if (remaining.StartsWith(PatchPrefix, StringComparison.Ordinal))
		{
			role = ObbRole.Patch;
			remaining = remaining[PatchPrefix.Length..];
		}
		else
		{
			return false;
		}

		if (!remaining.EndsWith(Extension, StringComparison.Ordinal))
		{
			return false;
		}
		remaining = remaining[..^Extension.Length];

		int separator = remaining.IndexOf('.');
		if (separator <= 0)
		{
			return false;
		}

		// NumberStyles.None accepts digits only, so signs, spaces and separators are rejected, and overflow fails.
		if (!int.TryParse(remaining[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out int versionCode))
		{
			return false;
		}

		ReadOnlySpan<char> packageName = remaining[(separator + 1)..];
		if (!IsValidPackageName(packageName))
		{
			return false;
		}

		result = new ObbFileName(role, versionCode, packageName.ToString());
		return true;
	}

	/// <summary>
	/// Determines whether a string is a valid Android application package name.
	/// </summary>
	/// <remarks>
	/// A package name has at least two segments separated by dots. Each segment starts with an ASCII letter and
	/// continues with ASCII letters, digits or underscores.
	/// </remarks>
	/// <param name="packageName">The candidate package name.</param>
	/// <returns><see langword="true"/> if the name is valid.</returns>
	public static bool IsValidPackageName(ReadOnlySpan<char> packageName)
	{
		int segments = 0;
		foreach (Range range in packageName.Split('.'))
		{
			ReadOnlySpan<char> segment = packageName[range];
			if (segment.IsEmpty || !char.IsAsciiLetter(segment[0]))
			{
				return false;
			}
			foreach (char c in segment[1..])
			{
				if (!char.IsAsciiLetterOrDigit(c) && c != '_')
				{
					return false;
				}
			}
			segments++;
		}
		return segments >= 2;
	}

	/// <summary>
	/// Formats the name back into the convention.
	/// </summary>
	/// <returns>The file name, for example <c>patch.42.com.example.game.obb</c>.</returns>
	public override string ToString()
	{
		string prefix = Role == ObbRole.Main ? MainPrefix : PatchPrefix;
		return string.Create(CultureInfo.InvariantCulture, $"{prefix}{VersionCode}.{PackageName}{Extension}");
	}
}
