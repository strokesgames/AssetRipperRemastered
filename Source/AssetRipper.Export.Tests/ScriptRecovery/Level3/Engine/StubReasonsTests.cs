using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class StubReasonsTests
{
	[Test]
	public async Task EveryReasonHasItsOwnText()
	{
		string[] texts = [.. Enum.GetValues<StubReason>().Select(StubReasons.GetText)];

		using (Assert.Multiple())
		{
			await Assert.That(texts.Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(texts.Length);
			await Assert.That(texts.All(t => t.Length > 0 && !t.Contains(':'))).IsTrue().Because("the detail comes after a colon");
		}
	}

	[Test]
	public async Task EveryObligationHasItsOwnText()
	{
		string[] texts = [.. Enum.GetValues<ProofObligation>().Select(ProofObligations.GetText)];

		await Assert.That(texts.Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(texts.Length);
	}

	[Test]
	public async Task TheMessageNamesTheReasonAndTheDetail()
	{
		using (Assert.Multiple())
		{
			await Assert.That(new StubException(StubReason.UnsupportedInstruction, "Cpuid").Message).IsEqualTo("unsupported instruction: Cpuid");
			await Assert.That(new StubException(StubReason.Loop).Message).IsEqualTo("unsupported loop");
		}
	}
}
