using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// One change of the scripts, for the report.
/// </summary>
/// <param name="Assembly">The name of the assembly.</param>
/// <param name="File">The file, relative to the project.</param>
/// <param name="Member">The member in the words of the source, or null if the change does not belong to one.</param>
/// <param name="Methods">The full names of the methods in the library of the game, one for each accessor of a property.</param>
/// <param name="Repair">The name of the repair, <see cref="IScriptRepair.Name"/>.</param>
/// <param name="Effect">What the change does to the code.</param>
/// <param name="Code">The code of the error, such as <c>CS0103</c>.</param>
/// <param name="CompilerMessage">The message of the compiler.</param>
/// <param name="Description">What was changed, in one sentence.</param>
/// <param name="WhyNotLess">Why no smaller change helped, or null if this change takes nothing away.</param>
/// <param name="Logic">Whether the method still does the same, or null if that is no question here.</param>
public sealed record RepairedPlace(
	[property: JsonPropertyName("assembly")] string Assembly,
	[property: JsonPropertyName("file")] string File,
	[property: JsonPropertyName("member")] string? Member,
	[property: JsonPropertyName("methods")] IReadOnlyList<string> Methods,
	[property: JsonPropertyName("repair")] string Repair,
	[property: JsonPropertyName("effect")] RepairEffect Effect,
	[property: JsonPropertyName("code")] string Code,
	[property: JsonPropertyName("compiler_message")] string CompilerMessage,
	[property: JsonPropertyName("description")] string Description,
	[property: JsonPropertyName("why_not_less")] string? WhyNotLess,
	[property: JsonPropertyName("logic")] LogicResult? Logic);
