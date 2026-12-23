using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Tests for the arguments that the code of a caller shows.
/// </summary>
internal class ArgumentFinderTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	/// <summary>
	/// A copy with another argument must not change what the first one knows.
	/// </summary>
	[Test]
	public async Task ACopyCanHaveNullForOneArgument()
	{
		CalleeMeaning callee = new(EmissionFixture.Lift(fixture.Game.FindMethod("Unit", "GetHealth"), (t, r) => t.Constant(1, 32)));
		Term unit = terms.Argument(3, fixture.Game.Unit);
		ArgumentFinder finder = new(terms, callee);
		finder.Set(0, unit);
		ArgumentFinder changed = finder.CloneWithNull(0);

		using (Assert.Multiple())
		{
			await Assert.That(finder.Arguments.Length).IsEqualTo(1);
			await Assert.That(finder.Arguments[0]).IsSameReferenceAs(unit);
			await Assert.That(finder.HasConstant(0b1UL)).IsFalse();
			await Assert.That(changed.IsComplete).IsTrue();
			await Assert.That(changed.Arguments[0]).IsSameReferenceAs(terms.Null());
			await Assert.That(changed.HasConstant(0b1UL)).IsTrue();
			await Assert.That(changed.HasConstant(0b10UL)).IsFalse();
		}
	}
}
