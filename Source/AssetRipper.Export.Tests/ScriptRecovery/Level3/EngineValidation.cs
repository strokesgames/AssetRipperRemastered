using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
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

	/// <summary>
	/// The bodies that are right although the original IL does something else, each with the reason.
	/// </summary>
	private static readonly Dictionary<string, string> KnownDifferences = new(StringComparer.Ordinal)
	{
		["System.Void System.Configuration.ConfigurationCollectionAttribute::.ctor(System.Type)"] = "the library has a constructor without the call that C# needs, and the added one does nothing",
		["System.Boolean UnityEngine.TextCore.Text.FontAsset::IsBitmap()"] = "IL2CPP has its own code for Enum.HasFlag, which compares bits and creates no objects",
		["System.Boolean UnityEngine.TextCore.Text.FontAsset::IsColor()"] = "IL2CPP has its own code for Enum.HasFlag, which compares bits and creates no objects",
	};

	/// <summary>
	/// The recovered methods whose original has an exception handler that does not matter, each with the reason. Compilers remove such
	/// handlers. Any other recovered method with a handler would have lost code.
	/// </summary>
	private static readonly Dictionary<string, string> KnownRemovedHandlers = new(StringComparer.Ordinal)
	{
		["System.Boolean System.SecurityUtils::HasReflectionPermission(System.Type)"] = "the try block only calls an empty method, so the catch block never runs",
		["System.Void System.Data.SqlTypes.SqlXmlStreamWrapper::Dispose(System.Boolean)"] = "the try block only stores to a field, so the finally block comes right after it",
		["System.Void System.Threading.ThreadPool::UnsafeQueueCustomWorkItem(System.Threading.IThreadPoolWorkItem, System.Boolean)"] = "the try block is empty",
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

		StringBuilder details = new();
		SortedDictionary<string, int> results = new(StringComparer.Ordinal);
		SortedDictionary<string, int> reasons = new(StringComparer.Ordinal);
		List<string> failures = [];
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
				}
				continue;
			}
			if (build.FindOriginal(method) is not { } original)
			{
				results[NotInOriginal] = results.GetValueOrDefault(NotInOriginal) + 1;
				missing.Add(method.FullName);
				continue;
			}
			if (original.ExceptionHandlers.Count > 0)
			{
				withHandler.Add(method.FullName);
			}
			BodyComparison result = build.Compare(method, original, out string? detail);
			string name = result.ToString();
			results[name] = results.GetValueOrDefault(name) + 1;
			if (result is BodyComparison.Different or BodyComparison.Undecided)
			{
				details.AppendLine($"{name} {method.FullName}: {detail}");
				details.AppendLine($"    original:  {Describe(original)}");
				details.AppendLine($"    recovered: {Describe(method.CilMethodBody!)}");
				if (result is BodyComparison.Different)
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

		using (Assert.Multiple())
		{
			await Assert.That(missing).IsEmpty().Because("a body for a method that has none in the original is a mistake, such as a function of the engine that calls itself");
			await Assert.That(different.Except(KnownDifferences.Keys)).IsEmpty();
			await Assert.That(withHandler.Except(KnownRemovedHandlers.Keys)).IsEmpty();
			await Assert.That(failures).IsEmpty().Because("the generated bodies of the corpus can all be proven");
		}
	}

	private static string Describe(CilMethodBody body)
	{
		return string.Join(" ; ", body.Instructions.Select(i => i.ToString()));
	}
}
