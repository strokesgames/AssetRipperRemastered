using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

internal class InlinedCallSearchTests
{
	private readonly EmissionFixture fixture = new();
	private readonly InlinedCallSearch search = new(new HashSet<ManagedMethod>());

	/// <summary>
	/// A block that was changed is another object, and then everything in it can be different.
	/// </summary>
	[Test]
	public async Task APlaceIsLookedAtOnceForEachBlock()
	{
		HiddenMember place = new(0, 1, fixture.Game.Unit, null);
		LiftedBlock block = CreateBlock();
		int count = 0;
		InlinedCode? Find()
		{
			count++;
			return null;
		}
		search.GetCode(block, place, Find);
		search.GetCode(block, new HiddenMember(0, 1, fixture.Game.Unit, null), Find);
		int same = count;
		search.GetCode(block, place with { Effect = 2 }, Find);
		int otherPlace = count;
		search.GetCode(CreateBlock(), place, Find);

		using (Assert.Multiple())
		{
			await Assert.That(same).IsEqualTo(1).Because("nothing found is an answer, too");
			await Assert.That(otherPlace).IsEqualTo(2);
			await Assert.That(count).IsEqualTo(3);
		}
	}

	[Test]
	public async Task AMethodIsRestoredOnce()
	{
		LiftedMethod method = EmissionFixture.Lift(fixture.Game.FindMethod("Unit", "GetHealth"), (t, r) => t.Constant(1, 32));
		LiftedMethod changed = EmissionFixture.Lift(method.Method, (t, r) => t.Constant(2, 32));

		using (Assert.Multiple())
		{
			await Assert.That(search.GetRestored(method, () => changed)).IsSameReferenceAs(changed);
			await Assert.That(search.GetRestored(method, () => method)).IsSameReferenceAs(changed);
			await Assert.That(search.GetRestored(changed, () => changed)).IsSameReferenceAs(changed);
		}
	}

	private static LiftedBlock CreateBlock()
	{
		return new LiftedBlock(0, 0, [], [], [], [], BlockExit.Return(null));
	}
}
