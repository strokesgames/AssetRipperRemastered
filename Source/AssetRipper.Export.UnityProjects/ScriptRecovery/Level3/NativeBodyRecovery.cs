using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Import.Logging;
using Cpp2IL.Core.Model.Contexts;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Recovers methods from machine code: first with the engine, which proves every body, then with the older pattern matcher.
/// </summary>
/// <remarks>
/// <para>
/// Everything the matcher finds is compared with the machine code by the engine too. A body that does something else, or whose method
/// has an exception handler, becomes a stub again. A body that the engine cannot judge stays, because the matcher has checks of its
/// own, and the report lists it.
/// </para>
/// <para>
/// Safe to use by several threads for different methods. The result for a method does not depend on the others.
/// </para>
/// </remarks>
internal sealed class NativeBodyRecovery
{
	/// <summary>
	/// The pattern of bodies that the engine generated.
	/// </summary>
	public const string EnginePattern = "proven translation of the machine code";

	private readonly Func<MethodDefinition, MethodAnalysisContext, NativeMethodRecovery.Result> match;
	private readonly Func<MethodDefinition, RecoveryOutcome>? recover;
	private readonly Func<MethodDefinition, BodyReview>? review;
	private readonly Level3RecoveryReport report;

	/// <summary>
	/// Prepares the recovery with other functions than those of a game.
	/// </summary>
	/// <param name="match">Gives a method the body of a pattern, or says why there is none.</param>
	/// <param name="recover">Gives a method a proven body, or says why there is none. Null if there is no engine for the binary.</param>
	/// <param name="review">Compares the body of a method with its machine code. Null if there is no engine for the binary.</param>
	/// <param name="report">Where to write what is found.</param>
	public NativeBodyRecovery(Func<MethodDefinition, MethodAnalysisContext, NativeMethodRecovery.Result> match, Func<MethodDefinition, RecoveryOutcome>? recover,
		Func<MethodDefinition, BodyReview>? review, Level3RecoveryReport report)
	{
		this.match = match;
		this.recover = recover;
		this.review = review;
		this.report = report;
	}

	/// <summary>
	/// Prepares the recovery for a game.
	/// </summary>
	/// <param name="context">The game, for which an output format has already built the assemblies.</param>
	/// <param name="report">Where to write what is found.</param>
	/// <returns>Null if there is no support for the instruction set, which the report then says.</returns>
	public static NativeBodyRecovery? Create(ApplicationAnalysisContext context, Level3RecoveryReport report)
	{
		NativeMethodRecovery? matcher = NativeMethodRecovery.Create(context, out string? note);
		report.NativeAnalysisAvailable = matcher is not null;
		report.NativeAnalysisNote = note;
		if (matcher is null)
		{
			return null;
		}
		GameEngine? engine = CreateEngine(context, report);
		return new NativeBodyRecovery(matcher.TryRecover, engine is null ? null : engine.Recover, engine is null ? null : engine.Review, report);
	}

	/// <summary>
	/// Recovers a method or leaves its stub.
	/// </summary>
	/// <returns>The pattern of the body, or null for a stub, which the report then has.</returns>
	public string? Recover(MethodDefinition method, MethodAnalysisContext context, string name)
	{
		RecoveryOutcome? outcome = recover?.Invoke(method);
		if (outcome is { IsRecovered: true })
		{
			report.CalleesFound(outcome.Callees.Where(e => e is not CalleeEvidence.None).Select(e => e.ToString()));
			return EnginePattern;
		}

		CilMethodBody? stub = method.CilMethodBody;
		NativeMethodRecovery.Result matched = match(method, context);
		if (matched.Pattern is not null)
		{
			BodyReview? result = review?.Invoke(method);
			if (result is { Verdict: BodyVerdict.Refused })
			{
				method.CilMethodBody = stub;
				report.Refused(name, $"{matched.Pattern}: {Describe(result.Reason, result.Detail)}");
				report.Stubbed(name, StubReasons.GetText(result.Reason), true);
				return null;
			}
			if (result is { Verdict: BodyVerdict.Undecided })
			{
				report.NotProven(name, Describe(result.Reason, result.Detail));
			}
			return matched.Pattern;
		}

		if (outcome is null)
		{
			report.Stubbed(name, matched.Reason ?? "unsupported", matched.Analyzed);
			return null;
		}
		if (outcome.Reason is StubReason.ProofFailed)
		{
			report.Refused(name, Describe(outcome.Reason, outcome.Detail));
		}
		if (StubReasons.IsLimit(outcome.Reason))
		{
			report.LimitHit(StubReasons.GetText(outcome.Reason));
		}
		report.Stubbed(name, StubReasons.GetText(outcome.Reason), outcome.Reason is not (StubReason.NoNativeCode or StubReason.GenericCode));
		return null;
	}

	private static GameEngine? CreateEngine(ApplicationAnalysisContext context, Level3RecoveryReport report)
	{
		try
		{
			GameEngine? engine = GameEngine.Create(context);
			if (engine is null)
			{
				report.EngineNote = "The binary is not for Windows, Linux or Android, so only simple methods are recovered.";
				return null;
			}
			report.EngineAvailable = true;
			report.RuntimeOffsets.AddRange(RuntimeSummary.GetOffsets(engine.Runtime.Layout, engine.Runtime.FoundOffsets));
			report.RuntimeHelpers.AddRange(RuntimeSummary.GetHelpers(engine.Runtime.Helpers));
			return engine;
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			Logger.Error(LogCategory.Import, "Level 3 could not analyze the IL2CPP runtime of the game, so only simple methods are recovered", exception);
			report.EngineNote = $"The IL2CPP runtime of the game could not be analyzed ({exception.GetType().Name}), so only simple methods are recovered.";
			return null;
		}
	}

	private static string Describe(StubReason reason, string? detail)
	{
		return detail is null ? StubReasons.GetText(reason) : $"{StubReasons.GetText(reason)}: {detail}";
	}
}
