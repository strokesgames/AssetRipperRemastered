using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Where an iterator or an async method goes on.
/// </summary>
/// <param name="Fields">The fields of its object.</param>
/// <param name="State">The number of the state.</param>
internal sealed record StateMachineEntry(StateMachineFields Fields, int State);
