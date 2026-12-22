namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// An access to memory that a class points to.
/// </summary>
/// <param name="Slot">The metadata slot of the class.</param>
/// <param name="PointerOffset">The offset in the class at which the pointer is.</param>
/// <param name="Offset">The offset of the access from the pointer.</param>
/// <param name="Size">The number of bytes that are read or written.</param>
internal readonly record struct StaticAccess(ulong Slot, int PointerOffset, int Offset, int Size);
