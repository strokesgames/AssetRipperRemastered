using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests <see cref="ScriptRepairs"/>.
/// </summary>
internal class ScriptRepairsTests
{
	[Test]
	public async Task TheOrderGoesFromGentleToHarmful()
	{
		RepairLevel[] levels = [.. ScriptRepairs.All.Select(repair => repair.Level)];

		using (Assert.Multiple())
		{
			await Assert.That(levels).IsInOrder();
			await Assert.That(ScriptRepairs.All.Select(repair => repair.Name).Distinct().Count()).IsEqualTo(ScriptRepairs.All.Count);
			await Assert.That(ScriptRepairs.All.Where(repair => repair.Level >= RepairLevel.Body).All(repair => repair.Handles("CS9999"))).IsTrue();
			await Assert.That(ScriptRepairs.All.Where(repair => repair.Level < RepairLevel.Body).Any(repair => repair.Handles("CS9999"))).IsFalse();
		}
	}

	/// <summary>
	/// The errors in the exports of real games, and the repairs that know them.
	/// </summary>
	[Test]
	[Arguments("", "ExtensionCall ReferenceComparison NegatedNumber NarrowedNumber ArgumentCast")]
	[Arguments("CS0012", "AssemblyReference")]
	[Arguments("CS0019", "TypeName")]
	[Arguments("CS0034", "ArgumentCast")]
	[Arguments("CS0037", "ArgumentCast Cast")]
	[Arguments("CS0039", "Cast")]
	[Arguments("CS0103", "AssemblyReference FrameworkLibrary TypeName")]
	[Arguments("CS0104", "TypeName")]
	[Arguments("CS0115", "Modifier")]
	[Arguments("CS0117", "TypeName")]
	[Arguments("CS0121", "ExtensionCall ArgumentCast")]
	[Arguments("CS0165", "Variable")]
	[Arguments("CS0188", "Structure")]
	[Arguments("CS0208", "Constraint")]
	[Arguments("CS0234", "AssemblyReference FrameworkLibrary TypeName PlayerType AnonymousType")]
	[Arguments("CS0246", "AssemblyReference FrameworkLibrary TypeName PlayerType AnonymousType")]
	[Arguments("CS0266", "TypeName TypeArgument Cast")]
	[Arguments("CS0304", "CreateInstance")]
	[Arguments("CS0470", "MissingMember")]
	[Arguments("CS0534", "MissingMember")]
	[Arguments("CS0535", "MissingMember")]
	[Arguments("CS0619", "Modifier")]
	[Arguments("CS0723", "TypeName")]
	[Arguments("CS1061", "TypeName ExtensionCall")]
	[Arguments("CS1503", "TypeName TypeArgument ArgumentCast")]
	[Arguments("CS7036", "BaseConstructor")]
	[Arguments("CS7069", "AssemblyReference")]
	[Arguments("CS8141", "TupleName")]
	[Arguments("CS8329", "Variable")]
	public async Task EachErrorHasItsGentleRepairs(string code, string names)
	{
		await Assert.That(string.Join(' ', ScriptRepairs.All.Where(repair => repair.Level < RepairLevel.Body && repair.Handles(code)).Select(repair => repair.Name))).IsEqualTo(names);
	}
}
