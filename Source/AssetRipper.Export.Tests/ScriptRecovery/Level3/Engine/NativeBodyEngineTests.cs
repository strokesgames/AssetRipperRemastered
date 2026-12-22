using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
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
		NativeBodyEngine engine = new(binary, binary, parts, parts, parts, EngineLimits.Default);

		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				RecoveryOutcome outcome = engine.Recover(sample.Method);

				await Assert.That(outcome.IsRecovered).IsTrue().Because($"{sample}: {outcome.Reason} {outcome.Detail}");
			}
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
	public async Task MethodsWithoutCodeAndGenericMethodsAreStubs()
	{
		SampleBinary binary = new(game, NativePlatform.Windows);
		SampleParts parts = new(game);
		NativeBodyEngine engine = new(binary, binary, parts, parts, parts, EngineLimits.Default);

		using (Assert.Multiple())
		{
			await Assert.That(engine.Recover(game.FindMethod("Unit", "AddTo")).Reason).IsEqualTo(StubReason.NoNativeCode);
			await Assert.That(engine.Recover(game.FindMethod("Box`1", "Get")).Reason).IsEqualTo(StubReason.GenericCode);
		}
	}

	private RecoveryOutcome Recover(SampleParts parts)
	{
		SampleBinary binary = new(game, NativePlatform.Windows);
		NativeBodyEngine engine = new(binary, binary, parts, parts, parts, EngineLimits.Default);
		return engine.Recover(game.FindMethod("Unit", "SetHealth"));
	}

	/// <summary>
	/// A lifter, generator and checker that know the answers.
	/// </summary>
	private sealed class SampleParts : IMethodLifter, IBodyGenerator, IBodyChecker
	{
		private readonly SampleGame game;

		public CheckResult Result { get; set; } = CheckResult.Accepted;

		public Exception? Failure { get; set; }

		public bool IsMalformed { get; set; }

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

		public GeneratedBody Generate(LiftedMethod method)
		{
			GeneratedCount++;
			return Find(method.Method).Generate();
		}

		public CheckResult Check(LiftedMethod method, GeneratedBody body)
		{
			return Result;
		}

		private SampleMethod Find(ManagedMethod method)
		{
			return SampleMethods.GetAll(game).Single(s => s.Method == method);
		}
	}
}
