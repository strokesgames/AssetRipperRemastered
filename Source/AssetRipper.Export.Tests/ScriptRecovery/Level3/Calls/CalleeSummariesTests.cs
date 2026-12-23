using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

internal class CalleeSummariesTests
{
	private readonly EmissionFixture fixture = new();
	private readonly CodeOfTheTest code = new();
	private readonly FixedMethods methods = new();

	private SampleGame Game => fixture.Game;

	[Test]
	public async Task AMethodWithoutEffectsIsEmpty()
	{
		ManagedMethod nothing = Add((terms, recorder) => null);
		ManagedMethod store = Add(CountUp);
		ManagedMethod check = Add((terms, recorder) =>
		{
			recorder.CheckNotNull(0, recorder.Load(terms.FieldAddress(terms.Argument(0, Game.Unit), Game.FindField("Unit", "target")), Game.Unit));
			return null;
		});
		CalleeSummaries summaries = Create();

		using (Assert.Multiple())
		{
			await Assert.That(summaries.IsEmpty(nothing)).IsTrue();
			await Assert.That(summaries.IsEmpty(store)).IsFalse();
			await Assert.That(summaries.IsEmpty(check)).IsFalse().Because("it can throw");
		}
	}

	/// <summary>
	/// A condition can only be decided if one of the arguments in it is known.
	/// </summary>
	[Test]
	public async Task AMeaningKnowsTheArgumentsOfItsConditions()
	{
		ManagedMethod method = Game.FindMethod("Unit", "GetHealth");
		TermFactory terms = new(EngineLimits.Default);
		Term condition = terms.Equal(terms.Load(terms.Memory(0, 0), terms.FieldAddress(terms.Argument(0, Game.Unit), Game.FindField("Unit", "target")), Game.Unit), terms.Argument(2, Game.Unit));
		LiftedBlock first = new(0, 0, [], [], [], [], BlockExit.Branch(condition, new BlockEdge(1, []), new BlockEdge(2, [])));
		CalleeMeaning meaning = new(new LiftedMethod(method, terms, [], [first, new LiftedBlock(1, 0, [], [], [], [], BlockExit.Return(null)), new LiftedBlock(2, 0, [], [], [], [], BlockExit.Return(terms.Argument(1, Game.Unit)))]));

		using (Assert.Multiple())
		{
			await Assert.That(meaning.GetExitArguments(0)).IsEqualTo(0b101UL);
			await Assert.That(meaning.GetExitArguments(1)).IsEqualTo(0UL);
			await Assert.That(meaning.GetExitArguments(2)).IsEqualTo(0b10UL);
			await Assert.That(meaning.IsInCondition(0)).IsTrue();
			await Assert.That(meaning.IsInCondition(1)).IsFalse().Because("it is only returned");
			await Assert.That(meaning.IsInCondition(2)).IsTrue();
			await Assert.That(CalleeMeaning.GetArgumentBit(200)).IsEqualTo(CalleeMeaning.GetArgumentBit(63));
		}
	}

	/// <summary>
	/// Another version of the engine or another platform can have a function that does something.
	/// </summary>
	[Test]
	public async Task NothingIsKnownAboutAFunctionOfTheEngine()
	{
		ManagedMethod nothing = Add((terms, recorder) => null);
		methods.EngineMethods.Add(nothing);
		CalleeSummaries summaries = Create();

		using (Assert.Multiple())
		{
			await Assert.That(summaries.IsEmpty(nothing)).IsFalse();
			await Assert.That(summaries.FindMeaning(nothing)).IsNull();
		}
	}

	[Test]
	public async Task AChainIsEmptyIfAllOfItIs()
	{
		ManagedMethod nothing = Add((terms, recorder) => null);
		ManagedMethod caller = Add((terms, recorder) => Call(terms, recorder, nothing));
		ManagedMethod callerOfBoth = Add((terms, recorder) =>
		{
			Call(terms, recorder, caller);
			return Call(terms, recorder, nothing);
		});
		ManagedMethod store = Add(CountUp);
		ManagedMethod callerOfStore = Add((terms, recorder) =>
		{
			Call(terms, recorder, caller);
			return Call(terms, recorder, store);
		});
		CalleeSummaries summaries = Create();

		using (Assert.Multiple())
		{
			await Assert.That(summaries.IsEmpty(callerOfBoth)).IsTrue();
			await Assert.That(summaries.IsEmpty(callerOfStore)).IsFalse();
			await Assert.That(summaries.IsEmpty(caller)).IsTrue().Because("its caller does not matter");
		}
	}

