using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The part of the virtual table of an object that belongs to an interface.
/// </summary>
/// <param name="Instance">The object, or the handle of its class if it is a structure in an object on the stack, see <see cref="StackBox"/>.</param>
/// <param name="Interface">The interface.</param>
internal sealed record InterfaceTable(Term Instance, ManagedType Interface);
