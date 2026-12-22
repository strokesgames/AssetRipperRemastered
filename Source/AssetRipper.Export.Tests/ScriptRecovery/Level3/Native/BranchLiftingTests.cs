using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Compares what the lifter makes of the samples with branches with their hand-written meaning.
/// </summary>
internal class BranchLiftingTests
{
	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task EverySampleHasItsMeaning(NativePlatform platform)
	{
		LifterHarness harness = new(platform);

		using (Assert.Multiple())
		{
			foreach (BranchingMethod sample in BranchingMethods.GetAll(harness.Game))
			{
				LiftedMethod actual = harness.Lift(sample.Sample.Method);
				LiftedMethod expected = sample.Sample.Lift(harness.Terms);

				await Assert.That(LiftedMethodValidator.FindProblem(actual)).IsNull().Because(sample.Sample.Method.ToString());
				await Assert.That(LiftedMethodText.Create(actual)).IsEqualTo(LiftedMethodText.Create(expected)).Because(sample.Sample.Method.ToString());
				await Assert.That(AreSame(actual, expected)).IsTrue().Because(sample.Sample.Method.ToString());
			}
		}
	}

	private static bool AreSame(LiftedMethod a, LiftedMethod b)
	{
		return a.Blocks.Length == b.Blocks.Length && a.Blocks.Zip(b.Blocks, AreSame).All(s => s);
	}

	private static bool AreSame(LiftedBlock a, LiftedBlock b)
	{
		return a.Parameters.SequenceEqual(b.Parameters)
			&& a.KnownNonNull.SequenceEqual(b.KnownNonNull)
			&& a.InitializedClasses.SequenceEqual(b.InitializedClasses)
			&& a.Effects.Length == b.Effects.Length
			&& a.Effects.Zip(b.Effects, (x, y) => x.IsSameAs(y)).All(s => s)
			&& a.Exit.Kind == b.Exit.Kind
			&& a.Exit.Value == b.Exit.Value
			&& a.Exit.Edges.Zip(b.Exit.Edges, (x, y) => x.Target == y.Target && x.Arguments.SequenceEqual(y.Arguments)).All(s => s);
	}
}
