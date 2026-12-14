using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The fields of a GitHub release that the update check reads. Every other field of the API response is ignored.
/// </summary>
/// <param name="TagName">The git tag of the release, for example <c>v2.0.0-remastered.1</c>.</param>
/// <param name="HtmlUrl">The web page of the release.</param>
/// <param name="Draft">Whether the release is an unpublished draft.</param>
/// <param name="Prerelease">Whether the release is marked as a pre-release.</param>
public sealed record GitHubRelease(
	[property: JsonPropertyName("tag_name")] string? TagName,
	[property: JsonPropertyName("html_url")] string? HtmlUrl,
	[property: JsonPropertyName("draft")] bool Draft,
	[property: JsonPropertyName("prerelease")] bool Prerelease);
