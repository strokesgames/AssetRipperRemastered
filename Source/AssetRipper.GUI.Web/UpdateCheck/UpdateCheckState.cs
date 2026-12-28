using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The state of the startup check for a newer AssetRipperRemastered release.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<UpdateCheckState>))]
public enum UpdateCheckState
{
	/// <summary>
	/// The check is turned off by the setting or the command line, and no request is made.
	/// </summary>
	Disabled,
	/// <summary>
	/// The check is still running.
	/// </summary>
	Pending,
	/// <summary>
	/// The check finished and found no release newer than the running build.
	/// </summary>
	UpToDate,
	/// <summary>
	/// The check finished and found a newer release.
	/// </summary>
	UpdateAvailable,
	/// <summary>
	/// The check could not be completed, for example because the computer is offline. Only the settings page mentions it.
	/// </summary>
	Failed,
}
