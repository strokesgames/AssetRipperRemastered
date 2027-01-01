using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// How many methods still do the same as before the repair. Every method with source is counted once.
/// </summary>
/// <param name="UntouchedSame">No repair touched them, and they are proven to do the same.</param>
/// <param name="UntouchedSameWhereCompared">No repair touched them, and they do the same everywhere they were compared, which is not everywhere.</param>
/// <param name="UntouchedNotComparable">No repair touched them, and the comparison could not decide.</param>
/// <param name="UntouchedDifferent">They look different, although no repair changed them. The export wrote them like that, or the comparison did not understand them.</param>
/// <param name="RepairedSame">Repaired, and proven to do the same.</param>
/// <param name="RepairedSameWhereCompared">Repaired, and the same everywhere they were compared, which is not everywhere.</param>
/// <param name="RepairedOnlyCompiled">Repaired, and the comparison could not decide. They are only known to compile.</param>
/// <param name="RepairedNotCompared">Repaired, but nothing was compared, because their assembly still has errors.</param>
/// <param name="Emptied">Their code is only left as a comment.</param>
/// <param name="Removed">They are only left as a comment.</param>
/// <param name="Added">Members that the game does not have, but C# wants.</param>
/// <param name="EmptyBefore">There was no code before the repair already.</param>
/// <param name="RepairedDifferent">An error in them is gone, and they look different, but not because of a change in their own source.</param>
/// <param name="WithoutFirstValue">Constructors that do not give a field its first value any more, because the project did not compile with it.</param>
public sealed record RepairLogic(
	[property: JsonPropertyName("untouched_same")] int UntouchedSame,
	[property: JsonPropertyName("untouched_same_where_compared")] int UntouchedSameWhereCompared,
	[property: JsonPropertyName("untouched_not_comparable")] int UntouchedNotComparable,
	[property: JsonPropertyName("untouched_different")] int UntouchedDifferent,
	[property: JsonPropertyName("repaired_same")] int RepairedSame,
	[property: JsonPropertyName("repaired_same_where_compared")] int RepairedSameWhereCompared,
	[property: JsonPropertyName("repaired_only_compiled")] int RepairedOnlyCompiled,
	[property: JsonPropertyName("repaired_not_compared")] int RepairedNotCompared,
	[property: JsonPropertyName("emptied")] int Emptied,
	[property: JsonPropertyName("removed")] int Removed,
	[property: JsonPropertyName("added")] int Added,
	[property: JsonPropertyName("empty_before")] int EmptyBefore,
	[property: JsonPropertyName("repaired_different")] int RepairedDifferent,
	[property: JsonPropertyName("without_first_value")] int WithoutFirstValue)
{
	/// <summary>
	/// No method was looked at.
	/// </summary>
	public static RepairLogic Nothing { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
