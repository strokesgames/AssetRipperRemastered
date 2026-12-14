namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// Picks the newest release from a GitHub release list.
/// </summary>
/// <remarks>
/// Drafts are skipped and pre-releases count like any other release, because the first AssetRipperRemastered releases
/// are pre-releases. The newest release is the one with the highest <see cref="ReleaseVersion"/>, not the most recent
/// date, so a fix published for an older line cannot hide a newer release. Releases whose tag is not a version are ignored.
/// </remarks>
public static class ReleaseSelector
{
	/// <summary>
	/// The page that lists every release. It is used when a release has no usable page of its own.
	/// </summary>
	public const string ReleasesPageUrl = "https://github.com/strokesgames/AssetRipperRemastered/releases";

	private const string GitHubHost = "github.com";

	/// <summary>
	/// Returns the newest release, or null if the list has no published release with a version tag.
	/// </summary>
	/// <param name="releases">The releases in the order the API returned them. Null entries are skipped.</param>
	public static LatestRelease? SelectNewest(IEnumerable<GitHubRelease?> releases)
	{
		LatestRelease? newest = null;
		foreach (GitHubRelease? release in releases)
		{
			if (release is null || release.Draft || !ReleaseVersion.TryParse(release.TagName, out ReleaseVersion version))
			{
				continue;
			}
			// Only a strictly higher version replaces the current pick, so of two equal versions the one listed first wins.
			if (newest is null || version > newest.Version)
			{
				newest = new LatestRelease(version, GetPageUrl(release.HtmlUrl));
			}
		}
		return newest;
	}

	/// <summary>
	/// Returns <paramref name="htmlUrl"/> if it is an https page on github.com, otherwise <see cref="ReleasesPageUrl"/>.
	/// </summary>
	/// <remarks>
	/// The address becomes a link in the web interface, so only a GitHub page is passed on.
	/// </remarks>
	public static string GetPageUrl(string? htmlUrl)
	{
		if (Uri.TryCreate(htmlUrl, UriKind.Absolute, out Uri? uri)
			&& uri.Scheme == Uri.UriSchemeHttps
			&& string.Equals(uri.Host, GitHubHost, StringComparison.OrdinalIgnoreCase)
			&& uri.IsDefaultPort
			&& string.IsNullOrEmpty(uri.UserInfo))
		{
			return uri.AbsoluteUri;
		}
		return ReleasesPageUrl;
	}
}
