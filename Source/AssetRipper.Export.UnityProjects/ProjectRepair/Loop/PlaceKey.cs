namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The place of an error, independent of lines.
/// </summary>
/// <param name="File">The script, relative to the project.</param>
/// <param name="Member">The member or type, or the whole file.</param>
/// <param name="Statement">The statement in it, or null if the error is outside of a body.</param>
internal sealed record PlaceKey(string File, PlaceMark Member, PlaceMark? Statement);
