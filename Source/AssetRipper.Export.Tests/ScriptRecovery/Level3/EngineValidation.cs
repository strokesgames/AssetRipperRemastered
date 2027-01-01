using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Concurrent;
using System.Text;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Runs the engine on the class library and the engine assemblies of a build too, which exports never do.
/// </summary>
/// <remarks>
/// The scripts of a test project have a few hundred methods, the libraries around them more than 50,000. So this shows mistakes that
/// <see cref="Level3Validation"/> is too small for. <c>ASSETRIPPER_MONO_MANAGED</c> has to name the stripped assemblies that IL2CPP
/// compiled, because a Mono player has other libraries than an IL2CPP one.
/// </remarks>
internal class EngineValidation
{
	private const string NotInOriginal = "not in the original build";
	private const string OtherNames = "Equivalent with other names";

	private const string EmptyDisposal = "the try block is empty, and the test for the states of the finally block looks at the bits of a number";

	/// <summary>
	/// The recovered methods whose original has an exception handler that does not matter, each with the reason. Compilers remove such
	/// handlers. Any other recovered method with a handler would have lost code.
	/// </summary>
	private static readonly Dictionary<string, string> KnownRemovedHandlers = new(StringComparer.Ordinal)
	{
		["System.Boolean System.SecurityUtils::HasReflectionPermission(System.Type)"] = "the try block only calls an empty method, so the catch block never runs",
		["System.Void System.Data.SqlTypes.SqlXmlStreamWrapper::Dispose(System.Boolean)"] = "the try block only stores to a field, so the finally block comes right after it",
		["System.Void System.Threading.ThreadPool::UnsafeQueueCustomWorkItem(System.Threading.IThreadPoolWorkItem, System.Boolean)"] = "the try block is empty",
		["System.Void System.Threading.ThreadPoolWorkQueueThreadLocals::CleanUp()"] = "the try block is empty",
		["System.Void System.Runtime.InteropServices.SafeHandle::DangerousAddRef(System.Boolean&)"] = "the try block is empty",
		["System.Void System.Runtime.InteropServices.SafeHandle::DangerousReleaseInternal(System.Boolean)"] = "the try block is empty",
		["System.Void System.Runtime.InteropServices.SafeHandle::SetHandleAsInvalid()"] = "the try block is empty",
		["System.Void System.Console::.cctor()"] = "the try block is only for Windows, and the build for Android knows that it does not run there",
		["System.Void Newtonsoft.Json.Linq.JsonPath.ScanFilter+<ExecuteFilter>d__2::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void Unity.Properties.Internal.ReflectedPropertyBagProvider+<GetPropertyMembers>d__22::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.BaseTreeViewController+<GetAllItemIds>d__23::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.BaseVerticalCollectionView+<get_selectedItems>d__72::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.BaseVerticalCollectionView+<get_selectedItems>d__88::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.VisualTreeAsset+<get_templateDependencies>d__17::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.VisualTreeAsset+<get_templateDependencies>d__19::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.VisualTreeAsset+<get_templateDependencies>d__27::System.IDisposable.Dispose()"] = EmptyDisposal,
		["System.Void UnityEngine.UIElements.VisualTreeAsset+<get_templateDependencies>d__30::System.IDisposable.Dispose()"] = EmptyDisposal,
	};

	/// <summary>
	/// The most methods of each build that stay stubs because the checker refuses the generated body, and because the engine stops with an
	/// error of its own. No such body is ever accepted, but more of them than before show that something is broken.
	/// </summary>
	/// <remarks>
	/// The numbers are exactly what the engine does, without a reserve. When it gets better, somebody should make them smaller, too. They also
	/// grow when the engine tries methods that it gave up at once before. That was so for generic methods with more than 40 instances: 30 to 101
	/// more bodies per build, and up to 4 more without a proof, for example <c>MoveNext</c> of the enumerators of a dictionary.
	/// </remarks>
	private static readonly Dictionary<string, (int Unproven, int Mistakes)> ExpectedFailures = new(StringComparer.Ordinal)
	{
		["2021.3.58f1"] = (95, 13),
		["2022.3.62f3"] = (126, 12),
		["2022.3.62f3 Windows"] = (169, 4),
		["2022.3.62f3 ARM64"] = (131, 22),
		["6000.0.79f1"] = (121, 8),
		["6000.3.1f1"] = (121, 8),
	};

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task LibrariesDoWhatTheirOriginalIlDoes()
	{
		GameBuild build = GameBuild.Load();
		GameEngine engine = GameEngine.Create(build.Context)!;
		MethodDefinition[] methods =
		[
			.. build.Assemblies.Where(a => !Level3OutputFormat.IsGameAssembly(a.Name)).SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null),
		];
		ConcurrentDictionary<MethodDefinition, RecoveryOutcome> outcomes = new();
		Parallel.ForEach(methods, method => outcomes[method] = engine.Recover(method));
		ConcurrentDictionary<MethodDefinition, (CilMethodBody? Original, BodyComparison Result, string? Detail)> comparisons = new();
		// Every comparison remembers what it knows about the types, so more of them need too much memory.
		ParallelOptions options = new();
		options.MaxDegreeOfParallelism = 4;
		Parallel.ForEach(methods.Where(m => outcomes[m].IsRecovered), options, build.CreateComparison, (method, _, comparison) =>
		{
			CilMethodBody? body = comparison.FindBody(method);
			string? detail = null;
			comparisons[method] = body is null ? (null, BodyComparison.Undecided, null) : (body, comparison.Compare(method, body, out detail), detail);
			return comparison;
		}, _ => { });

