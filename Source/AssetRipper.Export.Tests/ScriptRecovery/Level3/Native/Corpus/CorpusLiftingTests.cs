using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Concurrent;
using System.Text;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// Reads and lifts every method of a real game and compares the result with the IL it was compiled from.
/// </summary>
internal class CorpusLiftingTests
{
	private const string Requirements = "Needs an IL2CPP game. Set ASSETRIPPER_LEVEL3_BINARY, ASSETRIPPER_LEVEL3_METADATA, ASSETRIPPER_LEVEL3_VERSION, "
		+ "ASSETRIPPER_LEVEL3_HELPERS (the runtime functions, see CorpusRuntime), ASSETRIPPER_LEVEL3_MANAGED (the assemblies it was compiled from) and ASSETRIPPER_LEVEL3_OUTPUT.";

	/// <summary>
	/// The methods of the corpus project with exception handlers.
	/// </summary>
	private static readonly string[] MethodsWithHandlers = ["Inventory::CountOf(", "MathUtil::Join(", "MathUtil::SafeDivide(", "GameController::ClearSpawned(", "StartupConfig::.cctor("];

	[Test]
	[Explicit]
	// Cpp2IL keeps the loaded game in static state.
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task EveryMethodIsLiftedOrRefused()
	{
		string binary = GetInput("BINARY");
		string output = GetInput("OUTPUT");
		CorpusImage image = new(binary);
		CorpusGame game = CorpusGame.Load(binary, GetInput("METADATA"), GetInput("VERSION"), image);
		CorpusRuntime runtime = new(GetInput("HELPERS"), GetInput("VERSION"));
		CorpusCallingConvention convention = new(image.Platform, game);
		LifterServices services = new(game.Model, image, runtime, runtime, game, game, game, convention, new CorpusCalleeResolver(game.Model, game, convention));
		IUnwindTable unwindTable = UnwindTables.Create(image);
		MethodCodeReader reader = new(image, unwindTable, EngineLimits.Default);
		MethodLifter lifter = new(services, unwindTable, EngineLimits.Default);
		OriginalCode original = new(GetInput("MANAGED"));

		ConcurrentDictionary<ManagedMethod, Outcome> outcomes = new();
		Parallel.ForEach(game.Methods, method => outcomes[method] = Lift(game, reader, lifter, method));

		StringBuilder report = new();
		int withHandler = 0;
		List<string> unexpected = [];
		List<string> missedHandlers = [];
		List<string> differences = [];
		List<string> reordered = [];
		int compared = 0;
		foreach (ManagedMethod method in game.Methods)
		{
			Outcome outcome = outcomes[method];
			CilMethodBody? body = original.Find(method);
			bool hasHandler = body is { ExceptionHandlers.Count: > 0 };
			withHandler += hasHandler ? 1 : 0;
			if (outcome.Failure is not null)
			{
				unexpected.Add($"{method}: {outcome.Failure}");
			}
			else if (outcome.Lifted is not null)
			{
				if (hasHandler)
				{
					missedHandlers.Add(method.ToString());
				}
				if (body is not null && OriginalCode.FindForeignMember(outcome.Lifted, body) is { } member)
				{
					differences.Add($"{method}: {member}");
				}
				else if (body is not null && OriginalCode.HasSameOrder(outcome.Lifted, body) is { } hasSameOrder)
				{
					compared++;
					if (!hasSameOrder)
					{
						reordered.Add(method.ToString());
					}
				}
			}
			report.AppendLine(outcome.Lifted is null ? $"{method}: {outcome.Reason}: {outcome.Detail}{outcome.Failure}" : $"{method}\n{Describe(outcome.Lifted)}");
		}

		int lifted = outcomes.Values.Count(o => o.Lifted is not null);
		StringBuilder summary = new();
		summary.AppendLine($"{game.Methods.Length} methods, {lifted} lifted, {withHandler} with an exception handler in the original code");
		summary.AppendLine($"lifted, but with an exception handler in the original code: {missedHandlers.Count}");
		summary.AppendLine($"lifted, but with a member that the original code does not name: {differences.Count}");
		summary.AppendLine($"lifted without inlined calls: {compared}, of which {reordered.Count} have other calls or stores or another order than the original code");
		foreach (IGrouping<StubReason?, Outcome> group in outcomes.Values.Where(o => o.Lifted is null).GroupBy(o => o.Reason).OrderByDescending(g => g.Count()).ThenBy(g => g.Key))
		{
			summary.AppendLine($"{group.Count(),6} {group.Key}");
			foreach (IGrouping<string?, Outcome> detail in group.GroupBy(o => o.Detail).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(8))
			{
				summary.AppendLine($"           {detail.Count(),6} {detail.Key}");
			}
		}
		summary.AppendLine("unexpected exceptions:").AppendJoin('\n', unexpected).AppendLine();
		summary.AppendLine("missed handlers:").AppendJoin('\n', missedHandlers).AppendLine();
		summary.AppendLine("members that the original code does not name:").AppendJoin('\n', differences).AppendLine();
		summary.AppendLine("other calls or stores:").AppendJoin('\n', reordered).AppendLine();
		File.WriteAllText(output, $"{summary}\n{report}");
		TestContext.Current?.Output.WriteLine(summary.ToString());

		using (Assert.Multiple())
		{
			await Assert.That(unexpected).IsEmpty();
			await Assert.That(missedHandlers).IsEmpty();
			await Assert.That(reordered).IsEmpty();
			foreach (string name in MethodsWithHandlers)
			{
				foreach ((ManagedMethod method, Outcome outcome) in outcomes.Where(o => o.Key.ToString().Contains(name, StringComparison.Ordinal)))
				{
					// Clang removes the handler of a division, so the division itself has to stop that method.
					StubReason expected = image.Platform is NativePlatform.SystemV && method.Name == "SafeDivide" ? StubReason.UnprovenDivision : StubReason.ExceptionHandler;
					await Assert.That(outcome.Reason).IsEqualTo(expected).Because(method.ToString());
				}
			}
		}
	}

	private static Outcome Lift(CorpusGame game, MethodCodeReader reader, MethodLifter lifter, ManagedMethod method)
	{
		try
		{
			ulong address = game.GetAddress(method) ?? throw new StubException(StubReason.NoNativeCode);
			LiftedMethod lifted = lifter.Lift(method, reader.Read(address), new(EngineLimits.Default));
			return LiftedMethodValidator.FindProblem(lifted) is { } problem ? new Outcome(null, null, null, problem) : new Outcome(lifted, null, null, null);
		}
		catch (StubException exception)
		{
			return new Outcome(null, exception.Reason, exception.Detail, null);
		}
		catch (Exception exception)
		{
			return new Outcome(null, null, null, exception.ToString());
		}
	}

	private static string Describe(LiftedMethod method)
	{
		return string.Join('\n', method.Blocks[0].Effects.Select(e => $"    {e}").Append($"    {method.Blocks[0].Exit.Kind} {method.Blocks[0].Exit.Value}"));
	}

	private static string GetInput(string name)
	{
		string? value = Environment.GetEnvironmentVariable($"ASSETRIPPER_LEVEL3_{name}");
		Skip.Unless(!string.IsNullOrEmpty(value), Requirements);
		return value!;
	}

	/// <summary>
	/// What became of a method: its meaning, a reason, or an unexpected failure.
	/// </summary>
	private sealed record Outcome(LiftedMethod? Lifted, StubReason? Reason, string? Detail, string? Failure);
}
