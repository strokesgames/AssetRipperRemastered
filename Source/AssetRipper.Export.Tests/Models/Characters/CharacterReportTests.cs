using AssetRipper.Export.Modules.Models.Characters;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// The log lines about everything that is not in a file as it is in the game.
/// </summary>
internal class CharacterReportTests
{
	[Test]
	public async Task EveryReasonHasItsOwnLineWithANumber()
	{
		CharacterReport report = new();
		report.Add(CharacterFinding.LeftOutClip, "Fly", "it moves nothing in this file");
		report.Add(CharacterFinding.RigidMesh, "Hat", "it has no bones");
		for (int i = 0; i < 7; i++)
		{
			report.Add(CharacterFinding.RigidMesh, $"Body{i}", "a bind matrix cannot be inverted");
		}

		using (Assert.Multiple())
		{
			await Assert.That(report.GetCount(CharacterFinding.RigidMesh)).IsEqualTo(8);
			await Assert.That(report.GetCount(CharacterFinding.StillObject)).IsEqualTo(0);
			await Assert.That(string.Join('\n', report.GetLines())).IsEqualTo("""
				7 skinned meshes have no skeleton because a bind matrix cannot be inverted: Body0, Body1, Body2, Body3, Body4 and 2 more
				1 skinned mesh has no skeleton because it has no bones: Hat
				1 clip is left out because it moves nothing in this file: Fly
				""".ReplaceLineEndings("\n"));
		}
	}

	[Test]
	public async Task EveryNameIsListedOnce()
	{
		CharacterReport report = new();
		foreach (string name in (string[])["Lamp", "Lamp", "Chair", "Lamp"])
		{
			report.Add(CharacterFinding.SharedClips, name, "of a test");
		}

		await Assert.That(report.GetLines().Single()).IsEqualTo("4 animated objects have no animations of their own because of a test: Lamp, Chair");
	}

	[Test]
	public async Task EveryFindingHasAText()
	{
		CharacterReport report = new();
		foreach (CharacterFinding finding in Enum.GetValues<CharacterFinding>())
		{
			report.Add(finding, "Name", "of a test");
		}

		await Assert.That(report.GetLines().Distinct(StringComparer.Ordinal).Count()).IsEqualTo(Enum.GetValues<CharacterFinding>().Length);
	}
}
