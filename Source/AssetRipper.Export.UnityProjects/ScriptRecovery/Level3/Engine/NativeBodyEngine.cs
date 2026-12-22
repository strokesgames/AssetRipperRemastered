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
			GeneratedBody body = Generate(method);
			return RecoveryOutcome.Recovered(body);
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

	private GeneratedBody Generate(ManagedMethod method)
	{
		if (method.IsGeneric)
		{
			throw new StubException(StubReason.GenericCode);
		}
		ulong address = methods.GetAddress(method) ?? throw new StubException(StubReason.NoNativeCode);
		MethodCode code = codeReader.Read(address);
		TermFactory terms = new(limits);
		LiftedMethod lifted = lifter.Lift(method, code, terms);
		if (LiftedMethodValidator.FindProblem(lifted) is { } problem)
		{
			throw new StubException(StubReason.InternalError, problem);
		}
		GeneratedBody body = generator.Generate(lifted);
		CheckResult result = checker.Check(lifted, body);
		return result.IsAccepted
			? body
			: throw new StubException(StubReason.ProofFailed, ProofObligations.GetText(result.Obligation));
	}
}
