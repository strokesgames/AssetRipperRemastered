using System.Collections.Immutable;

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

	/// <summary>
	/// The addresses of the slots that the runtime fills together when a method asks for the list with a number. Null if there is no such
	/// list, and always since metadata version 27.
	/// </summary>
	ImmutableArray<ulong>? FindList(uint number);

	/// <summary>
	/// The offset in the header of the metadata file where the offset of the table of lists is, or null if there is no table.
	/// </summary>
	int? ListPosition { get; }
}
