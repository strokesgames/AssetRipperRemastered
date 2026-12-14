namespace AssetRipper.Export;

/// <summary>
/// A consistent view of an <see cref="ExportControl"/> at one moment.
/// </summary>
/// <param name="State">The requested state of the export.</param>
/// <param name="IsWaiting">True while the export is blocked in a checkpoint, so a pause has taken effect.</param>
/// <param name="Phase">A short description of the current export step.</param>
/// <param name="Current">The number of finished items in the current phase.</param>
/// <param name="Total">The number of items in the current phase, or 0 when it is not known.</param>
public readonly record struct ExportControlSnapshot(ExportControlState State, bool IsWaiting, string Phase, int Current, int Total);
