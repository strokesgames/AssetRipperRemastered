namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Which global variables are metadata slots.
/// </summary>
internal interface IMetadataUsages
{
	/// <summary>
	/// What the slot at an address refers to, or null if there is no slot.
	/// </summary>
	MetadataUsageReference? Find(ulong address);
}
