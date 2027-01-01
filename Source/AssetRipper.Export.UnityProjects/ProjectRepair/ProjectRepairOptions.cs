namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// What <see cref="ProjectRepairer"/> repairs and with what.
/// </summary>
/// <param name="ExportPath">The folder of the export, which has the folders <c>ExportedProject</c> and <c>AuxiliaryFiles</c>.</param>
/// <param name="EditorPath">The folder of the Unity editor to use, or null to look for an installed one.</param>
/// <param name="UseUnity">
/// Whether Unity itself may open a copy of the scripts at the end. That runs the parts of the game that are made for the editor, so
/// somebody has to agree to it.
/// </param>
public sealed record ProjectRepairOptions(string ExportPath, string? EditorPath, bool UseUnity);
