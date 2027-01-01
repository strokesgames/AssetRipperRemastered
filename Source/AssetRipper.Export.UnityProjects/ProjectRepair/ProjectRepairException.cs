namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// The project cannot be repaired, and somebody can do something about it.
/// </summary>
/// <param name="message">What is wrong and what to do, in plain sentences. It becomes the message of the result.</param>
/// <param name="inner">The cause, or null.</param>
internal sealed class ProjectRepairException(string message, Exception? inner = null) : Exception(message, inner);
