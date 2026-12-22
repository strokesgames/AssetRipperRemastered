using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

internal class NativeBodyRecoveryTests
{
	private const string Name = "Unit::Enlist";
	private readonly SampleGame game = new();
	private readonly MethodDefinition method;
	private readonly CilMethodBody stub = CreateBody(1);
	private readonly CilMethodBody matched = CreateBody(2);
	private readonly Level3RecoveryReport report = new();
	private int matchCount;

	public NativeBodyRecoveryTests()
	{
		method = game.FindMethod("Unit", "Enlist").Definition;
		method.CilMethodBody = stub;
	}

	[Test]
	public async Task AProvenBodyNeedsNoPattern()
	{
		RecoveryOutcome outcome = RecoveryOutcome.Recovered(new GeneratedBody(CreateBody(3), new Witness([], [], [])), [CalleeEvidence.SoleOwner, CalleeEvidence.None, CalleeEvidence.SoleOwner]);

		string? pattern = Recover(outcome, BodyReview.Proven);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo(NativeBodyRecovery.EnginePattern);
			await Assert.That(matchCount).IsEqualTo(0);
			await Assert.That(report.CalleesByEvidence.Single()).IsEqualTo(new KeyValuePair<string, int>("SoleOwner", 2));
			await Assert.That(report.MethodsByConfidence[RecoveryConfidence.Stub]).IsEqualTo(0);
		}
	}

	[Test]
	public async Task AMatchedBodyThatDoesTheSameStays()
	{
		string? pattern = Recover(RecoveryOutcome.Stub(StubReason.InaccessibleMember, null, Lift()), BodyReview.Proven);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo("field store");
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(matched);
			await Assert.That(report.RefusedBodies).IsEmpty();
		}
	}

	[Test]
	public async Task AMatchedBodyWithoutAProofIsAStubAgain()
	{
		string? pattern = Recover(RecoveryOutcome.Stub(StubReason.ControlFlow, null, Lift()), BodyReview.Refused(StubReason.ProofFailed, "effects differ"));

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsNull();
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(stub);
			await Assert.That(report.RefusedBodies.Single()).IsEqualTo((Name, "field store: proof failed: effects differ"));
			await Assert.That(report.StubsByReason.Single()).IsEqualTo(new KeyValuePair<string, int>("proof failed", 1));
		}
	}

	[Test]
	public async Task AStubHasTheReasonOfTheEngine()
	{
		NativeBodyRecovery recovery = new((_, _) => new NativeMethodRecovery.Result(null, "call", true), _ => RecoveryOutcome.Stub(StubReason.WorkLimit, null), (_, _) => BodyReview.Proven, report);

		string? pattern = recovery.Recover(method, null!, Name);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsNull();
			await Assert.That(report.StubsByReason.Single()).IsEqualTo(new KeyValuePair<string, int>("too much work", 1));
			await Assert.That(report.LimitsHit.Single()).IsEqualTo(new KeyValuePair<string, int>("too much work", 1));
			await Assert.That(report.RejectedMethods.Single()).IsEqualTo((Name, "too much work"));
		}
	}

	[Test]
	public async Task ABodyWithoutAProofIsListedAsRefused()
	{
		NativeBodyRecovery recovery = new((_, _) => new NativeMethodRecovery.Result(null, "call", true), _ => RecoveryOutcome.Stub(StubReason.ProofFailed, "result differs"), (_, _) => BodyReview.Proven, report);

		recovery.Recover(method, null!, Name);

		using (Assert.Multiple())
		{
			await Assert.That(report.RefusedBodies.Single()).IsEqualTo((Name, "proof failed: result differs"));
			await Assert.That(report.LimitsHit).IsEmpty();
		}
	}

	/// <summary>
	/// Binaries for other systems have x86-64 code too, but nothing is known about their format.
	/// </summary>
	[Test]
	public async Task WithoutAnEnginePatternsWorkAsBefore()
	{
		NativeBodyRecovery recovery = new(Match, null, null, report);
		NativeBodyRecovery failing = new((_, _) => new NativeMethodRecovery.Result(null, "call", true), null, null, report);

		string? pattern = recovery.Recover(method, null!, Name);
		string? none = failing.Recover(method, null!, Name);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo("field store");
			await Assert.That(none).IsNull();
			await Assert.That(report.StubsByReason.Single()).IsEqualTo(new KeyValuePair<string, int>("call", 1));
			await Assert.That(report.RefusedBodies).IsEmpty();
		}
	}

	[Test]
	public async Task AnUnsupportedBinaryIsLeftToThePatterns()
	{
		string? pattern = NativeBodyRecovery.Create(Match, () => null, report).Recover(method, null!, Name);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo("field store");
			await Assert.That(report.EngineAvailable).IsFalse();
			await Assert.That(report.EngineNote).Contains("only simple methods");
		}
	}

	/// <summary>
	/// If the engine cannot read the file, nobody has looked for exception handlers, and nothing can be proven.
	/// </summary>
	[Test]
	public async Task ADamagedBinaryGivesNoBodies()
	{
		string? pattern = NativeBodyRecovery.Create(Match, () => throw new InvalidDataException(), report).Recover(method, null!, Name);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsNull();
			await Assert.That(matchCount).IsEqualTo(0);
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(stub);
			await Assert.That(report.EngineAvailable).IsFalse();
			await Assert.That(report.EngineNote).Contains(nameof(InvalidDataException));
			await Assert.That(report.StubsByReason.Single()).IsEqualTo(new KeyValuePair<string, int>("unreadable binary", 1));
		}
	}

	/// <summary>
	/// No body could be proven, so looking for one would only take time.
	/// </summary>
	[Test]
	public async Task WithoutAMeaningNoPatternIsTried()
	{
		string? pattern = Recover(RecoveryOutcome.Stub(StubReason.ExceptionHandler, null), BodyReview.Proven);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsNull();
			await Assert.That(matchCount).IsEqualTo(0);
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(stub);
			await Assert.That(report.StubsByReason.Single()).IsEqualTo(new KeyValuePair<string, int>("exception handler", 1));
		}
	}

	private LiftedMethod Lift()
	{
		return SampleMethods.GetAll(game)[0].Lift(new TermFactory(EngineLimits.Default));
	}

	private string? Recover(RecoveryOutcome outcome, BodyReview review)
	{
		return new NativeBodyRecovery(Match, _ => outcome, (_, _) => review, report).Recover(method, null!, Name);
	}

	private NativeMethodRecovery.Result Match(MethodDefinition definition, object? context)
	{
		matchCount++;
		definition.CilMethodBody = matched;
		return new NativeMethodRecovery.Result("field store", null, true);
	}

	private static CilMethodBody CreateBody(int length)
	{
		CilMethodBody body = new();
		for (int i = 1; i < length; i++)
		{
			body.Instructions.Add(CilOpCodes.Nop);
		}
		body.Instructions.Add(CilOpCodes.Ret);
		return body;
	}
}
