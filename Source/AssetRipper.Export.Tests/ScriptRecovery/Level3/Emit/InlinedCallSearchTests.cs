using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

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

	/// <summary>
	/// The search looks at the second block only. A change of the first one makes no difference unless it leads somewhere else then.
	/// </summary>
	[Test]
	public async Task APlaceWithoutARegionIsLookedAtAgainIfItsBlocksChange()
	{
		HiddenMember place = new(1, 0, fixture.Game.Unit, null);
		ManagedMethod target = fixture.Game.FindMethod("Unit", "GetHealth");
		TermFactory terms = EmissionFixture.Lift(target, (t, r) => t.Constant(1, 32)).Terms;
		LiftedMethod method = Create(CreateBlock(0, BlockExit.Jump(new BlockEdge(1, []))), CreateBlock(1, BlockExit.Return(null)), CreateBlock(2, BlockExit.Return(null)));
		int count = 0;

		using (Assert.Multiple())
		{
			await Assert.That(CountAfter(method)).IsEqualTo(1);
			await Assert.That(CountAfter(method)).IsEqualTo(1);
			await Assert.That(CountAfter(Change(0, BlockExit.Jump(new BlockEdge(1, []))))).IsEqualTo(1);
			await Assert.That(CountAfter(Change(0, BlockExit.Jump(new BlockEdge(2, []))))).IsEqualTo(2);
			await Assert.That(CountAfter(method)).IsEqualTo(3);
			await Assert.That(CountAfter(Change(1, BlockExit.Return(null)))).IsEqualTo(4);
		}

		int CountAfter(LiftedMethod changed)
		{
			search.GetRegion(changed, place, reads =>
			{
				count++;
				reads.Get(1);
				return null;
			});
			return count;
		}

		LiftedMethod Change(int index, BlockExit exit)
		{
			return Create([.. method.Blocks.SetItem(index, CreateBlock(index, exit))]);
		}

		LiftedMethod Create(params LiftedBlock[] blocks)
		{
			return new LiftedMethod(target, terms, [], [.. blocks]);
		}
	}

	private static LiftedBlock CreateBlock(int index, BlockExit exit)
	{
		return new LiftedBlock(index, 0, [], [], [], [], exit);
	}

	private static LiftedBlock CreateBlock()
	{
		return new LiftedBlock(0, 0, [], [], [], [], BlockExit.Return(null));
	}
}
