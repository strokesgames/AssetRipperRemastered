using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Loops whose condition the compiler has moved to the end. All of them are <c>for</c> loops over a counter that add something up.
/// </summary>
internal class LoopConditionsTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private SampleGame Game => fixture.Game;

	private Term Unit => terms.Argument(1, Game.Unit);

	private Term Count => terms.Argument(2, Game.Int32);

	[Test]
	public async Task TwoTestsOfTheSameConditionBecomeOne()
	{
		string source = fixture.Print(CreateLoop(terms.Less(true, terms.Constant(0, 32), Count), 0, Count, 0));

		await Assert.That(source).IsEqualTo("int num = 0;\nfor (int i = 0; i < P_1; i++)\n{\nnum += P_0.GetHealth();\n}\nreturn num;");
	}

	/// <summary>
	/// The compiler knows that the first round happens, so there is no test before the loop.
	/// </summary>
	[Test]
	public async Task LoopThatAlwaysStartsNeedsNoFirstTest()
	{
		string source = fixture.Print(CreateLoop(null, 0, terms.Constant(10, 32), 0));

		await Assert.That(source).IsEqualTo("int num = 0;\nfor (int i = 0; i < 10; i++)\n{\nnum += P_0.GetHealth();\n}\nreturn num;");
	}

	/// <summary>
	/// If the first test asks something else, if the loop would not start at all, or if a method without a round returns something
	/// else, the loop stays as the machine code has it.
	/// </summary>
	[Test]
	[Arguments(1, 0, 0)]
	[Arguments(0, 0, 7)]
	[Arguments(0, 1, 0)]
	public async Task LoopWithAnotherFirstTestStaysAsItIs(int limit, int start, int result)
	{
		string source = fixture.Print(CreateLoop(terms.Less(true, terms.Constant((uint)limit, 32), Count), start, Count, result));

		await Assert.That(source).Contains("do\n{\n").And.Contains("GetHealth();\nnum").And.Contains("++;\n}\nwhile (num");
	}

	[Test]
	public async Task LoopThatDoesNotStartWithItsConditionStaysAsItIs()
	{
		string source = fixture.Print(CreateLoop(null, 10, terms.Constant(10, 32), 0));

		await Assert.That(source).Contains("do\n{\n").And.Contains("GetHealth();\nnum").And.Contains("++;\n}\nwhile (num");
	}

	/// <summary>
	/// The first test is alone in its block, so the IL of that block starts where every round starts, too.
	/// </summary>
	[Test]
	public async Task FirstTestCanBeAloneInItsBlock()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Unit, Game.Int32);
		Term start = terms.Symbol(2, 0, 32, Game.Int32);
		Term counter = terms.Symbol(3, 0, 32, Game.Int32);
		Term total = terms.Symbol(3, 1, 32, Game.Int32);
		Term sum = terms.Symbol(4, 0, 32, Game.Int32);
		Term zero = terms.Constant(0, 32);
		Term newTotal = terms.Add(total, counter);
		Term newCounter = terms.Add(counter, terms.Constant(1, 32));
		EffectRecorder tick = new(terms, 1, [], []);
		tick.CheckNotNull(0, Unit);
		tick.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [Unit]);
		LiftedMethod lifted = new(method, terms, [],
		[
			CreateBlock(0, [], [], [], BlockExit.Branch(terms.IsZero(Unit), new BlockEdge(2, [zero]), new BlockEdge(1, []))),
			CreateBlock(1, [], [], tick.Effects, BlockExit.Jump(new BlockEdge(2, [terms.Constant(3, 32)]))),
			CreateBlock(2, [start], [], [], BlockExit.Branch(terms.Less(true, start, Count), new BlockEdge(3, [start, zero]), new BlockEdge(4, [zero]))),
			CreateBlock(3, [counter, total], [], [], BlockExit.Branch(terms.Less(true, newCounter, Count), new BlockEdge(3, [newCounter, newTotal]), new BlockEdge(4, [newTotal]))),
			CreateBlock(4, [sum], [], [], BlockExit.Return(sum)),
		]);

		string source = fixture.Print(lifted);

		await Assert.That(source).Contains("i < P_1; i++)\n{\nnum += i;\n}\nreturn num;");
	}

	/// <summary>
	/// A loop of machine code: a test, a null check that is the same in every round, and the rounds with the test at the end.
	/// </summary>
	/// <param name="condition">The test before the loop, or null if there is none.</param>
	/// <param name="start">Where the counter starts.</param>
	/// <param name="limit">Where the counter ends.</param>
	/// <param name="result">What the method returns if there is no round.</param>
	private LiftedMethod CreateLoop(Term? condition, int start, Term limit, int result)
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Unit, Game.Int32);
		Term counter = terms.Symbol(2, 0, 32, Game.Int32);
		Term total = terms.Symbol(2, 1, 32, Game.Int32);
		Term sum = terms.Symbol(3, 0, 32, Game.Int32);
		EffectRecorder check = new(terms, 1, [], []);
		check.CheckNotNull(0, Unit);
		EffectRecorder round = new(terms, 2, [Unit], []);
		Term newTotal = terms.Add(total, round.Call(0, Game.FindMethod("Unit", "GetHealth"), [Unit])!);
		Term newCounter = terms.Add(counter, terms.Constant(1, 32));
		return new LiftedMethod(method, terms, [],
		[
			CreateBlock(0, [], [], [], condition is null ? BlockExit.Jump(new BlockEdge(1, [])) : BlockExit.Branch(condition, new BlockEdge(1, []), new BlockEdge(3, [terms.Constant((uint)result, 32)]))),
			CreateBlock(1, [], [], check.Effects, BlockExit.Jump(new BlockEdge(2, [terms.Constant((uint)start, 32), terms.Constant(0, 32)]))),
			CreateBlock(2, [counter, total], [Unit], round.Effects, BlockExit.Branch(terms.Less(true, newCounter, limit), new BlockEdge(2, [newCounter, newTotal]), new BlockEdge(3, [newTotal]))),
			CreateBlock(3, [sum], [], [], BlockExit.Return(sum)),
		]);
	}

	private static LiftedBlock CreateBlock(int index, ImmutableArray<Term> parameters, ImmutableArray<Term> nonNull, IReadOnlyList<Effect> effects, BlockExit exit)
	{
		return new LiftedBlock(index, (ulong)index, parameters, nonNull, [], [.. effects], exit);
	}
}
