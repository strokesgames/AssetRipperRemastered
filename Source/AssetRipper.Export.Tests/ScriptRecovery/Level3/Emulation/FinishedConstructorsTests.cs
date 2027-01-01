using LibCpp2IL.BinaryStructures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks which static constructors have to run again.
/// </summary>
internal class FinishedConstructorsTests
{
	/// <summary>
	/// A static constructor that was started by one that fails has to run again. One from before does not.
	/// </summary>
	[Test]
	public async Task ConstructorsInsideOfAFailedOneRunAgain()
	{
		WitnessType earlier = Create("Earlier");
		WitnessType failed = Create("Failed");
		WitnessType inside = Create("Inside");
		FinishedConstructors finished = new();
		finished.Start(earlier);
		int start = finished.Start(failed);
		finished.Start(inside);
		WitnessType[] removed = finished.Undo(start);
		using (Assert.Multiple())
		{
			await Assert.That(removed).IsEquivalentTo([failed, inside]);
			await Assert.That(finished.Contains(earlier)).IsTrue();
			await Assert.That(finished.Contains(failed)).IsFalse();
			await Assert.That(finished.Contains(inside)).IsFalse();
		}
	}

	private static WitnessType Create(string name)
	{
		return new WitnessType(null!, Il2CppTypeEnum.IL2CPP_TYPE_CLASS, null, [], null, 0, name);
	}
}