	/// <summary>
	/// <c>a</c> calls <c>b</c>, which calls <c>c</c>, which calls <c>b</c> again. None of them ends, whoever is asked about first.
	/// </summary>
	[Test]
	[Arguments(0)]
	[Arguments(1)]
	[Arguments(2)]
	public async Task MethodsOnACircleAreNotEmpty(int first)
	{
		ManagedMethod nothing = Add((terms, recorder) => null);
		ManagedMethod[] circle = [.. "abc".Select(name => fixture.AddMethod(name.ToString(), null))];
		int[] callees = [1, 2, 1];
		for (int i = 0; i < circle.Length; i++)
		{
			ManagedMethod callee = circle[callees[i]];
			Set(circle[i], (terms, recorder) =>
			{
				Call(terms, recorder, nothing);
				return Call(terms, recorder, callee);
			});
		}
		CalleeSummaries summaries = Create();

		bool firstAnswer = summaries.IsEmpty(circle[first]);

		using (Assert.Multiple())
		{
			await Assert.That(firstAnswer).IsFalse();
			foreach (ManagedMethod method in circle)
			{
				await Assert.That(summaries.IsEmpty(method)).IsFalse().Because(method.Name);
			}
			await Assert.That(summaries.IsEmpty(nothing)).IsTrue();
		}
	}

	[Test]
	public async Task WhatIsNotKnownIsNotEmpty()
	{
		ManagedMethod withoutCode = fixture.AddMethod("Extern", null);
		ManagedMethod notLifted = Add((terms, recorder) => throw new StubException(StubReason.ExceptionHandler));
		ManagedMethod generic = Game.FindMethod("Box`1", "Get");
		Set(generic, (terms, recorder) => null);
		ManagedMethod loop = fixture.AddMethod("Loop", null);
		methods.Add(0xA000, loop);
		code.Methods.Add(loop, terms => new LiftedMethod(loop, terms, [],
		[
			new LiftedBlock(0, 0, [], [], [], [], BlockExit.Jump(new BlockEdge(1, []))),
			new LiftedBlock(1, 0, [], [], [], [], BlockExit.Branch(terms.IsZero(terms.Argument(0, Game.Unit)), new BlockEdge(1, []), new BlockEdge(2, []))),
			new LiftedBlock(2, 0, [], [], [], [], BlockExit.Return(null)),
		]));
		CalleeSummaries summaries = Create();

		using (Assert.Multiple())
		{
			await Assert.That(summaries.IsEmpty(withoutCode)).IsFalse();
			await Assert.That(summaries.IsEmpty(notLifted)).IsFalse();
			await Assert.That(summaries.IsEmpty(generic)).IsFalse();
			await Assert.That(summaries.IsEmpty(loop)).IsFalse().Because("it may never return");
		}
	}

	/// <summary>
	/// The lifted method takes for granted that the static constructor has run, but calling the method is what runs it.
	/// </summary>
	[Test]
	public async Task RunningAStaticConstructorIsNotNothing()
	{
		TypeDefinition registry = Game.Registry.Definition!;
		ManagedMethod touch = fixture.AddMethod(registry, "Touch", MethodAttributes.Public | MethodAttributes.Static, null);
		Set(touch, (terms, recorder) => null);
		bool isEmpty = Create().IsEmpty(touch);
		registry.IsBeforeFieldInit = true;

		using (Assert.Multiple())
		{
			await Assert.That(isEmpty).IsFalse();
			await Assert.That(Create().IsEmpty(touch)).IsTrue().Because("calling a method of such a type runs nothing");
		}
	}

	[Test]
	public async Task EachMethodIsLiftedOnce()
	{
		ManagedMethod nothing = Add((terms, recorder) => null);
		ManagedMethod caller = Add((terms, recorder) => Call(terms, recorder, nothing));
		CalleeSummaries summaries = Create();
		summaries.IsEmpty(caller);
		summaries.IsEmpty(nothing);
		summaries.IsEmpty(caller);

		await Assert.That(code.LiftCount).IsEqualTo(2);
	}

	private CalleeSummaries Create()
	{
		return new CalleeSummaries(methods, code, code, EngineLimits.Default);
	}

	private Term? Call(TermFactory terms, EffectRecorder recorder, ManagedMethod callee)
	{
		return recorder.Call(0, callee, [terms.Argument(0, Game.Unit)]);
	}

	private Term? CountUp(TermFactory terms, EffectRecorder recorder)
	{
		recorder.Store(0, terms.FieldAddress(null, Game.FindField("Unit", "count")), Game.Int32, terms.Constant(1, 32));
		return null;
	}

	private ManagedMethod Add(Func<TermFactory, EffectRecorder, Term?> lift)
	{
		ManagedMethod method = fixture.AddMethod($"Method{code.Methods.Count}", null);
		Set(method, lift);
		return method;
	}

	private void Set(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		methods.Add(0x1000 + ((ulong)code.Methods.Count * 0x10), method);
		code.Methods.Add(method, terms => EmissionFixture.Lift(method, lift, terms));
	}

	/// <summary>
	/// A lifter for methods that a test wrote.
	/// </summary>
	private sealed class CodeOfTheTest : IMethodCodeReader, IMethodLifter
	{
		public Dictionary<ManagedMethod, Func<TermFactory, LiftedMethod>> Methods { get; } = [];

		public int LiftCount { get; private set; }

		public MethodCode Read(ulong address)
		{
			return new MethodCode(address, [new CodeRange(address, 1)], [[0xC3]], true);
		}

		public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
		{
			LiftCount++;
			return Methods[method](terms);
		}
	}
}
