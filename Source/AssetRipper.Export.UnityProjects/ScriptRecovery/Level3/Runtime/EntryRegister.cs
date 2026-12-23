using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a register holds when a native function starts, for example an argument.
/// </summary>
/// <param name="Register">The general register.</param>
internal sealed record EntryRegister(NativeRegister Register);
