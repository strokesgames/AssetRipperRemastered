using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Compares what the lifter makes of the samples with their hand-written meaning.
/// </summary>
internal class SampleLiftingTests
{
	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task EverySampleHasItsMeaning(NativePlatform platform)
	{
		LifterHarness harness = new(platform);

		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(harness.Game))
			{
				LiftedMethod actual = harness.Lift(sample.Method);
				LiftedMethod expected = sample.Lift(harness.Terms);

				await Assert.That(LiftedMethodValidator.FindProblem(actual)).IsNull().Because(sample.ToString());
				await Assert.That(actual.Blocks.Length).IsEqualTo(1);
				await Assert.That(Describe(actual)).IsEqualTo(Describe(expected)).Because(sample.ToString());
				await Assert.That(AreSame(actual.Blocks[0], expected.Blocks[0])).IsTrue().Because(sample.ToString());
			}
		}
	}

	[Test]
	public async Task LiftingTwiceGivesTheSame()
	{
		LifterHarness harness = new(NativePlatform.Windows);

		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(harness.Game))
			{
				harness.Terms = new(EngineLimits.Default);
				string first = Describe(harness.Lift(sample.Method));
				int count = harness.Terms.Count;
				harness.Terms = new(EngineLimits.Default);

				await Assert.That(Describe(harness.Lift(sample.Method))).IsEqualTo(first);
				await Assert.That(harness.Terms.Count).IsEqualTo(count);
			}
		}
	}

	private static bool AreSame(LiftedBlock a, LiftedBlock b)
	{
		return a.Effects.Length == b.Effects.Length
			&& a.Effects.Zip(b.Effects, (x, y) => x.IsSameAs(y)).All(s => s)
			&& a.Exit.Kind == b.Exit.Kind
			&& a.Exit.Value == b.Exit.Value
			&& a.KnownNonNull.SequenceEqual(b.KnownNonNull)
			&& a.InitializedClasses.SequenceEqual(b.InitializedClasses);
	}

	private static string Describe(LiftedMethod method)
	{
		return string.Join("; ", method.Blocks[0].Effects.Select(e => e.ToString()).Append($"{method.Blocks[0].Exit.Kind} {method.Blocks[0].Exit.Value}"));
	}
}
