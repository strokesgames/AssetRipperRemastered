namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// A metadata usage as it is encoded.
/// </summary>
/// <param name="Kind">What it refers to.</param>
/// <param name="Index">The index in the table for this kind.</param>
internal readonly record struct MetadataUsageReference(MetadataUsageKind Kind, uint Index);
