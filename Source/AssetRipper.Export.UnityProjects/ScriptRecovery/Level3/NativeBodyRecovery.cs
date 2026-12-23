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
/// Everything the matcher finds is compared with the machine code by the engine too. Unless the engine proves that a body does the
/// same, the method becomes a stub again and the report lists it. If the engine does not know what the machine code means, no body
/// could be proven, so the matcher is not even asked. Only for a kind of binary that the engine does not support, the checks of the
/// matcher have to be enough.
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

	/// <summary>
	/// The pattern of generic bodies whose code for all types is not understood, see <see cref="RecoveryOutcome.IsForKnownInstances"/>.
	/// </summary>
	public const string InstancePattern = "proven translation of the machine code for all instances that the game names";

	private const string UnreadableBinary = "unreadable binary";

	private readonly Func<MethodDefinition, MethodAnalysisContext, NativeMethodRecovery.Result> match;
	private readonly Func<MethodDefinition, RecoveryOutcome>? recover;
	private readonly Func<MethodDefinition, LiftedMethod, BodyReview>? review;
	private readonly Level3RecoveryReport report;

	/// <summary>
	/// Prepares the recovery with other functions than those of a game.
	/// </summary>
	/// <param name="match">Gives a method the body of a pattern, or says why there is none.</param>
	/// <param name="recover">Gives a method a proven body, or says why there is none. Null if there is no engine for the binary.</param>
	/// <param name="review">Compares the body of a method with its machine code. Null if there is no engine for the binary.</param>
	/// <param name="report">Where to write what is found.</param>
	public NativeBodyRecovery(Func<MethodDefinition, MethodAnalysisContext, NativeMethodRecovery.Result> match, Func<MethodDefinition, RecoveryOutcome>? recover,
		Func<MethodDefinition, LiftedMethod, BodyReview>? review, Level3RecoveryReport report)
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
			return CreateWithoutMatcher(context, report);
		}
		return Create(matcher.TryRecover, () => GameEngine.Create(context), report);
	}

	/// <summary>
	/// Prepares the recovery with an engine, if there is one for the binary.
	/// </summary>
	/// <remarks>
	/// If the binary is damaged so that the engine cannot read it, no method gets a body: nothing could be proven, and nobody would know
	/// about exception handlers.
	/// </remarks>
	/// <param name="match">Gives a method the body of a pattern, or says why there is none.</param>
	/// <param name="createEngine">Creates the engine, or returns null if it does not support the kind of binary.</param>
	/// <param name="report">Where to write what is found.</param>
	public static NativeBodyRecovery Create(Func<MethodDefinition, MethodAnalysisContext, NativeMethodRecovery.Result> match, Func<GameEngine?> createEngine, Level3RecoveryReport report)
	{
		try
		{
			GameEngine? engine = createEngine();
			if (engine is null)
			{
				report.EngineNote = "The binary is not for Windows, Linux or Android, so only simple methods are recovered.";
				return new NativeBodyRecovery(match, null, null, report);
			}
			report.EngineAvailable = true;
			report.RuntimeOffsets.AddRange(RuntimeSummary.GetOffsets(engine.Runtime.Layout, engine.Runtime.FoundOffsets));
			report.RuntimeHelpers.AddRange(RuntimeSummary.GetHelpers(engine.Runtime.Helpers));
			report.LibraryImports = engine.RestoreImports();
			report.BackingFields = engine.RestoreBackingFields();
			return new NativeBodyRecovery(match, engine.Recover, engine.Review, report);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			Logger.Error(LogCategory.Import, "Level 3 could not analyze the IL2CPP runtime of the game, so methods with native code keep stubs", exception);
			report.EngineNote = $"The IL2CPP runtime of the game could not be analyzed ({exception.GetType().Name}), so methods with native code keep stubs.";
			return new NativeBodyRecovery((_, _) => new NativeMethodRecovery.Result(null, UnreadableBinary, false), null, null, report);
		}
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
			if (!outcome.Callees.IsEmpty)
			{
				report.CalleesFound([.. outcome.Callees.Where(e => e is not CalleeEvidence.None).Select(e => e.ToString())]);
			}
			return outcome.IsForKnownInstances ? InstancePattern : EnginePattern;
		}
		if (outcome is { Lifted: null })
		{
			AddStub(outcome, name);
			return null;
		}

		CilMethodBody? stub = method.CilMethodBody;
		NativeMethodRecovery.Result matched = match(method, context);
		if (matched.Pattern is not null)
		{
			if (outcome is { Lifted: { } lifted } && review?.Invoke(method, lifted) is { IsProven: false } result)
			{
				method.CilMethodBody = stub;
				report.Refused(name, $"{matched.Pattern}: {Describe(result.Reason, result.Detail)}");
				report.Stubbed(name, StubReasons.GetText(result.Reason), true);
				return null;
			}
			return matched.Pattern;
		}

		if (outcome is null)
		{
			report.Stubbed(name, matched.Reason ?? "unsupported", matched.Analyzed);
			return null;
		}
		AddStub(outcome, name);
		return null;
	}

	/// <summary>
	/// Reports a method that the engine gave up.
	/// </summary>
	/// <summary>
	/// Prepares a game whose code only the engine understands, or returns null if it does not either.
	/// </summary>
	private static NativeBodyRecovery? CreateWithoutMatcher(ApplicationAnalysisContext context, Level3RecoveryReport report)
	{
		NativeBodyRecovery recovery = Create((_, _) => new NativeMethodRecovery.Result(null, "unsupported instruction set", false), () => GameEngine.Create(context), report);
		if (recovery.recover is null)
		{
			// The note about the instruction set says it all.
			report.EngineNote = null;
			return null;
		}
		report.NativeAnalysisAvailable = true;
		report.NativeAnalysisNote = null;
		return recovery;
	}

	private void AddStub(RecoveryOutcome outcome, string name)
	{
		if (outcome.Reason is StubReason.ProofFailed)
		{
			report.Refused(name, Describe(outcome.Reason, outcome.Detail));
		}
		if (StubReasons.IsLimit(outcome.Reason))
		{
			report.LimitHit(StubReasons.GetText(outcome.Reason));
		}
		report.Stubbed(name, StubReasons.GetText(outcome.Reason), outcome.Reason is not (StubReason.NoNativeCode or StubReason.GenericCode));
	}

	private static string Describe(StubReason reason, string? detail)
	{
		return detail is null ? StubReasons.GetText(reason) : $"{StubReasons.GetText(reason)}: {detail}";
	}
}
