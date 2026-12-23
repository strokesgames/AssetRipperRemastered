using AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class LiftedMethodsTests
{
	private readonly EmissionFixture fixture = new();
	private readonly CountingLifter lifter = new();
	private readonly FixedMethods methods = new();
	private readonly LiftedMethods lifted;
	private readonly ManagedMethod method;

	private SampleGame Game => fixture.Game;

	public LiftedMethodsTests()
	{
		lifted = new LiftedMethods(methods, lifter, lifter, EngineLimits.Default);
		method = fixture.AddMethod("Heal", null);
		methods.Add(0x1000, method);
		lifter.Lift = terms => EmissionFixture.Lift(method, (t, recorder) =>
		{
			recorder.Store(0, t.FieldAddress(t.Argument(0, Game.Unit), Game.FindField("Unit", "health")), Game.Int32, t.Constant(100, 32));
			return null;
		}, terms);
	}

	/// <summary>
	/// Lifting is most of the work, and nearly every method is wanted twice.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task WhoeverComesFirstLiftsForBoth(bool isRecoveredFirst)
	{
		LiftedMethod? own = isRecoveredFirst ? lifted.Lift(method) : null;
		CalleeMeaning? meaning = lifted.FindMeaning(method);
		own ??= lifted.Lift(method);

		using (Assert.Multiple())
		{
			await Assert.That(lifter.Count).IsEqualTo(1);
			await Assert.That(meaning).IsNotNull();
			await Assert.That(meaning!.Method.Blocks[0].Effects[0].IsSameAs(own.Blocks[0].Effects[0])).IsTrue();
		}
	}

	/// <summary>
	/// The recovery creates new terms, and other threads use the meaning at the same time.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task NobodySharesHisFactory(bool isRecoveredFirst)
	{
		LiftedMethod? own = isRecoveredFirst ? lifted.Lift(method) : null;
		CalleeMeaning meaning = lifted.FindMeaning(method)!;
		own ??= lifted.Lift(method);
		int count = meaning.Method.Terms.Count;
		own.Terms.StringLiteral("new");

		using (Assert.Multiple())
		{
			await Assert.That(own.Terms).IsNotSameReferenceAs(meaning.Method.Terms);
			await Assert.That(meaning.Method.Terms.Count).IsEqualTo(count);
			await Assert.That(own.Terms.Count).IsEqualTo(lifter.LastCount + 1).Because("the terms are those of a method that was lifted just now");
		}
	}

	/// <summary>
	/// After the first time, the terms belong to whoever got them.
	/// </summary>
	[Test]
	public async Task AMethodIsLiftedAgainForTheSecondRecovery()
	{
		LiftedMethod first = lifted.Lift(method);
		LiftedMethod second = lifted.Lift(method);

		using (Assert.Multiple())
		{
			await Assert.That(lifter.Count).IsEqualTo(2);
			await Assert.That(second.Terms).IsNotSameReferenceAs(first.Terms);
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AFailureHasTheSameReasonForBoth(bool isRecoveredFirst)
	{
		lifter.Lift = _ => throw new StubException(StubReason.JumpTable, "somewhere");
		CalleeMeaning? meaning = null;
		if (!isRecoveredFirst)
		{
			meaning = lifted.FindMeaning(method);
		}
		StubException? exception = await Assert.That(() => lifted.Lift(method)).Throws<StubException>();
		meaning ??= lifted.FindMeaning(method);

		using (Assert.Multiple())
		{
			await Assert.That(meaning).IsNull();
			await Assert.That(exception!.Reason).IsEqualTo(StubReason.JumpTable);
			await Assert.That(exception.Detail).IsEqualTo("somewhere");
			await Assert.That(lifter.Count).IsEqualTo(1);
		}
	}

	/// <summary>
	/// What is too large for a callee can still be recovered.
	/// </summary>
	[Test]
	public async Task ALargeMethodHasNoMeaning()
	{
		lifter.Size = 2000;
		CalleeMeaning? before = lifted.FindMeaning(method);
		LiftedMethod own = lifted.Lift(method);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsNull();
			await Assert.That(lifted.FindMeaning(method)).IsNull();
			await Assert.That(own.Method).IsSameReferenceAs(method);
			await Assert.That(lifter.Count).IsEqualTo(1);
		}
	}

	private sealed class CountingLifter : IMethodCodeReader, IMethodLifter
	{
		public Func<TermFactory, LiftedMethod> Lift { get; set; } = _ => throw new InvalidOperationException();

		public int Size { get; set; } = 1;

		public int Count { get; private set; }

		/// <summary>
		/// The number of terms of the last method.
		/// </summary>
		public int LastCount { get; private set; }

		public MethodCode Read(ulong address)
		{
			return new MethodCode(address, [new CodeRange(address, (uint)Size)], [[.. new byte[Size]]], true);
		}

		LiftedMethod IMethodLifter.Lift(ManagedMethod method, MethodCode code, TermFactory terms)
		{
			Count++;
			LiftedMethod result = Lift(terms);
			LiftedMethodValidator.FindProblem(result);
			LastCount = terms.Count;
			return result;
		}
	}
}
