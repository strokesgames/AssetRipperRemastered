namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The unwind information of one piece of code.
/// </summary>
/// <param name="Start">The offset of the first byte in the image.</param>
/// <param name="End">The offset after the last byte.</param>
/// <param name="HandlerFlags">
/// 1 for an exception handler, 2 for a termination handler, 3 for both. For ELF anything but 0 is a pointer to handler data.
/// </param>
/// <param name="Parent">For PE, the position of the entry this one is chained to, or -1.</param>
/// <param name="HasEmptyHandlerData">For ELF, whether there is a place for a pointer to handler data that is zero.</param>
/// <param name="Version">For PE, the version of the information.</param>
internal readonly record struct SyntheticFunction(uint Start, uint End, int HandlerFlags = 0, int Parent = -1, bool HasEmptyHandlerData = false, int Version = 1);
