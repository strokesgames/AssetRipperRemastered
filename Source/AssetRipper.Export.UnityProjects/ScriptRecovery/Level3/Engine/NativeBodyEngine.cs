using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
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
	private readonly LiftedMethods lifter;
	private readonly IBodyGenerator generator;
	private readonly IBodyChecker checker;
	private readonly EngineLimits limits;

	public NativeBodyEngine(IGameMethods methods, LiftedMethods lifter, IBodyGenerator generator, IBodyChecker checker, EngineLimits limits)
	{
		this.methods = methods;
		this.lifter = lifter;
		this.generator = generator;
		this.checker = checker;
		this.limits = limits;
	}

	/// <summary>
	/// Recovers a method or says why it stays a stub. It never throws because of what is in the game.
	/// </summary>
	/// <remarks>
	/// The body of a generic method comes from the code for reference types, which is the simplest one. The native compiler may have put
	/// other methods into it that the code for all types calls through a pointer. So if one body does not fit all instances, the other
	/// code gets a chance. Whichever it comes from, the body has to be right for every instance.
	/// </remarks>
	public RecoveryOutcome Recover(ManagedMethod method)
	{
		if (!method.IsGeneric)
		{
			return Recover(method, null);
		}
		GenericInstances instances;
		try
		{
			instances = GetInstances(method);
		}
		catch (StubException exception)
		{
			return RecoveryOutcome.Stub(exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return RecoveryOutcome.Stub(StubReason.InternalError, exception.GetType().Name);
		}
		RecoveryOutcome outcome = Recover(instances.ForReferences ?? instances.ForAllTypes!, instances);
		if (outcome.IsRecovered || instances is not { ForReferences: not null, ForAllTypes: { } forAllTypes })
		{
			return outcome;
		}
		RecoveryOutcome other = Recover(forAllTypes, instances);
		return other.IsRecovered ? other : outcome;
	}

	/// <summary>
	/// Makes a body from the code of a method or of one of its instances.
	/// </summary>
	/// <param name="method">The method or the instance.</param>
	/// <param name="instances">All instances for which the body has to be right, or null if the method is not generic.</param>
	private RecoveryOutcome Recover(ManagedMethod method, GenericInstances? instances)
	{
		LiftedMethod lifted;
		try
		{
			lifted = NeededFacts.AddHoistedObjects(lifter.Lift(method));
		}
		catch (StubException exception)
		{
			return RecoveryOutcome.Stub(exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return RecoveryOutcome.Stub(StubReason.InternalError, exception.GetType().Name);
		}
		if (!PassedExceptions.HasAny(lifted))
		{
			return Recover(lifted, instances, m => m, lifter.Lift);
		}
		// With an exception that goes on by itself, the source can have a finally block. Without it, every exception is caught and thrown.
		RecoveryOutcome outcome = Recover(lifted, instances, PassedExceptions.Apply, lifter.Lift);
		if (outcome.IsRecovered)
		{
			return outcome;
		}
		if (RecoverSeparated(method, instances) is { } separated)
		{
			return separated;
		}
		RecoveryOutcome other = Recover(lifted, instances, m => m, lifter.Lift);
		// A plan that does not fit the method says nothing about it, so the report gets the reason of the attempt without the plan.
		return other.IsRecovered || UnplacedRethrowException.IsReasonOf(outcome) ? other : outcome;
	}

	/// <summary>
	/// Makes a body from machine code in which each exception has its own copy of the code behind its handler, or returns null if that does
	/// not work either. The code of the method can be such that nothing says any more on which way there is an exception.
	/// </summary>
	private RecoveryOutcome? RecoverSeparated(ManagedMethod method, GenericInstances? instances)
	{
		try
		{
			return lifter.TryLiftSeparated(method) is { } separated && PassedExceptions.HasAny(separated)
				&& Recover(NeededFacts.AddHoistedObjects(separated), instances, PassedExceptions.Apply, Lift) is { IsRecovered: true } outcome ? outcome : null;
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return null;
		}

		LiftedMethod Lift(ManagedMethod instance)
		{
			return lifter.TryLiftSeparated(instance) ?? lifter.Lift(instance);
		}
	}

	/// <summary>
	/// Makes a body from the meaning of the machine code.
	/// </summary>
	/// <param name="lifted">What the machine code means.</param>
	/// <param name="instances">All instances for which the body has to be right, or null if the method is not generic.</param>
	/// <param name="prepare">What the generator gets in place of it. The body is compared with the original.</param>
	/// <param name="lift">Finds out what the machine code of another instance means.</param>
	private RecoveryOutcome Recover(LiftedMethod lifted, GenericInstances? instances, Func<LiftedMethod, LiftedMethod> prepare, Func<ManagedMethod, LiftedMethod> lift)
	{
		try
		{
			GeneratedBody body = Generate(ref lifted, out LiftedMethod plan, prepare);
			CheckResult result = CheckAll(lifted, body, instances, lift, out bool isForKnownInstances);
			if (!result.IsAccepted && body.HasChangedLoops)
			{
				// Other blocks than in the machine code are also in the way of a comparison with the other instances.
				body = generator.Generate(plan, true);
				result = CheckAll(lifted, body, instances, lift, out isForKnownInstances);
			}
			return result.IsAccepted
				? RecoveryOutcome.Recovered(body, [.. lifted.Blocks.SelectMany(b => b.Effects).Where(e => e.Kind is EffectKind.Call or EffectKind.VirtualCall).Select(e => e.Evidence)], isForKnownInstances)
				: RecoveryOutcome.Stub(StubReason.ProofFailed, ProofObligations.GetText(result.Obligation), lifted);
		}
		catch (StubException exception)
		{
			return RecoveryOutcome.Stub(exception.Reason, exception.Detail, lifted);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			// A mistake in one part must cost one method and not the export. The message could differ between runs, the type cannot.
			return RecoveryOutcome.Stub(StubReason.InternalError, exception.GetType().Name, lifted);
		}
	}

	/// <summary>
	/// Generates a body. If the source could not say what a block does, the reason can be something that is known since an earlier block.
	/// </summary>
	/// <param name="lifted">What the machine code means. The facts that were found are added, and the checker proves them.</param>
	/// <param name="plan">What the generator makes the body from: the same with the facts already used.</param>
	/// <param name="prepare">The first change of the plan.</param>
	private GeneratedBody Generate(ref LiftedMethod lifted, out LiftedMethod plan, Func<LiftedMethod, LiftedMethod> prepare)
	{
		plan = prepare(lifted);
		try
		{
			return generator.Generate(plan);
		}
		catch (StubException exception) when (exception.Reason is StubReason.NotExpressible or StubReason.InaccessibleMember)
		{
			// Facts from earlier blocks do not help to name a member, but another order can.
			LiftedMethod? extended = exception.Reason is StubReason.NotExpressible ? AddFacts(lifted) : null;
			LiftedMethod changed = StoreSequence.Apply(extended is null ? plan : KnownValues.Apply(prepare(extended)));
			if (changed == plan)
			{
				throw;
			}
			lifted = extended ?? lifted;
			plan = changed;
			return generator.Generate(plan);
		}
	}

	/// <summary>
	/// The method with facts that the checker proves, or null if there are none.
	/// </summary>
	/// <exception cref="StubException">The new method has other exception handlers. The checker would then look for the wrong ones.</exception>
	private static LiftedMethod? AddFacts(LiftedMethod lifted)
	{
		LiftedMethod? extended = NeededFacts.TryAdd(lifted);
		return extended is null || LiftedMethodValidator.HasSameHandlers(lifted, extended) ? extended : throw new StubException(StubReason.InternalError, "lost exception handler");
	}

	private CheckResult CheckAll(LiftedMethod lifted, GeneratedBody body, GenericInstances? instances, Func<ManagedMethod, LiftedMethod> lift, out bool isForKnownInstances)
	{
		isForKnownInstances = false;
		CheckResult result = checker.Check(lifted, body);
		return instances is not null && result.IsAccepted ? CheckOthers(instances, lifted, body, lift, out isForKnownInstances) : result;
	}

	/// <summary>
	/// Compares a body that the engine did not generate with the machine code. It never throws because of what is in the game.
	/// </summary>
	/// <remarks>
	/// A body that the engine does not understand is refused like one that is wrong. Only whether C# can name a member is left to
	/// whoever wrote the body. The rules of the engine are stricter there, for example about the backing fields of properties with
	/// initializers.
	/// </remarks>
	/// <param name="lifted">What the machine code means, from <see cref="RecoveryOutcome.Lifted"/>.</param>
	/// <param name="body">A body without branches. Its operands may already be imported.</param>
	public BodyReview Review(LiftedMethod lifted, CilMethodBody body)
	{
		try
		{
			CheckResult result = checker.Check(lifted, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [])));
			return result.Obligation is ProofObligation.None or ProofObligation.AccessibleMembers
				? BodyReview.Proven
				: BodyReview.Refused(StubReason.ProofFailed, ProofObligations.GetText(result.Obligation));
		}
		catch (StubException exception)
		{
			return BodyReview.Refused(exception.Reason, exception.Detail);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return BodyReview.Refused(StubReason.InternalError, exception.GetType().Name);
		}
	}

	/// <summary>
	/// The instances of a generic method, of which at least one has the names of the generic parameters in its code.
	/// </summary>
	private GenericInstances GetInstances(ManagedMethod method)
	{
		GenericInstances instances = methods.FindInstances(method) ?? throw new StubException(StubReason.NoNativeCode);
		if (instances.ForReferences is null && instances.ForAllTypes is null)
		{
			throw new StubException(StubReason.GenericCode, "only code for value types");
		}
		return instances.Count <= limits.Instances ? instances : throw new StubException(StubReason.GenericCode, "too many instances");
	}

	/// <summary>
	/// Compares a body with the code of the other instances of a method.
	/// </summary>
	/// <remarks>
	/// Code for all types is often not understood, because it handles values of an unknown size. It matters as soon as anything in the game
	/// can run it. If nothing can, the body only has to do the same as the code of all other instances.
	/// </remarks>
	/// <param name="instances">The instances.</param>
	/// <param name="first">The one that the body was generated from and compared with.</param>
	/// <param name="body">The body.</param>
	/// <param name="lift">Finds out what the machine code of another instance means.</param>
	/// <param name="isForKnownInstances">Whether the body is accepted although the code for all types is not understood.</param>
	private CheckResult CheckOthers(GenericInstances instances, LiftedMethod first, GeneratedBody body, Func<ManagedMethod, LiftedMethod> lift, out bool isForKnownInstances)
	{
		isForKnownInstances = false;
		foreach (ManagedMethod instance in instances.ForReferences is { } shared && !IsSameCode(shared) ? instances.ForValues.Insert(0, shared) : instances.ForValues)
		{
			if (Check(instance) is { IsAccepted: false } refusal)
			{
				return refusal;
			}
		}
		if (instances.ForAllTypes is not { } forAll || IsSameCode(forAll))
		{
			return CheckResult.Accepted;
		}
		try
		{
			CheckResult result = Check(forAll);
			isForKnownInstances = result.Obligation is ProofObligation.KnownInstructions && !instances.IsForAllTypesNamed;
			return isForKnownInstances ? CheckResult.Accepted : result;
		}
		catch (StubException exception) when (!instances.IsForAllTypesNamed && exception.Reason is not StubReason.InternalError && !StubReasons.IsLimit(exception.Reason))
		{
			isForKnownInstances = true;
			return CheckResult.Accepted;
		}

		bool IsSameCode(ManagedMethod instance)
		{
			return instance == first.Method || methods.GetAddress(instance) == methods.GetAddress(first.Method);
		}

		CheckResult Check(ManagedMethod instance)
		{
			LiftedMethod lifted = lift(instance);
			CheckResult result = checker.CheckInstance(lifted, first, body);
			// What is missing in the code of one instance can be missing in that of another one, too.
			return !result.IsAccepted && AddFacts(lifted) is { } extended ? checker.CheckInstance(extended, first, body) : result;
		}
	}
}
