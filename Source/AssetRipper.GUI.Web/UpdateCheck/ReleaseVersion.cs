using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// An AssetRipperRemastered version: the AssetRipper version it is based on and an optional Remastered release number.
/// </summary>
/// <remarks>
/// Release tags look like <c>v2.0.0-remastered.1</c>. The accepted forms are <c>2.0.0</c>, <c>2.0.0-remastered.1</c>, either one with a
/// leading <c>v</c>, and either one with build metadata such as <c>+abcdef</c>, which is ignored. <c>2.0.0-remastered</c>
/// (a release built from a tag without a number) counts as <c>2.0.0</c>. Anything else is not a version, so it never causes an
/// update notice; that includes local and CI builds (<c>2.0.0-remastered.local</c>, <c>2.0.0-remastered.ci.42</c>).
/// The order is the AssetRipper version first, then the release number, with no number lowest:
/// 2.0.0 &lt; 2.0.0-remastered.1 &lt; 2.0.0-remastered.2 &lt; 2.0.1 &lt; 2.0.1-remastered.1. This deliberately differs from semantic versioning, where
/// any suffix would make a pre-release that sorts before 2.0.0.
/// </remarks>
public readonly partial record struct ReleaseVersion : IComparable<ReleaseVersion>
{
	private ReleaseVersion(int major, int minor, int patch, int release)
	{
		Major = major;
		Minor = minor;
		Patch = patch;
		Release = release;
	}

	/// <summary>
	/// The major part of the AssetRipper version.
	/// </summary>
	public int Major { get; }

	/// <summary>
	/// The minor part of the AssetRipper version.
	/// </summary>
	public int Minor { get; }

	/// <summary>
	/// The patch part of the AssetRipper version.
	/// </summary>
	public int Patch { get; }

	/// <summary>
	/// The Remastered release number, or 0 for a version without one.
	/// </summary>
	public int Release { get; }

	/// <summary>
	/// Parses a version or a release tag.
	/// </summary>
	/// <param name="text">The text to parse, for example <c>v2.0.0-remastered.1</c> or <c>2.0.0+abcdef</c>.</param>
	/// <param name="version">The version, or the default value when parsing fails.</param>
	/// <returns>True if <paramref name="text"/> is one of the accepted forms.</returns>
	public static bool TryParse([NotNullWhen(true)] string? text, out ReleaseVersion version)
	{
		version = default;
		if (text is null)
		{
			return false;
		}

		Match match = VersionRegex().Match(text);
		if (!match.Success
			|| !TryParseNumber(match.Groups["major"].Value, out int major)
			|| !TryParseNumber(match.Groups["minor"].Value, out int minor)
			|| !TryParseNumber(match.Groups["patch"].Value, out int patch))
		{
			return false;
		}

		int release = 0;
		Group releaseGroup = match.Groups["release"];
		if (releaseGroup.Success && !TryParseNumber(releaseGroup.Value, out release))
		{
			return false;
		}

		version = new(major, minor, patch, release);
		return true;
	}

	/// <inheritdoc/>
	public int CompareTo(ReleaseVersion other)
	{
		int result = Major.CompareTo(other.Major);
		if (result is 0)
		{
			result = Minor.CompareTo(other.Minor);
		}
		if (result is 0)
		{
			result = Patch.CompareTo(other.Patch);
		}
		if (result is 0)
		{
			result = Release.CompareTo(other.Release);
		}
		return result;
	}

	/// <summary>
	/// The version without a <c>v</c> prefix or build metadata, for example <c>2.0.0-remastered.1</c>.
	/// </summary>
	public override string ToString()
	{
		string upstream = string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
		return Release is 0 ? upstream : string.Create(CultureInfo.InvariantCulture, $"{upstream}-remastered.{Release}");
	}

	/// <summary>
	/// Whether <paramref name="left"/> is older than <paramref name="right"/>.
	/// </summary>
	public static bool operator <(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) < 0;

	/// <summary>
	/// Whether <paramref name="left"/> is newer than <paramref name="right"/>.
	/// </summary>
	public static bool operator >(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) > 0;

	/// <summary>
	/// Whether <paramref name="left"/> is older than or equal to <paramref name="right"/>.
	/// </summary>
	public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) <= 0;

	/// <summary>
	/// Whether <paramref name="left"/> is newer than or equal to <paramref name="right"/>.
	/// </summary>
	public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) >= 0;

	private static bool TryParseNumber(string digits, out int value)
	{
		// The pattern only lets ASCII digits through, so the only possible failure is a number too large for an int.
		return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
	}

	// Numbers have no leading zeros, as in semantic versioning, and a release number starts at 1, so every version has
	// exactly one spelling apart from the optional v and the ignored build metadata.
	[GeneratedRegex(@"\A[vV]?(?<major>0|[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)\.(?<patch>0|[1-9][0-9]*)(?:-remastered(?:\.(?<release>[1-9][0-9]*))?)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant)]
	private static partial Regex VersionRegex();
}