		StringBuilder details = new();
		SortedDictionary<string, int> results = new(StringComparer.Ordinal);
		SortedDictionary<string, int> reasons = new(StringComparer.Ordinal);
		List<string> failures = [];
		int unproven = 0;
		int mistakes = 0;
		List<string> different = [];
		List<string> withHandler = [];
		List<string> missing = [];
		foreach (MethodDefinition method in methods.OrderBy(m => m.FullName, StringComparer.Ordinal))
		{
			RecoveryOutcome outcome = outcomes[method];
			if (!outcome.IsRecovered)
			{
				string text = StubReasons.GetText(outcome.Reason);
				reasons[text] = reasons.GetValueOrDefault(text) + 1;
				if (outcome.Reason is StubReason.InternalError or StubReason.InvalidBody or StubReason.ProofFailed)
				{
					failures.Add($"{method.FullName}: {text}: {outcome.Detail}");
					unproven += outcome.Reason is StubReason.ProofFailed ? 1 : 0;
					mistakes += outcome.Reason is StubReason.InternalError ? 1 : 0;
				}
				continue;
			}
			(CilMethodBody? original, BodyComparison result, string? detail) = comparisons[method];
			if (original is null)
			{
				results[NotInOriginal] = results.GetValueOrDefault(NotInOriginal) + 1;
				missing.Add(method.FullName);
				continue;
			}
			// The linker keeps one copy of methods with the same code, and which name is right does not matter in a library that nobody exports.
			bool hasOtherNames = BodyComparer.IsSameWithOtherNames(result, detail);
			string name = hasOtherNames ? OtherNames : result.ToString();
			if (original.ExceptionHandlers.Count > 0 && method.CilMethodBody!.ExceptionHandlers.Count == 0 && !hasOtherNames && result is not (BodyComparison.Identical or BodyComparison.Equivalent))
			{
				// The comparison lets everything throw that can, so two bodies that are the same then need no handler.
				withHandler.Add(method.FullName);
				details.AppendLine($"WITHOUT ITS HANDLER {method.FullName}");
				details.AppendLine($"    original:  {Describe(original)}");
				details.AppendLine($"    recovered: {Describe(method.CilMethodBody!)}");
			}
			results[name] = results.GetValueOrDefault(name) + 1;
			if (result is BodyComparison.Different or BodyComparison.Undecided)
			{
				details.AppendLine($"{name} {method.FullName}: {detail}");
				details.AppendLine($"    original:  {Describe(original)}");
				details.AppendLine($"    recovered: {Describe(method.CilMethodBody!)}");
				if (result is BodyComparison.Different && !hasOtherNames)
				{
					different.Add(method.FullName);
				}
			}
		}

		StringBuilder summary = new();
		summary.AppendLine($"Unity {build.Version}: {methods.Length} methods outside the game's own assemblies, {results.Values.Sum()} recovered: {string.Join(", ", results.Select(r => $"{r.Key} {r.Value}"))}");
		foreach ((string reason, int count) in reasons.OrderByDescending(r => r.Value))
		{
			summary.AppendLine($"  stub reason: {reason}: {count}");
		}
		failures.ForEach(f => summary.AppendLine($"  {f}"));
		File.WriteAllText(build.Output, summary + Environment.NewLine + details);
		TestContext.Current?.Output.WriteLine(summary.ToString());

		string buildName = ReviewedBody.GetBuildName(build.Version, build.IsWindows, build.IsArm64);
		string[] reviewed = [.. ReviewedLibraryBodies.All.Where(b => b.Builds.Contains(buildName)).Select(b => b.Method)];
		(int Unproven, int Mistakes) limit = ExpectedFailures.GetValueOrDefault(buildName);
		using (Assert.Multiple())
		{
			await Assert.That(missing).IsEmpty().Because("a body for a method that has none in the original is a mistake, such as a function of the engine that calls itself");
			await Assert.That(different.Except(reviewed)).IsEmpty().Because("somebody has to read them first");
			await Assert.That(reviewed.Except(different)).IsEmpty().Because("the list should not grow old");
			await Assert.That(withHandler.Except(KnownRemovedHandlers.Keys)).IsEmpty();
			await Assert.That(unproven).IsLessThanOrEqualTo(limit.Unproven).Because("more generated bodies than before do not pass their proof. These methods are stubs, none of the bodies was accepted");
			await Assert.That(mistakes).IsLessThanOrEqualTo(limit.Mistakes).Because("the engine stops with an error of its own in more methods than before. These methods are stubs, too");
			await Assert.That(failures.Count).IsEqualTo(unproven + mistakes).Because("no generated body is invalid");
		}
	}

	private static string Describe(CilMethodBody body)
	{
		return string.Join(" ; ", body.Instructions.Select(i => i.ToString()));
	}
}
