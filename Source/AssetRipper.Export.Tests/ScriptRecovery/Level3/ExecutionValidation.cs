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
	internal static readonly Dictionary<string, string> KnownDifferences = new(StringComparer.Ordinal)
	{
		["System.Void Truth.Divisions::DivisionUnused(System.Int32, System.Int32)"] = "the native compiler removes a division whose result nobody uses, and its exception with it",
		["System.UInt32 Truth.Edges::CheckedUnsigned(System.Int32)"] = "IL2CPP makes no check for this conversion",
		["Truth.Casts+Square Truth.Edges::CastThenUse(Truth.Casts+Shape)"] = "IL2CPP checks the type where the result is used, which is after a call here",
		["System.Int32 Truth.Calls::CallHash()"] = "the number of an object is another one each time",
		["System.UInt32 Truth.Conversions::FloatToUnsigned(System.Single)"] = "no rule says what a negative number becomes. The recovered body has what the processor of the build does",
		["System.UInt64 Truth.Conversions::FloatToUnsignedLong(System.Single)"] = "no rule says what a negative number becomes. The recovered body has what the processor of the build does",
		["System.Int32 Truth.Filters::BehindFinally(System.Int32)"] = "IL2CPP runs the finally block inside first and asks the condition of the catch then. The runtime of the test does it the other way round",
		["System.Boolean Truth.TruthCoroutines+<LambdaInLoop>d__29::MoveNext()"] = "the finished body does not forget the object with the variables, because the source has no statement for that. Nothing uses it any more then",
	};

	private const string NoException = "the part that never runs is the answer of a filter for a thrown object that is no exception";
	private const string QuietHandler = "nothing in the block ever throws, and the handler does what the original does on the way out";

	/// <summary>
	/// The same for builds for ARM64 only.
	/// </summary>
	private static readonly Dictionary<string, string> KnownArm64Differences = new(StringComparer.Ordinal)
	{
		["System.Void Corpus.Core.InventoryEntry::set_Weight(System.Single)"] = "the native compiler uses an instruction for Mathf.Max(0, x) that makes 0 of -0. The recovered body does the same",
		["System.Int16 Truth.Conversions::FloatToShort(System.Single)"] = "IL2CPP makes 0 of infinity for a short on ARM64, and this runtime makes the largest number of it",
	};

	/// <summary>
	/// The bodies that neither the runs nor the comparison can decide, each with the reason why it is right.
	/// </summary>
	private static readonly Dictionary<string, string> ReviewedBodies = new(StringComparer.Ordinal)
	{
		["System.Int32 Truth.Handlers::CatchFilter(System.String)"] = "the original has an exception filter, and IL2CPP makes a catch block with a test of it. The runs are the same, and the comparison does not know filters",
		["System.Int32 Truth.Oddities::CheckTooLate(Truth.Oddities)"] = "the original returns 5 for null, but only after it has read a field of it, which throws",
		["System.Int32 Truth.HardLoops::LoopInLoopCondition(System.Int32)"] = "the native compiler adds two numbers per round in the loop of the callee, and its test for a negative count is never true",
		["System.Int32 Truth.HardLoops::TwoExits(System.Int32)"] = "the question for 1 is always answered with yes, so the round with 11 never comes. It tests for 11 instead of more than 10, which is the first such number",
		["System.Int32 Truth.HardLoops::WhileBoth(System.Int32, System.Int32)"] = "after the smaller number is taken from the larger one, the rest is never less than 1",
		["System.Boolean Truth.Loops::ReturnBoolInside(System.Int32)"] = "the question for 0 is always answered with no. Behind the loop it compares the counter with the limit, which says whether the loop ended early",
		["System.Void Truth.Loops::NestedOuterExit(System.Int32)"] = "the question for 1 is always answered with yes, so more than one outer round never comes. The rounds are counted right",
		["System.Int32 Truth.Loops::MaxOf(System.Int32)"] = "each number is larger than the one before, so the old maximum never stays",
		["System.Int32 Truth.Loops::Product(System.Int32)"] = "it multiplies four numbers per round and chooses those of the last round. Two of the choices always go the same way",
		["System.Int32 Truth.Switches::InLoop(System.Int32)"] = "the question for 0 is always answered with no, so the state is never 1, 3 or 4. The states follow each other as in the source",
		["System.Int32 Truth.HardSwitches::TableLong(System.Int64)"] = "it first tests whether the number is less than 5 without a sign, and then the cases one by one. The compiler of the original never uses its first case for them",
		["System.Void Corpus.GameController::FixedUpdate()"] = "a position becomes a Vector2 with a constructor and not with the conversion of Vector3, and the rays of random values hit nothing",
		["System.Void Truth.HardLoops::LoopUntilDone()"] = "it stores a flag that it has read once before the loop and that is always false behind it",
		["System.Int32 Truth.Filters::OfLocal(System.Int32, System.Int32)"] = NoException,
		["System.Int32 Truth.Filters::WithEffect(System.Int32)"] = NoException,
		["System.Int32 Truth.Filters::NullOrText(System.Int32)"] = NoException,
		["System.Int32 Truth.Filters::InLoop(System.Int32)"] = NoException,
		["System.String Truth.Walks::FindKey(System.Int32)"] = QuietHandler,
		["System.Void Truth.Yields+<OverBoth>d__11::System.IDisposable.Dispose()"] = QuietHandler,
		["System.Void Truth.Yields+<TwoFinallys>d__16::System.IDisposable.Dispose()"] = QuietHandler,
		["System.Boolean Truth.Yields+<Tree>d__20::MoveNext()"] = "the handler cleans up in the states 2 and -3 and does nothing in any other one, as Dispose of the original does. The runs have no exception in another state",
		["System.Boolean Truth.Yields+<FinallyAndBreak>d__15::MoveNext()"] = "the handler cleans up in the states -3, 1 and 2, as Dispose of the original does. On ARM64 that is one test of a bit. The runs have no exception",
		["System.Void Truth.Asyncs+<InLoop>d__6::MoveNext()"] = "on ARM64 it reads the counter and the old sum at once, from a copy of the state machine. Nothing changes them in between",
		["System.Int32 Truth.Borders::BreakAndContinue(System.Int32)"] = "the second round always throws, so the ones after it never come. Every way out of a round adds the counter to the mark, and only a number above 20 ends the loop",
		["System.Int32 Truth.Borders::CastEach(System.Collections.IEnumerable)"] = "the sum is never above 50, because hardly any random object is a Borders. It ends the loop for 51 and more, after it has cleaned up",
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
		BodyExecution execution = new(build.Model, build.OriginalFolder, int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_RUNS"), out int runs) ? runs : 100, TimeSpan.FromSeconds(10));
		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD");
		foreach (AssemblyDefinition assembly in build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)))
		{
			execution.Run(assembly, m => Level3OutputFormat.TryGetRecoveredBody(m, out _) && (filter is null || m.FullName.Contains(filter, StringComparison.Ordinal)) ? m.CilMethodBody : null);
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
			await Assert.That(execution.Different.Keys.Except(KnownDifferences.Keys).Except(build.IsArm64 ? KnownArm64Differences.Keys : [])).IsEmpty();
			string name = ReviewedBody.GetBuildName(build.Version, build.IsWindows, build.IsArm64);
			await Assert.That(undecided.Except(ReviewedBodies.Keys).Except(Level3Validation.ReviewedBodies.Where(b => b.Builds.Contains(name)).Select(b => b.Method))).IsEmpty();
			await Assert.That(execution.Results.GetValueOrDefault(ExecutionVerdict.TheSame)).IsGreaterThan(0);
		}
	}
}
