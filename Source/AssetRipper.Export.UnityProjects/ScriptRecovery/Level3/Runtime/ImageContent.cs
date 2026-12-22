namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Gives the bytes of a binary, which stay in the memory of whoever loaded it.
/// </summary>
/// <remarks>
/// A binary has up to a few hundred megabytes, so an image does not keep a copy. The bytes must never change.
/// </remarks>
internal delegate ReadOnlySpan<byte> ImageContent();
