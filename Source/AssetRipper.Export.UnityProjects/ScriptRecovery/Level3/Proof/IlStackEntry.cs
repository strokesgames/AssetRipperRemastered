using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The kind of a value on the evaluation stack.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Type">The type of a structure or of a managed pointer. Null for everything else, because two references can meet whatever
/// their types are.</param>
internal readonly record struct IlStackEntry(IlStackKind Kind, ManagedType? Type);
