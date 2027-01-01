using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// What Unity said about the scripts and libraries.
/// </summary>
/// <param name="State">The answer.</param>
/// <param name="Message">More about it, or null.</param>
/// <param name="Refusals">What Unity does not accept, apart from the errors in the scripts. The check of the libraries can fill it without Unity.</param>
public sealed record RepairUnity(
	[property: JsonPropertyName("state")] UnityProofState State,
	[property: JsonPropertyName("message")] string? Message,
	[property: JsonPropertyName("refusals")] IReadOnlyList<string> Refusals)
{
	/// <summary>
	/// Unity did not run, and nothing is known that it would refuse.
	/// </summary>
	public static RepairUnity NotAsked { get; } = new(UnityProofState.NotAsked, null, []);
}
