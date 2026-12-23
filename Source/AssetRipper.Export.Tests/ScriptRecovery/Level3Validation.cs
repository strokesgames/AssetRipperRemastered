using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Text;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Compares the method bodies Level 3 recovers from an IL2CPP build with the original IL of the same project.
/// </summary>
/// <remarks>
/// Bodies are compared by what they do and not by their instructions, because a native compiler puts small methods into their callers
/// and computes constants. No body may be different, and a body that cannot be decided must be on the list below.
/// </remarks>
internal class Level3Validation
{
	private const string DivisionByConstant = "the native compiler divides by a constant with a multiplication and a shift, and the numbers are the right ones for this constant";
	private const string CaseSearch = "the native compiler finds the case with a comparison in the middle, and the comparison follows ways that no number can take";
	private const string OverlappingFields = "it makes a Color of a Color32, whose fields overlap, so terms cannot hold it. The numbers are those of the source, divided by 255";

	/// <summary>
	/// The recovered methods that the comparison cannot decide.
	/// </summary>
	internal static readonly ReviewedBody[] ReviewedBodies =
	[
		new("System.Void TMPro.Examples.Benchmark02::Start()", OverlappingFields, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.Benchmark03::Start()", OverlappingFields, "2022.3.62f3 Windows"),
		new("System.Void TMPro.Examples.TextMeshSpawner::Start()", OverlappingFields, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.TextMeshProFloatingText::Start()", OverlappingFields, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.TMP_ExampleScript_01::Update()", DivisionByConstant, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Char TMPro.TMP_DigitValidator::Validate(System.String&, System.Int32&, System.Char)", "the native compiler tests with one subtraction and one unsigned comparison whether a character is a digit", "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.String Corpus.Core.MathUtil::Classify(System.Int32)", DivisionByConstant, "2022.3.62f3 Windows"),
		new("System.Int32 Corpus.Core.MathUtil::CollatzSteps(System.Int32)", "half of a number that is known to be even is a shift, and the number of rounds is tested before it is increased", "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Int32 Corpus.Core.MathUtil::Clamp(System.Int32, System.Int32, System.Int32)", "a number that is neither less nor greater than the limit is the limit", "6000.0.79f1", "6000.3.1f1", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.Benchmark04::Start()", DivisionByConstant, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Boolean TMPro.Examples.Benchmark01+<Start>d__10::MoveNext()", DivisionByConstant, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows"),
		new("System.Boolean TMPro.Examples.Benchmark01_UGUI+<Start>d__10::MoveNext()", DivisionByConstant, "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows"),
		new("System.Void Corpus.GameController::Update()", "it reads the number of the layer mask through a property, where the original has a conversion that the comparison does not look into", "2022.3.62f3 Windows"),
		new("System.Void Corpus.GameController::FixedUpdate()", "it has the conversion from Vector3 to Vector2, which takes x and y, as a constructor that the comparison does not look into", "6000.3.1f1", "6000.3.1f1 ARM64"),
		new("System.Void Corpus.GameController::LateUpdate()", "it has the sum, the difference and the product of Vector3.Lerp as operators, which the original does not call", "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.CameraController::LateUpdate()", "it has the sums of two positions with a constructor that the comparison does not look into", "2021.3.58f1", "2022.3.62f3", "6000.0.79f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64"),
		new("Corpus.Core.Pool`1<!0> Corpus.Core.Pool`1::Create(System.Int32)", "the native compiler counts the rounds down to 0 instead of up to the number", "2022.3.62f3", "6000.0.79f1", "6000.3.1f1", "2022.3.62f3 ARM64"),
		new("System.Void Corpus.Core.Inventory::OnValidate()", "a number that is less than 2 and not less than 1 is 1", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Boolean Corpus.AsyncLoader::TryGetStatus(System.String&, System.Int32&)", "two stores through references to different types can come in any order", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.CameraController::GetPlayerInput()", "it has more paths than the comparison can follow, because Mathf.Clamp was put into it four times. It does the same with random input", "2022.3.62f3 Windows"),
		new("System.Void TMPro.Examples.TMP_FrameRateCounter::Set_FrameCounter_Position(TMPro.Examples.TMP_FrameRateCounter+FpsCounterAnchorPositions)", "it has the default value for new Vector2(0, 0), whose constructor the comparison does not look into", "2021.3.58f1", "2022.3.62f3", "2022.3.62f3 Windows", "6000.0.79f1", "6000.3.1f1", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64", "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.TMP_UiFrameRateCounter::Set_FrameCounter_Position(TMPro.Examples.TMP_UiFrameRateCounter+FpsCounterAnchorPositions)", CaseSearch, "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void TMPro.Examples.TMPro_InstructionOverlay::Set_FrameCounter_Position(TMPro.Examples.TMPro_InstructionOverlay+FpsCounterAnchorPositions)", CaseSearch, "6000.0.79f1 ARM64", "6000.3.1f1 ARM64"),
		new("System.Void Corpus.Core.InventoryEntry::set_Weight(System.Single)", "the native compiler uses an instruction for Mathf.Max(0, x) that makes 0 of -0, and the recovered body does the same", "2021.3.58f1 ARM64", "2022.3.62f3 ARM64"),
	];

	/// <summary>
	/// The number of recovered methods of each corpus build. It may only grow.
	/// </summary>
	private static readonly Dictionary<(string Version, bool IsWindows), int> ExpectedCounts = new()
	{
		[("2021.3.58f1", false)] = 424,
		[("2022.3.62f3", false)] = 433,
		[("2022.3.62f3", true)] = 427,
		[("6000.0.79f1", false)] = 421,
		[("6000.3.1f1", false)] = 368,
	};

	/// <summary>
	/// The same for the builds for ARM64.
	/// </summary>
	private static readonly Dictionary<string, int> ExpectedArm64Counts = new()
	{
		["2021.3.58f1"] = 450,
		["2022.3.62f3"] = 462,
		["6000.0.79f1"] = 451,
		["6000.3.1f1"] = 398,
	};

	[Test]
	[Explicit]
	// Cpp2IlApi keeps the loaded game in static state, so this does not run alongside other tests that load one.
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task RecoveredBodiesDoWhatTheOriginalOnesDo()
	{
		GameBuild build = GameBuild.Load();
		Level3RecoveryReport report = build.Report;
		StringBuilder details = new();
		SortedDictionary<string, SortedDictionary<string, int>> byPattern = new(StringComparer.Ordinal);
		ComparisonGate gate = new();
		MethodDefinition[] methods = [.. build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)).SelectMany(GetMethods)];
		bool isSample = methods.Any(m => m.DeclaringType?.Namespace == SampleScripts.Namespace);
		int withHandler = 0;
		List<string> withoutHandler = [];
		foreach (MethodDefinition method in methods)
		{
			CilMethodBody? original = build.FindOriginal(method);
			if (!Level3OutputFormat.TryGetRecoveredBody(method, out Level3OutputFormat.RecoveredBody? body))
			{
				if (method.CilMethodBody is not null && original is { Instructions.Count: <= 3 })
				{
					details.AppendLine($"STUBBED SIMPLE {method.FullName}: {Describe(original)}");
				}
				continue;
			}
			if (original is null)
			{
				Count(body.Pattern, "not in the original build");
				details.AppendLine($"NOT IN THE ORIGINAL BUILD {method.FullName}");
				continue;
			}
			BodyComparison result = build.Compare(method, original, out string? detail);
			if (original.ExceptionHandlers.Count > 0)
			{
				withHandler++;
				if (method.CilMethodBody!.ExceptionHandlers.Count == 0 && result is not (BodyComparison.Identical or BodyComparison.Equivalent))
				{
					// Nothing that the code can reach shows a handler, so a body without it would look right and be wrong. The comparison lets
					// everything throw that can, so it is only right without another reason if the two are the same then.
					withoutHandler.Add(Level3OutputFormat.Describe(method));
					details.AppendLine($"WITHOUT ITS HANDLER {method.FullName}");
				}
			}
			Count(body.Pattern, result.ToString().ToLowerInvariant());
			gate.Add(method.FullName, result, detail);
			if (result is BodyComparison.Different or BodyComparison.Undecided)
			{
				details.AppendLine($"{result.ToString().ToUpperInvariant()} [{body.Pattern}] {method.FullName}: {detail}");
				details.AppendLine($"    original:  {Describe(original)}");
				details.AppendLine($"    recovered: {Describe(method.CilMethodBody!)}");
			}
		}

		StringBuilder summary = new();
		summary.AppendLine($"Unity {build.Version}: {string.Join(", ", report.MethodsByConfidence.Select(p => $"{p.Key} {p.Value}"))}");
		foreach ((string pattern, SortedDictionary<string, int> results) in byPattern)
		{
			summary.AppendLine($"  {pattern}: {string.Join(", ", results.Select(r => $"{r.Key} {r.Value}"))}");
		}
		foreach ((string reason, int count) in report.StubsByReason.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
		{
			summary.AppendLine($"  stub reason: {reason}: {count}");
		}
		report.RefusedBodies.ForEach(r => details.AppendLine($"REFUSED {r.Method}: {r.Reason}"));
		foreach ((string method, string reason) in report.RejectedMethods.Where(m => m.Method.Contains("Level3Torture", StringComparison.Ordinal)))
		{
			details.AppendLine($"TORTURE STUB {method}: {reason}");
		}
		foreach ((string method, string pattern, RecoveryConfidence confidence) in report.RecoveredMethods.Where(m => m.Method.Contains("Level3Torture", StringComparison.Ordinal)))
		{
			details.AppendLine($"TORTURE RECOVERED {method}: {pattern} ({confidence})");
		}
		File.WriteAllText(build.Output, summary + Environment.NewLine + details);
		TestContext.Current?.Output.WriteLine(summary.ToString());

		using (Assert.Multiple())
		{
			await Assert.That(report.EngineAvailable).IsTrue().Because(report.EngineNote ?? "");
			string name = ReviewedBody.GetBuildName(build.Version, build.IsWindows, build.IsArm64);
			if (isSample)
			{
				// ExecutionValidation runs the bodies that are undecided here.
				await Assert.That(gate.DifferentMethods.Except(SampleScripts.KnownDifferences.Keys)).IsEmpty();
			}
			else
			{
				await Assert.That(gate.FindProblems(ReviewedBodies.Where(b => b.Builds.Contains(name)).Select(b => b.Method))).IsEmpty();
				await Assert.That(report.RefusedBodies).IsEmpty().Because("a body of the pattern matcher that is refused is a body that was recovered before");
			}
			int expectedCount = isSample ? SampleScripts.ExpectedCounts.GetValueOrDefault(name)
				: build.IsArm64 ? ExpectedArm64Counts.GetValueOrDefault(build.Version) : ExpectedCounts.GetValueOrDefault((build.Version, build.IsWindows));
			await Assert.That(report.MethodsByConfidence.Where(p => p.Key is not RecoveryConfidence.Stub).Sum(p => p.Value)).IsGreaterThanOrEqualTo(expectedCount);
			await Assert.That(withHandler).IsGreaterThan(0);
			await Assert.That(withoutHandler.Except(SampleScripts.MethodsWithRemovedHandlers.Keys)).IsEmpty();
			foreach (string method in methods.Select(Level3OutputFormat.Describe).Where(SampleScripts.MethodsWithRemovedHandlers.ContainsKey))
			{
				StubReason? expected = SampleScripts.MethodsWithRemovedHandlers[method];
				await Assert.That(report.RejectedMethods.Where(r => r.Method == method).Select(r => r.Reason).ToArray()).IsEquivalentTo(expected is { } reason ? [StubReasons.GetText(reason)] : Array.Empty<string>()).Because(method);
			}
		}

		void Count(string pattern, string result)
		{
			if (!byPattern.TryGetValue(pattern, out SortedDictionary<string, int>? results))
			{
				results = new SortedDictionary<string, int>(StringComparer.Ordinal);
				byPattern.Add(pattern, results);
			}
			results[result] = results.GetValueOrDefault(result) + 1;
		}
	}

	private static IEnumerable<MethodDefinition> GetMethods(AssemblyDefinition assembly)
	{
		return assembly.Modules.SelectMany(m => m.GetAllTypes()).OrderBy(t => t.FullName, StringComparer.Ordinal).SelectMany(t => t.Methods);
	}

	private static string Describe(CilMethodBody body)
	{
		return string.Join(" ; ", body.Instructions.Select(i => i.ToString()));
	}
}
