using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// A repair that is in effect.
/// </summary>
/// <param name="Round">The round in which it was made.</param>
/// <param name="Assembly">The assembly with the error.</param>
/// <param name="Target">The file that changed, relative to the project: the script with the error, or a file that is no script.</param>
/// <param name="Place">The place of the error.</param>
/// <param name="Message">The error.</param>
/// <param name="Repair">The name of the repair.</param>
/// <param name="Level">How much it changes.</param>
/// <param name="Effect">What that does to the code of the game.</param>
/// <param name="Description">What was changed, for the report.</param>
/// <param name="Member">The member in the words of the source, or null.</param>
/// <param name="Methods">The metadata tokens of the methods whose source changed.</param>
/// <param name="LostMethods">Those of them that cannot do the same any more, because their code or the first value of a field is gone.</param>
/// <param name="Names">The names whose meaning can be another one in the rest of the assembly now, because of a declaration or an alias.</param>
/// <param name="WhyNotLess">Why no gentler repair helped, or null if this one takes nothing away.</param>
internal sealed record ScriptChange(
	int Round,
	string Assembly,
	string Target,
	PlaceKey Place,
	CompilerMessage Message,
	string Repair,
	RepairLevel Level,
	RepairEffect Effect,
	string Description,
	string? Member,
	IReadOnlySet<int> Methods,
	IReadOnlySet<int> LostMethods,
	IReadOnlySet<string> Names,
	string? WhyNotLess)
{
	/// <summary>
	/// Whether the same change can come from an error at any other place, because it is not about one place in a script: an alias, a
	/// declaration that others use, or a reference of the assembly.
	/// </summary>
	public bool IsForWholeFile => Names.Count > 0 || Target != Place.File;

	/// <summary>
	/// Whether code or data of the game is gone.
	/// </summary>
	public bool TakesAway => Effect is RepairEffect.EmptiesBody or RepairEffect.RemovesPart or RepairEffect.RemovesMember;
}
