using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

internal class NativeBodyRecoveryTests
{
	private const string Name = "Unit::Enlist";
	private readonly MethodDefinition method = new SampleGame().FindMethod("Unit", "Enlist").Definition;
	private readonly CilMethodBody stub = CreateBody(1);
	private readonly CilMethodBody matched = CreateBody(2);
	private readonly Level3RecoveryReport report = new();
	private int matchCount;

	public NativeBodyRecoveryTests()
	{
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
		string? pattern = Recover(RecoveryOutcome.Stub(StubReason.InaccessibleMember, null), BodyReview.Proven);

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo("field store");
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(matched);
			await Assert.That(report.UnprovenBodies).IsEmpty();
			await Assert.That(report.RefusedBodies).IsEmpty();
		}
	}

	[Test]
	public async Task AMatchedBodyThatDoesSomethingElseIsAStubAgain()
	{
		string? pattern = Recover(RecoveryOutcome.Stub(StubReason.ControlFlow, null), new BodyReview(BodyVerdict.Refused, StubReason.ProofFailed, "effects differ"));

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsNull();
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(stub);
			await Assert.That(report.RefusedBodies.Single()).IsEqualTo((Name, "field store: proof failed: effects differ"));
			await Assert.That(report.StubsByReason.Single()).IsEqualTo(new KeyValuePair<string, int>("proof failed", 1));
		}
	}

	[Test]
	public async Task AMatchedBodyThatCannotBeJudgedStaysAndIsListed()
	{
		string? pattern = Recover(RecoveryOutcome.Stub(StubReason.UnknownTypeLayout, "A"), new BodyReview(BodyVerdict.Undecided, StubReason.UnknownTypeLayout, "A"));

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo("field store");
			await Assert.That(method.CilMethodBody).IsSameReferenceAs(matched);
			await Assert.That(report.UnprovenBodies.Single()).IsEqualTo((Name, "unknown type layout: A"));
			await Assert.That(report.StubsByReason).IsEmpty();
		}
	}

	[Test]
	public async Task AStubHasTheReasonOfTheEngine()
	{
		NativeBodyRecovery recovery = new((_, _) => new NativeMethodRecovery.Result(null, "call", true), _ => RecoveryOutcome.Stub(StubReason.WorkLimit, null), _ => BodyReview.Proven, report);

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
		NativeBodyRecovery recovery = new((_, _) => new NativeMethodRecovery.Result(null, "call", true), _ => RecoveryOutcome.Stub(StubReason.ProofFailed, "result differs"), _ => BodyReview.Proven, report);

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
			await Assert.That(report.UnprovenBodies).IsEmpty();
		}
	}

	private string? Recover(RecoveryOutcome outcome, BodyReview review)
	{
		return new NativeBodyRecovery(Match, _ => outcome, _ => review, report).Recover(method, null!, Name);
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
