using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Recovers the body of one method: reads its machine code, lifts it to terms, generates IL and proves the IL equivalent.
/// </summary>
/// <remarks>
/// <para>
/// There is one engine per game. <see cref="Recover"/> can be called from several threads at once, for different methods in any
/// order, and gives the same result each time. All services it uses must therefore be safe to share, and any fact they compute on
/// demand must not depend on which method asked first.
/// </para>
/// <para>
/// This is the only place that turns a <see cref="StubException"/> into a stub, and the only place that accepts a body.
/// </para>
/// </remarks>
internal sealed class NativeBodyEngine
{
	private readonly IGameMethods methods;
	private readonly IMethodCodeReader codeReader;
	private readonly IMethodLifter lifter;
	private readonly IBodyGenerator generator;
	private readonly IBodyChecker checker;
	private readonly EngineLimits limits;

	public NativeBodyEngine(IGameMethods methods, IMethodCodeReader codeReader, IMethodLifter lifter, IBodyGenerator generator, IBodyChecker checker, EngineLimits limits)
	{
		this.methods = methods;
		this.codeReader = codeReader;
		this.lifter = lifter;
		this.generator = generator;
		this.checker = checker;
		this.limits = limits;
	}

	/// <summary>
	/// Recovers a method or says why it stays a stub. It never throws because of what is in the game.
	/// </summary>
	public RecoveryOutcome Recover(ManagedMethod method)
	{
		try
		{
			LiftedMethod lifted = Lift(method);
			GeneratedBody body = generator.Generate(lifted);
			CheckResult result = checker.Check(lifted, body);
			return result.IsAccepted
				? RecoveryOutcome.Recovered(body, [.. lifted.Blocks.SelectMany(b => b.Effects).Where(e => e.Kind is EffectKind.Call).Select(e => e.Evidence)])
				: RecoveryOutcome.Stub(StubReason.ProofFailed, ProofObligations.GetText(result.Obligation));
		}
		catch (StubException exception)
		{
			return RecoveryOutcome.Stub(exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			// A mistake in one part must cost one method and not the export. The message could differ between runs, the type cannot.
			return RecoveryOutcome.Stub(StubReason.InternalError, exception.GetType().Name);
		}
	}

	/// <summary>
	/// Compares a body that the engine did not generate with the machine code. It never throws because of what is in the game.
	/// </summary>
	/// <remarks>
	/// Whoever wrote the body has to know that C# can name its members. The rules of the engine are stricter, for example about the
	/// backing fields of properties with initializers.
	/// </remarks>
	/// <param name="method">The method.</param>
	/// <param name="body">A body without branches. Its operands may already be imported.</param>
	public BodyReview Review(ManagedMethod method, CilMethodBody body)
	{
		try
		{
			LiftedMethod lifted = Lift(method);
			CheckResult result = checker.Check(lifted, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [])));
			return result.Obligation is ProofObligation.None or ProofObligation.AccessibleMembers
				? BodyReview.Proven
				: new BodyReview(ProofObligations.IsAboutMeaning(result.Obligation) ? BodyVerdict.Refused : BodyVerdict.Undecided, StubReason.ProofFailed, ProofObligations.GetText(result.Obligation));
		}
		catch (StubException exception)
		{
			bool mayHaveHandler = exception.Reason is StubReason.ExceptionHandler or StubReason.UnknownUnwindInformation;
			return new BodyReview(mayHaveHandler ? BodyVerdict.Refused : BodyVerdict.Undecided, exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return new BodyReview(BodyVerdict.Undecided, StubReason.InternalError, exception.GetType().Name);
		}
	}

	/// <summary>
	/// Reads the machine code of a method and finds out what it means.
	/// </summary>
	private LiftedMethod Lift(ManagedMethod method)
	{
		if (method.IsGeneric)
		{
			throw new StubException(StubReason.GenericCode);
		}
		ulong address = methods.GetAddress(method) ?? throw new StubException(StubReason.NoNativeCode);
		MethodCode code = codeReader.Read(address);
		LiftedMethod lifted = lifter.Lift(method, code, new TermFactory(limits));
		return LiftedMethodValidator.FindProblem(lifted) is { } problem
			? throw new StubException(StubReason.InternalError, problem)
			: lifted;
	}
}
