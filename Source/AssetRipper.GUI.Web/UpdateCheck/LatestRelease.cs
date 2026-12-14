namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The newest published release found by the update check.
/// </summary>
/// <param name="Version">The version from the release tag.</param>
/// <param name="Url">The web page of the release, always an https address on github.com.</param>
public sealed record LatestRelease(ReleaseVersion Version, string Url);
