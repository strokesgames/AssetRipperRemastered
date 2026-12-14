using System.Reflection;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web;

/// <summary>
/// The version of an AssetRipperRemastered build: the AssetRipper version it is based on, the Remastered release suffix and the source commit.
/// </summary>
/// <remarks>
/// It is read from the informational version, for example <c>2.0.0-remastered.1+0123456789abcdef...</c>.
/// Release builds add the suffix with <c>-p:VersionSuffix=remastered.N</c>; other builds have no suffix.
/// The assembly and file versions stay AssetRipper's own (for example 2.0.0.0), so everything that reads or parses
/// <see cref="AssetRipper.Import.AssetRipperRuntimeInformation.Build.Version"/>, such as the log, the HTTP user agent and the
/// get_version MCP tool, is unchanged.
/// </remarks>
public sealed partial class RemasteredVersion
{
	/// <summary>
	/// The product name shown next to the version.
	/// </summary>
	public const string ProductName = "AssetRipperRemastered";

	/// <summary>
	/// The text used when the version cannot be read.
	/// </summary>
	public const string Unknown = "Unknown";

	private const int ShortCommitLength = 9;

	/// <summary>
	/// The version of the running build.
	/// </summary>
	public static RemasteredVersion Current { get; } = Parse(typeof(RemasteredVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

	private RemasteredVersion(string upstreamVersion, string? suffix, string? commit)
	{
		UpstreamVersion = upstreamVersion;
		Suffix = suffix;
		Commit = commit;
	}

	/// <summary>
	/// The AssetRipper version the build is based on, for example 2.0.0, or <see cref="Unknown"/>.
	/// </summary>
	public string UpstreamVersion { get; }

	/// <summary>
	/// The Remastered release suffix, for example remastered.1, or null for a build made without one.
	/// </summary>
	public string? Suffix { get; }

	/// <summary>
	/// The source commit the build was made from, or null if it is not known.
	/// </summary>
	public string? Commit { get; }

	/// <summary>
	/// Whether the build was made with a Remastered release suffix.
	/// </summary>
	public bool IsRelease => Suffix is not null;

	/// <summary>
	/// The version without the commit, for example 2.0.0-remastered.1.
	/// </summary>
	public string Version => Suffix is null ? UpstreamVersion : $"{UpstreamVersion}-{Suffix}";

	/// <summary>
	/// The full version, for example 2.0.0-remastered.1+0123456789abcdef0123456789abcdef01234567.
	/// </summary>
	public string InformationalVersion => Commit is null ? Version : $"{Version}+{Commit}";

	/// <summary>
	/// The commit shortened to its first nine characters when it is a hexadecimal hash.
	/// </summary>
	public string? ShortCommit => Commit is { Length: > ShortCommitLength } && HexadecimalRegex().IsMatch(Commit) ? Commit[..ShortCommitLength] : Commit;

	/// <summary>
	/// The text shown to people, for example "AssetRipperRemastered 2.0.0-remastered.1 (012345678)".
	/// </summary>
	public string DisplayText => ShortCommit is null ? $"{ProductName} {Version}" : $"{ProductName} {Version} ({ShortCommit})";

	/// <summary>
	/// Parses an informational version.
	/// </summary>
	/// <remarks>
	/// Only the characters that semantic versions allow are accepted, so the result is safe to show in HTML and logs.
	/// Anything else gives <see cref="Unknown"/>.
	/// </remarks>
	public static RemasteredVersion Parse(string? informationalVersion)
	{
		Match match = informationalVersion is null ? Match.Empty : InformationalVersionRegex().Match(informationalVersion);
		if (!match.Success)
		{
			return new(Unknown, null, null);
		}
		Group suffix = match.Groups["suffix"];
		Group commit = match.Groups["commit"];
		return new(match.Groups["upstream"].Value, suffix.Success ? suffix.Value : null, commit.Success ? commit.Value : null);
	}

	/// <inheritdoc/>
	public override string ToString() => InformationalVersion;

	[GeneratedRegex(@"\A(?<upstream>[0-9]+(?:\.[0-9]+){1,3})(?:-(?<suffix>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+(?<commit>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z", RegexOptions.CultureInvariant)]
	private static partial Regex InformationalVersionRegex();

	[GeneratedRegex(@"\A[0-9a-fA-F]+\z", RegexOptions.CultureInvariant)]
	private static partial Regex HexadecimalRegex();
}
