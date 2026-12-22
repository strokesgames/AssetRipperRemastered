namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// A part of a value and where it is passed.
/// </summary>
/// <param name="Location">The register or the place on the stack.</param>
/// <param name="ValueOffset">The offset of the part in the value, in bytes.</param>
/// <param name="Size">
/// The number of bytes of the part, from 1 to 8. It fills the lowest bytes of the location; the bytes above have no meaning, except as
/// <see cref="MethodPlacement.AreNarrowArgumentsExtended"/> says.
/// </param>
internal readonly record struct PlacedPiece(NativeLocation Location, int ValueOffset, int Size);
