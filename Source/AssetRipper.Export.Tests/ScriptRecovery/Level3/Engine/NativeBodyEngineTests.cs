using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class NativeBodyEngineTests
{
	private readonly SampleGame game = new();

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task AnAcceptedBodyIsReturned(NativePlatform platform)
	{
		SampleBinary binary = new(game, platform);
		SampleParts parts = new(game);
		NativeBodyEngine engine = new(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default);

		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				RecoveryOutcome outcome = engine.Recover(sample.Method);

				await Assert.That(outcome.IsRecovered).IsTrue().Because($"{sample}: {outcome.Reason} {outcome.Detail}");
			}
		}
	}

	/// <summary>
	/// The code of such a method looks for a function by the name of the method. That must not become a method that calls itself.
	/// </summary>
	[Test]
	public async Task AMethodWithoutABodyInItsSourceIsAStub()
	{
		SampleBinary binary = new(game, NativePlatform.Windows);
		SampleParts parts = new(game);
		ManagedMethod method = SampleMethods.GetAll(game)[0].Method;
		binary.EngineMethods.Add(method);

		RecoveryOutcome outcome = new NativeBodyEngine(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default).Recover(method);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsFalse();
			await Assert.That(outcome.Reason).IsEqualTo(StubReason.NoManagedCode);
		}
	}

	[Test]
	public async Task ARejectedBodyIsAStub()
	{
		SampleParts parts = new(game);
		parts.Result = CheckResult.Rejected(ProofObligation.SameEffects, "a store is missing");

		RecoveryOutcome outcome = Recover(parts);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsFalse();
			await Assert.That(outcome.Reason).IsEqualTo(StubReason.ProofFailed);
			await Assert.That(outcome.Detail).IsEqualTo("effects differ");
		}
	}

	/// <summary>
	/// A body whose loops look nicer is worth a try, but the plain one counts if that fails.
	/// </summary>
	[Test]
	public async Task ABodyWithChangedLoopsHasAPlainOneBehindIt()
	{
		SampleParts parts = new(game);
		parts.HasChangedLoops = true;
		RecoveryOutcome outcome = Recover(parts);
		SampleParts others = new(game);
		others.HasChangedLoops = true;
		others.Result = CheckResult.Rejected(ProofObligation.SameEffects, "a store is missing");
		RecoveryOutcome refused = Recover(others);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsTrue();
			await Assert.That(outcome.Body!.HasChangedLoops).IsFalse();
			await Assert.That(parts.GeneratedCount).IsEqualTo(2);
			await Assert.That(refused.Reason).IsEqualTo(StubReason.ProofFailed);
			await Assert.That(others.GeneratedCount).IsEqualTo(2);
		}
	}

	/// <summary>
	/// If an exception goes on by itself, the body gets a <c>finally</c> block first. A body without one is only the second choice, and if
	/// both fail, the reason is that of the first.
	/// </summary>
	[Test]
	[Arguments(false, false, false, StubReason.ExceptionHandler, 2)]
	[Arguments(false, true, true, null, 2)]
	[Arguments(true, true, true, null, 1)]
	public async Task ABodyWithAFinallyBlockComesFirst(bool canPassOn, bool canThrow, bool isRecovered, StubReason? reason, int count)
	{
		PassingParts parts = new(game, canPassOn, canThrow);
		SampleBinary binary = new(game, NativePlatform.Windows);
		RecoveryOutcome outcome = new NativeBodyEngine(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default).Recover(game.FindMethod("Unit", "SetHealth"));

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsEqualTo(isRecovered);
			await Assert.That(outcome.IsRecovered ? (StubReason?)null : outcome.Reason).IsEqualTo(reason);
			await Assert.That(parts.GeneratedCount).IsEqualTo(count);
		}
	}

	/// <summary>
	/// If no <c>finally</c> block comes out, the exception gets its own copy of the code before the block is given up.
	/// </summary>
	[Test]
	public async Task ACopyOfTheCodeCanShowTheFinallyBlock()
	{
		PassingParts parts = new(game, false, true) { HasCopies = true };
		SampleBinary binary = new(game, NativePlatform.Windows);
		RecoveryOutcome outcome = new NativeBodyEngine(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default).Recover(game.FindMethod("Unit", "SetHealth"));

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsTrue();
			await Assert.That(parts.PassedOnFromCopy).IsTrue();
			await Assert.That(parts.GeneratedCount).IsEqualTo(2);
		}
	}

	/// <summary>
	/// A plan with a <c>finally</c> block that does not fit the method says nothing about the method. If no other attempt gives a body,
	/// the reason is that of the attempt without the plan.
	/// </summary>
	[Test]
	public async Task APlanThatDoesNotFitIsNotTheReason()
	{
		PassingParts parts = new(game, false, false) { IsUnplaced = true };
		SampleBinary binary = new(game, NativePlatform.Windows);
		RecoveryOutcome outcome = new NativeBodyEngine(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default).Recover(game.FindMethod("Unit", "SetHealth"));

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsFalse();
			await Assert.That(outcome.Reason).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(parts.GeneratedCount).IsEqualTo(2);
		}
	}

	[Test]
	public async Task AReasonFromAPartIsKept()
	{
		SampleParts parts = new(game);
		parts.Failure = new StubException(StubReason.UnsupportedInstruction, "Cpuid");

		RecoveryOutcome outcome = Recover(parts);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsFalse();
			await Assert.That(outcome.Reason).IsEqualTo(StubReason.UnsupportedInstruction);
			await Assert.That(outcome.Detail).IsEqualTo("Cpuid");
		}
	}

	[Test]
	public async Task AMistakeInAPartCostsOneMethod()
	{
		SampleParts parts = new(game);
		parts.Failure = new KeyNotFoundException("address 1234");

		RecoveryOutcome outcome = Recover(parts);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.Reason).IsEqualTo(StubReason.InternalError);
			await Assert.That(outcome.Detail).IsEqualTo(nameof(KeyNotFoundException));
		}
	}

	[Test]
	public async Task AMalformedMeaningIsNotGenerated()
	{
		SampleParts parts = new(game);
		parts.IsMalformed = true;

		RecoveryOutcome outcome = Recover(parts);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.Reason).IsEqualTo(StubReason.InternalError);
			await Assert.That(parts.GeneratedCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task MethodsWithoutCodeAreStubs()
	{
		SampleBinary binary = new(game, NativePlatform.Windows);
		SampleParts parts = new(game);
		NativeBodyEngine engine = new(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default);

		using (Assert.Multiple())
		{
			await Assert.That(engine.Recover(game.FindMethod("Unit", "AddTo")).Reason).IsEqualTo(StubReason.NoNativeCode);
			await Assert.That(engine.Recover(game.FindMethod("Box`1", "Get")).Reason).IsEqualTo(StubReason.NoNativeCode);
		}
	}

	/// <summary>
	/// What the checker does not understand is refused too.
	/// </summary>
	[Test]
	public async Task ABodyFromElsewhereIsProvenOrRefused()
	{
		SampleParts parts = new(game);

		using (Assert.Multiple())
		{
			await Assert.That(Review(parts)).IsSameReferenceAs(BodyReview.Proven);
			parts.Result = CheckResult.Rejected(ProofObligation.AccessibleMembers, "a hidden member");
			await Assert.That(Review(parts)).IsSameReferenceAs(BodyReview.Proven).Because("it does the same");
			parts.Result = CheckResult.Rejected(ProofObligation.SameEffects, "a store is missing");
			await Assert.That(Review(parts)).IsEqualTo(BodyReview.Refused(StubReason.ProofFailed, "effects differ"));
			parts.Result = CheckResult.Rejected(ProofObligation.KnownInstructions, "cpblk");
			await Assert.That(Review(parts)).IsEqualTo(BodyReview.Refused(StubReason.ProofFailed, "unknown IL instruction"));
			parts.CheckFailure = new StubException(StubReason.WorkLimit);
			await Assert.That(Review(parts)).IsEqualTo(BodyReview.Refused(StubReason.WorkLimit, null));
			parts.CheckFailure = new KeyNotFoundException();
			await Assert.That(Review(parts)).IsEqualTo(BodyReview.Refused(StubReason.InternalError, nameof(KeyNotFoundException)));
		}
	}

	/// <summary>
	/// Without a meaning of the machine code, nothing can be compared with it. The reason can even prove that a body is wrong, for
	/// example a call that skips an override. And the code of a handler is not reachable from the entry, so no other check would notice
	/// that it is missing.
	/// </summary>
	[Test]
	[Arguments(StubReason.ExceptionHandler)]
	[Arguments(StubReason.UnknownUnwindInformation)]
	[Arguments(StubReason.DirectCallToOverridableMethod)]
	public async Task WithoutAMeaningThereIsNothingToCompare(object reason)
	{
		SampleParts parts = new(game);
		parts.Failure = new StubException((StubReason)reason);

		await Assert.That(Recover(parts).Lifted).IsNull();
	}

	[Test]
	public async Task TheMeaningIsKeptIfNoBodyIsAccepted()
	{
		SampleParts parts = new(game);
		parts.Result = CheckResult.Rejected(ProofObligation.SameEffects, "a store is missing");

		using (Assert.Multiple())
		{
			await Assert.That(Recover(parts).Lifted).IsNotNull();
			parts.CheckFailure = new KeyNotFoundException();
			await Assert.That(Recover(parts).Lifted).IsNotNull();
			await Assert.That(Recover(new SampleParts(game)).Lifted).IsNull().Because("there is a body");
		}
	}

	[Test]
	public async Task AnAcceptedBodySaysHowItsCalleesWereFound()
	{
		SampleParts parts = new(game);
		SampleBinary binary = new(game, NativePlatform.Windows);
		NativeBodyEngine engine = new(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default);
		SampleMethod caller = SampleMethods.GetAll(game).First(s => s.Lift(new TermFactory(EngineLimits.Default)).Blocks[0].Effects.Any(e => e.Kind is EffectKind.Call));

		using (Assert.Multiple())
		{
			await Assert.That(engine.Recover(caller.Method).Callees).IsNotEmpty();
			await Assert.That(engine.Recover(game.FindMethod("Unit", "GetHealth")).Callees).IsEmpty();
		}
	}

	private BodyReview Review(SampleParts parts)
	{
		SampleBinary binary = new(game, NativePlatform.Windows);
		NativeBodyEngine engine = new(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default);
		LiftedMethod lifted = parts.Lift(game.FindMethod("Unit", "SetHealth"), new MethodCode(0, [], [], true), new TermFactory(EngineLimits.Default));
		return engine.Review(lifted, new CilMethodBody());
	}

	private RecoveryOutcome Recover(SampleParts parts)
	{
		SampleBinary binary = new(game, NativePlatform.Windows);
		NativeBodyEngine engine = new(binary, new LiftedMethods(binary, binary, parts, EngineLimits.Default), parts, parts, EngineLimits.Default);
		return engine.Recover(game.FindMethod("Unit", "SetHealth"));
	}

	/// <summary>
	/// The parts for a method in which an exception goes on behind a block. The generator can write it as a <c>finally</c> block or not, and
	/// as a <c>throw</c> or not.
	/// </summary>
	private sealed class PassingParts(SampleGame game, bool canPassOn, bool canThrow) : IMethodLifter, IBodyGenerator, IBodyChecker
	{
		private readonly ProofSample sample = new ProofSamplesWithHandlers(game, new ProofSamples(game)).Shared();

		private TermFactory? copy;

		public int GeneratedCount { get; private set; }

		/// <summary>
		/// Whether there is a second form of the machine code, for which the generator can write a <c>finally</c> block in any case.
		/// </summary>
		public bool HasCopies { get; init; }

		/// <summary>
		/// Whether a body with a <c>finally</c> block came from that form.
		/// </summary>
		public bool PassedOnFromCopy { get; private set; }

		/// <summary>
		/// Whether the exception that goes on lies outside of every handler for the generator.
		/// </summary>
		public bool IsUnplaced { get; init; }

		public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
		{
			return sample.Lift(terms);
		}

		public LiftedMethod? TryLiftSeparated(ManagedMethod method, MethodCode code, TermFactory terms)
		{
			copy = terms;
			return HasCopies ? sample.Lift(terms) : null;
		}

		public GeneratedBody Generate(LiftedMethod method, bool isPlain = false)
		{
			GeneratedCount++;
			bool isPassedOn = method.Blocks.Any(b => b.Exit.Kind is BlockExitKind.Rethrow);
			if (isPassedOn && method.Terms == copy)
			{
				PassedOnFromCopy = true;
				return SampleMethods.GetAll(game)[0].Generate();
			}
			if (isPassedOn && IsUnplaced)
			{
				throw new UnplacedRethrowException();
			}
			return (isPassedOn ? canPassOn : canThrow)
				? SampleMethods.GetAll(game)[0].Generate()
				: throw new StubException(isPassedOn ? StubReason.ExceptionHandler : StubReason.NotExpressible);
		}

		public CheckResult Check(LiftedMethod method, GeneratedBody body)
		{
			return CheckResult.Accepted;
		}

		public CheckResult CheckInstance(LiftedMethod instance, LiftedMethod original, GeneratedBody body)
		{
			return CheckResult.Accepted;
		}
	}

	/// <summary>
	/// A lifter, generator and checker that know the answers.
	/// </summary>
	private sealed class SampleParts : IMethodLifter, IBodyGenerator, IBodyChecker
	{
		private readonly SampleGame game;

		public CheckResult Result { get; set; } = CheckResult.Accepted;

		public Exception? Failure { get; set; }

		public Exception? CheckFailure { get; set; }

		public bool IsMalformed { get; set; }

		/// <summary>
		/// Whether the first body has changed loops, which are refused here.
		/// </summary>
		public bool HasChangedLoops { get; set; }

		public int GeneratedCount { get; private set; }

		public SampleParts(SampleGame game)
		{
			this.game = game;
		}

		public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
		{
			if (Failure is not null)
			{
				throw Failure;
			}
			return IsMalformed ? new LiftedMethod(method, terms, [], []) : Find(method).Lift(terms);
		}

		public GeneratedBody Generate(LiftedMethod method, bool isPlain = false)
		{
			GeneratedCount++;
			return Find(method.Method).Generate() with { HasChangedLoops = HasChangedLoops && !isPlain };
		}

		public CheckResult Check(LiftedMethod method, GeneratedBody body)
		{
			return CheckFailure is not null ? throw CheckFailure
				: body.HasChangedLoops ? CheckResult.Rejected(ProofObligation.CutCycles, "a loop has no cut point")
				: Result;
		}

		public CheckResult CheckInstance(LiftedMethod instance, LiftedMethod original, GeneratedBody body)
		{
			return Check(instance, body);
		}

		private SampleMethod Find(ManagedMethod method)
		{
			return SampleMethods.GetAll(game).Single(s => s.Method == method);
		}
	}
}
