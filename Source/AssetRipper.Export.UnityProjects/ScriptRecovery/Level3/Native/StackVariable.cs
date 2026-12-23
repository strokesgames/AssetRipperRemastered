using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A place on the stack that belongs to a variable whose address was passed to a method.
/// </summary>
/// <param name="Offset">The offset of the variable from the stack pointer on entry.</param>
/// <param name="Size">The number of bytes of the variable.</param>
/// <param name="Type">The type of the variable.</param>
internal sealed record StackVariable(int Offset, int Size, ManagedType Type);
