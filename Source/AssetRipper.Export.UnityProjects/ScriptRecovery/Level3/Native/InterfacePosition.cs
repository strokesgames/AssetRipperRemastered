using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// An element of the list of interfaces in the class of an object. It has an interface and the entry of the virtual table at which the
/// methods of that interface start.
/// </summary>
/// <param name="Instance">The object, or the handle of its class as in an <see cref="InterfaceTable"/>.</param>
/// <param name="Offset">The number of bytes between the start of the list and the element, which can be a variable.</param>
internal sealed record InterfacePosition(Term Instance, Term Offset);
