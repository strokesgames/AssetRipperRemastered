using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The JSON body of <c>GET /Update/Status</c>, which the update notice script reads.
/// </summary>
/// <remarks>
/// Property names are fixed with <see cref="JsonPropertyNameAttribute"/> so the script and the OpenAPI document agree.
/// The notice is shown only when <see cref="UpdateAvailable"/> is true; every other state shows nothing.
/// </remarks>
/// <param name="State">The state of the check.</param>
/// <param name="UpdateAvailable">True only when a release strictly newer than the running build was found.</param>
/// <param name="CurrentVersion">The version of the running build, for example <c>2.0.0-remastered.1</c>, or null if it is not known yet or not a release version.</param>
/// <param name="LatestVersion">The version of the newest release, or null if none was found.</param>
/// <param name="ReleaseUrl">The GitHub page of the newest release when an update is available, otherwise null.</param>
/// <param name="Message">The localized notice text when an update is available, otherwise null.</param>
public sealed record UpdateStatus(
	[property: JsonPropertyName("state")] UpdateCheckState State,
	[property: JsonPropertyName("updateAvailable")] bool UpdateAvailable,
	[property: JsonPropertyName("currentVersion")] string? CurrentVersion,
	[property: JsonPropertyName("latestVersion")] string? LatestVersion,
	[property: JsonPropertyName("releaseUrl")] string? ReleaseUrl,
	[property: JsonPropertyName("message")] string? Message)
{
	/// <summary>
	/// The status while the check is turned off.
	/// </summary>
	public static UpdateStatus Disabled { get; } = new(UpdateCheckState.Disabled, false, null, null, null, null);

	/// <summary>
	/// The status while the check is running.
	/// </summary>
	public static UpdateStatus Pending { get; } = new(UpdateCheckState.Pending, false, null, null, null, null);

	/// <summary>
	/// Creates the status of a finished check.
	/// </summary>
	/// <param name="result">The outcome of the check.</param>
	public static UpdateStatus FromResult(UpdateCheckResult result)
	{
		ArgumentNullException.ThrowIfNull(result);
		string? current = result.Current?.ToString();
		string? latest = result.Latest?.Version.ToString();
		if (result is { IsUpdateAvailable: true, Latest: not null } && current is not null && latest is not null)
		{
			return new(result.State, true, current, latest, result.Latest.Url, FormatMessage(Localization.UpdateAvailableMessage, latest, current));
		}
		return new(result.State, false, current, latest, null, null);
	}

	/// <summary>
	/// Puts the versions into a localized template in place of <c>{0}</c> (the newest version) and <c>{1}</c> (the running version).
	/// </summary>
	/// <remarks>
	/// Plain replacement is used instead of <see cref="string.Format(string, object?[])"/>, so a translation with stray braces
	/// cannot throw and break the status route.
	/// </remarks>
	public static string FormatMessage(string template, string latest, string current)
	{
		ArgumentNullException.ThrowIfNull(template);
		return template.Replace("{0}", latest, StringComparison.Ordinal).Replace("{1}", current, StringComparison.Ordinal);
	}
}
