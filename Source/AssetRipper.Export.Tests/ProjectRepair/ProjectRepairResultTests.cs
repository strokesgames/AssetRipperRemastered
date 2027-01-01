using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ProjectRepair;

/// <summary>
/// The JSON of a repair. The page, scripts of other people and the checks before a release read these names.
/// </summary>
internal class ProjectRepairResultTests
{
	private const string Expected = """
		{
		  "format": 1,
		  "outcome": "Compiles",
		  "message": "The scripts compile.",
		  "project_version": "2022.3.44f1",
		  "editor_version": "2022.3.62f3",
		  "is_other_version": true,
		  "rounds": 3,
		  "seconds": 41,
		  "errors_before": 26,
		  "errors_after": 1,
		  "assemblies": [ { "name": "Rewired_Core", "compiles": true, "errors_before": 4, "errors_after": 5, "files_changed": 2 } ],
		  "logic": {
		    "untouched_same": 1, "untouched_same_where_compared": 2, "untouched_not_comparable": 3, "untouched_different": 4,
		    "repaired_same": 5, "repaired_same_where_compared": 6, "repaired_only_compiled": 7, "repaired_not_compared": 8,
		    "emptied": 9, "removed": 10, "added": 11, "empty_before": 12, "repaired_different": 13, "without_first_value": 14
		  },
		  "changes": [ {
		    "assembly": "CsvHelper", "file": "Assets/Scripts/CsvHelper/TypeConverterOptions.cs", "member": "TypeConverterOptions()",
		    "methods": [ "System.Void CsvHelper.TypeConverterOptions::.ctor()" ],
		    "repair": "EmptyBody", "effect": "EmptiesBody",
		    "code": "CS0103", "compiler_message": "The name 'CosmeticDebugCommands' does not exist in the current context",
		    "description": "The body was replaced by an empty one.",
		    "why_not_less": "No other repair knows CS0103.", "logic": null
		  } ],
		  "errors": [ { "assembly": "X", "file": "Assets/Scripts/X/Y.cs", "line": 12, "column": 5, "code": "CS0535", "text": "'Y' does not implement 'IList<int>'" } ],
		  "unity": { "state": "NotAsked", "message": null, "refusals": [] },
		  "notes": [ "3 files were changed by hand." ],
		  "different_methods": [ { "assembly": "X", "method": "System.Int32 X.Y::Run()", "detail": "in state 0: \"returns 1\" instead of \"returns 2\"" } ],
		  "undecided_methods": [ { "assembly": "X", "method": "System.Int32 X.Y::Wait()", "detail": null } ]
		}
		""";

	[Test]
	public async Task TheJsonHasTheseNamesInThisOrder()
	{
		ProjectRepairResult result = CreateResult();
		string json = result.ToJson();

		using (Assert.Multiple())
		{
			await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(Expected))).IsTrue().Because(json);
			await Assert.That(GetNames(json)).IsEquivalentTo(GetNames(Expected), CollectionOrdering.Matching);
			await Assert.That(json).Contains("'IList<int>'").Because("people read this file");
		}
	}

	[Test]
	public async Task TheJsonCanBeReadAgain()
	{
		string json = CreateResult().ToJson();

		await Assert.That(ProjectRepairResult.FromJson(json)?.ToJson()).IsEqualTo(json);
	}

	[Test]
	public async Task EnumsAreWrittenAsNames()
	{
		ProjectRepairResult result = CreateResult();
		RepairedPlace place = result.Changes[0];
		foreach (LogicResult logic in Enum.GetValues<LogicResult>())
		{
			string json = (result with { Changes = [place with { Logic = logic }] }).ToJson();
			await Assert.That(json).Contains($"\"logic\": \"{logic}\"");
		}
		await Assert.That((result with { Unity = new RepairUnity(UnityProofState.CouldNotCheck, "No license.", []) }).ToJson()).Contains("\"state\": \"CouldNotCheck\"");
	}

	[Test]
	public async Task AResultOfNothingIsComplete()
	{
		using JsonDocument document = JsonDocument.Parse(ProjectRepairResult.NotRun("Unity 2022.3.44f1 is not installed.", "2022.3.44f1").ToJson());
		using JsonDocument expected = JsonDocument.Parse(Expected);

		using (Assert.Multiple())
		{
			await Assert.That(document.RootElement.GetProperty("outcome").GetString()).IsEqualTo("NotRun");
			await Assert.That(document.RootElement.GetProperty("message").GetString()).IsEqualTo("Unity 2022.3.44f1 is not installed.");
			await Assert.That(document.RootElement.GetProperty("logic").GetProperty("untouched_same").GetInt32()).IsEqualTo(0);
			await Assert.That(document.RootElement.EnumerateObject().Select(property => property.Name)).IsEquivalentTo(expected.RootElement.EnumerateObject().Select(property => property.Name));
		}
	}

	private static ProjectRepairResult CreateResult()
	{
		RepairedPlace change = new(
			"CsvHelper",
			"Assets/Scripts/CsvHelper/TypeConverterOptions.cs",
			"TypeConverterOptions()",
			["System.Void CsvHelper.TypeConverterOptions::.ctor()"],
			"EmptyBody",
			RepairEffect.EmptiesBody,
			"CS0103",
			"The name 'CosmeticDebugCommands' does not exist in the current context",
			"The body was replaced by an empty one.",
			"No other repair knows CS0103.",
			null);
		return new ProjectRepairResult(
			ProjectRepairResult.CurrentFormat,
			ProjectRepairOutcome.Compiles,
			"The scripts compile.",
			"2022.3.44f1",
			"2022.3.62f3",
			true,
			3,
			41,
			26,
			1,
			[new RepairedAssembly("Rewired_Core", true, 4, 5, 2)],
			new RepairLogic(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14),
			[change],
			[new RepairError("X", "Assets/Scripts/X/Y.cs", 12, 5, "CS0535", "'Y' does not implement 'IList<int>'")],
			RepairUnity.NotAsked,
			["3 files were changed by hand."],
			[new ComparedMethod("X", "System.Int32 X.Y::Run()", "in state 0: \"returns 1\" instead of \"returns 2\"")],
			[new ComparedMethod("X", "System.Int32 X.Y::Wait()", null)]);
	}

	/// <summary>
	/// The names of all properties in the order of the text.
	/// </summary>
	private static List<string> GetNames(string json)
	{
		List<string> names = [];
		Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(json));
		while (reader.Read())
		{
			if (reader.TokenType is JsonTokenType.PropertyName)
			{
				names.Add(reader.GetString()!);
			}
		}
		return names;
	}
}
