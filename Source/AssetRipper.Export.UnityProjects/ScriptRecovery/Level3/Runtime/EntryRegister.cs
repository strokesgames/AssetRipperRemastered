using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a register holds when a native function starts, for example an argument.
/// </summary>
/// <param name="Register">The 64-bit general register.</param>
internal sealed record EntryRegister(Register Register);
