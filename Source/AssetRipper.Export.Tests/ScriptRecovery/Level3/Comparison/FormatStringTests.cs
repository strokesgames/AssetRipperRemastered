using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The parts of format strings.
/// </summary>
internal class FormatStringTests
{
	[Test]
	[Arguments("door", "door")]
	[Arguments("{0}", "|0|")]
	[Arguments("a{0}b{12:F2}c", "a|0|b|12:F2|c")]
	[Arguments("{1,5}{0}", "|1,5||0|")]
	[Arguments("{{{0}}}", "{|0|}")]
	[Arguments("", "")]
	public async Task TextsAndPlacesAreTakenApart(string text, string expected)
	{
		List<(string? Literal, int Number, string Format)>? parts = FormatString.Parse(text);

		await Assert.That(parts).IsNotNull();
		await Assert.That(string.Join('|', parts!.Select(p => p.Literal ?? $"{p.Number}{p.Format}"))).IsEqualTo(expected);
	}

	[Test]
	[Arguments("{")]
	[Arguments("}")]
	[Arguments("{a}")]
	[Arguments("{0")]
	[Arguments("{}")]
	[Arguments("{0{1}}")]
	public async Task SomethingElseIsRefused(string text)
	{
		await Assert.That(FormatString.Parse(text)).IsNull();
	}
}
