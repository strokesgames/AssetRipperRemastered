using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Really runs the recovered bodies and the original ones with random values and compares what they do.
/// </summary>
/// <remarks>
/// The engine, its checker and <see cref="Level3Validation"/> all describe code with the same terms, so a wrong rule about terms could
/// deceive all three. Here the .NET runtime decides. Runs say nothing about a method that did not run, or about parts of it that never
/// ran. Such a method needs another witness: either the comparison with the original IL decides it, or somebody has read it. <c>ASSETRIPPER_RUNS</c> is the number of runs per method, and
/// <c>ASSETRIPPER_METHOD</c> is a part of the names of the methods to run.
/// </remarks>
internal class ExecutionValidation
{
	/// <summary>
	/// The bodies that are right although the original IL does something else, each with the reason.
	/// </summary>
	private static readonly Dictionary<string, string> KnownDifferences = new(StringComparer.Ordinal)
	{
		["System.Void Truth.Divisions::DivisionUnused(System.Int32, System.Int32)"] = "the native compiler removes a division whose result nobody uses, and its exception with it",
		["System.UInt32 Truth.Edges::CheckedUnsigned(System.Int32)"] = "IL2CPP makes no check for this conversion",
		["Truth.Casts+Square Truth.Edges::CastThenUse(Truth.Casts+Shape)"] = "IL2CPP checks the type where the result is used, which is after a call here",
		["System.Int32 Truth.Calls::CallHash()"] = "the number of an object is another one each time",
		["System.UInt32 Truth.Conversions::FloatToUnsigned(System.Single)"] = "no rule says what a negative number becomes. The recovered body has what the processor of the build does",
		["System.UInt64 Truth.Conversions::FloatToUnsignedLong(System.Single)"] = "no rule says what a negative number becomes. The recovered body has what the processor of the build does",
	};

	/// <summary>
	/// The bodies that neither the runs nor the comparison can decide, each with the reason why it is right.
	/// </summary>
	private static readonly Dictionary<string, string> ReviewedBodies = new(StringComparer.Ordinal)
	{
		["System.Int32 Truth.Oddities::CheckTooLate(Truth.Oddities)"] = "the original returns 5 for null, but only after it has read a field of it, which throws",
		["System.Int32 Truth.HardLoops::LoopInLoopCondition(System.Int32)"] = "the native compiler adds two numbers per round in the loop of the callee, and its test for a negative count is never true",
		["System.Void Truth.HardLoops::LoopUntilDone()"] = "it stores a flag that it has read once before the loop and that is always false behind it",
	};

	/// <summary>
	/// The recovered bodies do the same as the original ones with random values.
	/// </summary>
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task RecoveredBodiesRunLikeTheOriginalOnes()
	{
		GameBuild build = GameBuild.Load();
		BodyExecution execution = new(build.Model, build.OriginalFolder, int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_RUNS"), out int runs) ? runs : 100);
		foreach (AssemblyDefinition assembly in build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)))
		{
			execution.Run(assembly, Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD"));
		}

		List<string> notes = [];
		List<string> undecided = [];
		foreach ((MethodDefinition method, ExecutionVerdict verdict, string note) in execution.Unproven)
		{
			BodyComparison? comparison = build.FindOriginal(method) is { } original ? build.Compare(method, original, out _) : null;
			notes.Add($"{verdict}, comparison {comparison?.ToString() ?? "impossible"}: {method.FullName}: {note}");
			if (comparison is null or BodyComparison.Different or BodyComparison.Undecided)
			{
				undecided.Add(method.FullName);
			}
		}

		string summary = $"Unity {build.Version}, {execution.GetSummary()}, decided by nothing: {undecided.Count}";
		File.WriteAllLines(build.Output, [summary, .. execution.Different.Select(d => $"Different: {d.Key}: {d.Value}"), .. undecided.Select(m => $"Decided by nothing: {m}"), .. notes, .. execution.Slowest.Select(s => $"{s.Time.TotalSeconds:F1} s: {s.Method}")]);
		TestContext.Current?.Output.WriteLine(summary);
		using (Assert.Multiple())
		{
			await Assert.That(execution.Different.Keys.Except(KnownDifferences.Keys)).IsEmpty();
			string name = ReviewedBody.GetBuildName(build.Version, build.IsWindows);
			await Assert.That(undecided.Except(ReviewedBodies.Keys).Except(Level3Validation.ReviewedBodies.Where(b => b.Builds.Contains(name)).Select(b => b.Method))).IsEmpty();
			await Assert.That(execution.Results.GetValueOrDefault(ExecutionVerdict.TheSame)).IsGreaterThan(0);
		}
	}

	/// <summary>
	/// The same for every value of the argument, in the methods that only calculate one number from another.
	/// </summary>
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task NumbersAreTheSameForAllValues()
	{
		GameBuild build = GameBuild.Load();
		List<string> different = [];
		List<string> same = [];
		foreach (MethodDefinition method in build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)).SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			// What the comparison of the bodies has decided needs no values.
			if (Level3OutputFormat.TryGetRecoveredBody(method, out _) && build.FindOriginal(method) is { } original
				&& NumberFunctionComparison.IsNumberFunction(method, original) && NumberFunctionComparison.IsNumberFunction(method, method.CilMethodBody!)
				&& build.Compare(method, original, out _) is BodyComparison.Undecided)
			{
				long? value = NumberFunctionComparison.FindDifference(method, original, method.CilMethodBody!);
				(value is null ? same : different).Add(value is null ? method.FullName : $"{method.FullName}: {value}");
			}
		}

		string summary = $"Unity {build.Version}: {same.Count} functions the same for all values, {different.Count} different";
		File.WriteAllLines(build.Output, [summary, .. different.Select(d => $"Different: {d}"), .. same.Select(s => $"Same: {s}")]);
		TestContext.Current?.Output.WriteLine(summary);
		await Assert.That(different.Where(d => !KnownDifferences.Keys.Any(k => d.StartsWith(k, StringComparison.Ordinal)))).IsEmpty();
	}
}
