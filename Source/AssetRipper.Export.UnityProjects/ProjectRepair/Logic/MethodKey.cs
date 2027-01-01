namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// A method of the game from before the repair.
/// </summary>
/// <param name="Assembly">The name of its assembly.</param>
/// <param name="Token">Its metadata token in the library that the export wrote. The syntax tree of the decompiler has the same.</param>
internal readonly record struct MethodKey(string Assembly, int Token);
