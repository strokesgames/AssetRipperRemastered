using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class StructureRuleTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task AMemberOfAStructureIsItsLeaf()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term point = factory.Aggregate(game.Point, [x, y]);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Member(point, 0, game.Int32)).IsSameReferenceAs(x);
			await Assert.That(factory.Member(point, 1, game.Int32)).IsSameReferenceAs(y);
			await Assert.That(point.Width).IsEqualTo(0);
		}
	}

	[Test]
	public async Task AStructureOfAllMembersIsTheStructure()
	{
		// Native code passes a structure on register by register, and IL passes it as a whole.
		Term argument = factory.Argument(1, game.Point);
		Term x = factory.Member(argument, 0, game.Int32);
		Term y = factory.Member(argument, 1, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Aggregate(game.Point, [x, y])).IsSameReferenceAs(argument);
			await Assert.That(factory.Aggregate(game.Point, [y, x]).Kind).IsEqualTo(TermKind.Aggregate);
			await Assert.That(factory.Aggregate(game.Point, [x, factory.Int32(0)]).Kind).IsEqualTo(TermKind.Aggregate);
			await Assert.That(factory.Aggregate(game.FindType("Overlay"), [x, y]).Kind).IsEqualTo(TermKind.Aggregate).Because("the type differs");
		}
	}
}
