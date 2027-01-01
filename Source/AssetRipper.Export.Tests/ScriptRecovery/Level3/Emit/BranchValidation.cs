using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Reads the original methods of a build, generates each one again and lets the checker compare.
/// </summary>
/// <remarks>
/// Original IL has far more kinds of branches and loops than anybody would write by hand for a test, and it needs no machine code.
/// </remarks>
internal class BranchValidation
{
	private const string Requirements = "Needs assemblies. Set ASSETRIPPER_MONO_MANAGED (the Managed folder of a Mono build).";
	private const int MaximumExamples = 60;

	[Test]
	[Explicit]
	public async Task EveryGeneratedBodyWithBranchesIsProven()
	{
		string? folder = Environment.GetEnvironmentVariable("ASSETRIPPER_MONO_MANAGED");
		Skip.Unless(!string.IsNullOrEmpty(folder), Requirements);
		ManagedFolder build = new(folder!);
		MetadataLayout layout = new(build.Model);
		AccessRules access = new(build.Model);
		FixedSummaries summaries = new();
		BodyGenerator generator = new(new BodyPlanner(build.Model, access, summaries), new IlWriter(build.Model, access));
		BodyChecker checker = new(build.Model, layout, access, summaries);
		int proven = 0;
		ConcurrentDictionary<string, int> reasons = new(StringComparer.Ordinal);
		ConcurrentBag<string> problems = [];

		Parallel.ForEach(build.Modules.SelectMany(build.GetMethods).ToArray(), method =>
		{
			if (TryLift(build.Model, layout, method) is not { Blocks.Length: > 1 } lifted || LiftedMethodValidator.FindProblem(lifted) is not null)
			{
				return;
			}
			try
			{
				CheckResult result = checker.Check(lifted, generator.Generate(lifted));
				if (result.IsAccepted)
				{
					Interlocked.Increment(ref proven);
				}
				else
				{
					problems.Add($"{method}: {result.Obligation} {result.Detail}");
				}
			}
			catch (StubException exception)
			{
				reasons.AddOrUpdate(exception.Reason.ToString(), 1, (_, count) => count + 1);
			}
		});

		TestContext.Current?.Output.WriteLine($"{proven} methods with branches are proven\n{string.Join('\n', reasons.OrderByDescending(r => r.Value).Select(r => $"{r.Value,7} {r.Key}"))}");
		TestContext.Current?.Output.WriteLine(string.Join('\n', problems.Order(StringComparer.Ordinal).Take(MaximumExamples)));
		using (Assert.Multiple())
		{
			await Assert.That(problems).IsEmpty();
			await Assert.That(proven).IsGreaterThan(0);
		}
	}

	private static LiftedMethod? TryLift(ManagedModel model, MetadataLayout layout, ManagedMethod method)
	{
		try
		{
			return OriginalCodeLifter.Lift(model, layout, method, method.Definition.CilMethodBody!, new TermFactory(EngineLimits.Default));
		}
		catch (Exception exception) when (exception is NotSupportedException or IlEvaluationException or StubException or ArgumentException)
		{
			// Not every instruction and not every generic type can be read.
			return null;
		}
	}
}
