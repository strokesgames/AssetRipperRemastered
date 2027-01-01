using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Comparison;

/// <summary>
/// How names look in the source that C# does not allow.
/// </summary>
internal class SourceSpellingTests
{
	[Test]
	[Arguments("Run", "Run")]
	[Arguments("Run_2", "Run_2")]
	[Arguments("Run@Later", "Run_0040Later")]
	[Arguments("<Run>b__0", "_003CRun_003Eb__0")]
	[Arguments("2nd", "_2nd")]
	[Arguments("", "")]
	public async Task CharactersThatCSharpDoesNotKnowBecomeNumbers(string name, string expected)
	{
		await Assert.That(SourceSpelling.Escape(name)).IsEqualTo(expected);
	}
}
