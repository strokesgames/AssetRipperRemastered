using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The statement that an IL local holds a certain value.
/// </summary>
/// <param name="Local">The number of the IL local.</param>
/// <param name="Value">
/// The value, usually a parameter of a block. An IL local has 32 or 64 bits even if its type is narrower; the value has the width of
/// the type, and the rest of the local is its extension.
/// </param>
internal sealed record LocalBinding(int Local, Term Value);
