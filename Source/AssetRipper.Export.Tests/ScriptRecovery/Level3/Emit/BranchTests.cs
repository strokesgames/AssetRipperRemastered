using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// How methods with several blocks look in the source code that the decompiler prints.
/// </summary>
internal class BranchTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	[Test]
	[Arguments("Smaller", "if (P_0 > P_1)\n{\nreturn P_1;\n}\nreturn P_0;")]
	[Arguments("Strike", "if (P_0 != null && P_0.alive)\n{\nP_0.SetHealth(5);\n}")]
	[Arguments("Score", "int health = P_0.GetHealth();\nint num = ((!P_1) ? (health + 5) : (health - 10));\nreturn num * 3;")]
	[Arguments("Sum", "int num = 0;\nfor (int i = 0; i < P_0; i++)\n{\nnum += i;\n}\nreturn num;")]
	[Arguments("TotalHealth", "int num = 0;\nfor (Unit unit = P_0; unit != null; unit = unit.target)\n{\nnum += unit.health;\n}\nreturn num;")]
	[Arguments("Repeat", "int num = P_1;\nint num2 = 0;\ndo\n{\nnum2 += P_0.GetHealth();\nnum--;\n}\nwhile (num > 0);\nreturn num2;")]
	[Arguments("AnyAlive", "if (P_0.alive)\n{\nreturn true;\n}\nreturn P_1.alive;")]
	[Arguments("Clear", "if (P_0)\n{\nRegistry.size = 0;\n}")]
	public async Task SamplesLookLikeTheirSource(string name, string expected)
	{
		BranchingMethod sample = BranchingMethods.GetAll(Game).Single(m => m.Sample.Method.Name == name);

		string source = fixture.Print(sample.Sample.Lift(new TermFactory(EngineLimits.Default)));

		await Assert.That(source).IsEqualTo(expected);
	}

	[Test]
	public async Task EverySampleWithBranchesIsProven()
	{
		foreach (BranchingMethod sample in BranchingMethods.GetAll(Game))
		{
			string source = fixture.Print(sample.Sample.Lift(new TermFactory(EngineLimits.Default)));
			TestContext.Current?.Output.WriteLine($"{sample.Sample.Method}\n{source}\n");

			await Assert.That(source).DoesNotContain("goto");
		}
	}

	/// <summary>
	/// Both variables of a loop get the old value of the other one, so one of them has to be kept.
	/// </summary>
	[Test]
	public async Task ValuesOfALoopAreExchangedAtTheSameMoment()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Int32, Game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		Term first = terms.Argument(1, Game.Int32);
		Term second = terms.Argument(2, Game.Int32);
		Term a = terms.Symbol(1, 0, 32, Game.Int32);
		Term b = terms.Symbol(1, 1, 32, null);
		LiftedMethod lifted = new(method, terms, [],
		[
			CreateBlock(0, BlockExit.Jump(new BlockEdge(1, [first, second]))),
			CreateBlock(1, BlockExit.Branch(terms.Less(true, a, b), new BlockEdge(1, [b, a]), new BlockEdge(2, [])), a, b),
			CreateBlock(2, BlockExit.Return(first)),
		]);

		string source = fixture.Print(lifted);

		await Assert.That(source).IsEqualTo("int num = P_0;\nint num2 = P_1;\nwhile (num < num2)\n{\nint num3 = num;\nnum = num2;\nnum2 = num3;\n}\nreturn P_0;");
	}

	/// <summary>
	/// The machine code returns the result of the first comparison if that is false already.
	/// </summary>
	[Test]
	public async Task ConditionThatIsKnownOnOneWayNeedsNoVariable()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Boolean, Game.Int32, Game.Boolean);
		TermFactory terms = new(EngineLimits.Default);
		Term isPositive = terms.Less(true, terms.Constant(0, 32), terms.Argument(1, Game.Int32));
		Term result = terms.Symbol(2, 0, 8, Game.Boolean);
		LiftedMethod lifted = new(method, terms, [],
		[
			CreateBlock(0, BlockExit.Branch(isPositive, new BlockEdge(1, []), new BlockEdge(2, [terms.ZeroExtend(isPositive, 8)]))),
			CreateBlock(1, BlockExit.Jump(new BlockEdge(2, [terms.Argument(2, Game.Boolean)]))),
			CreateBlock(2, BlockExit.Return(result), result),
		]);

		string source = fixture.Print(lifted);

		await Assert.That(source).IsEqualTo("if (P_0 <= 0)\n{\nreturn false;\n}\nreturn P_1;");
	}

	/// <summary>
	/// The field is read before the call can change it, although the sum of both goes to the next block.
	/// </summary>
	[Test]
	public async Task OperandsOfAPassedValueKeepTheirOrder()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Unit, Game.Boolean);
		TermFactory terms = new(EngineLimits.Default);
		Term unit = terms.Argument(1, Game.Unit);
		Term result = terms.Symbol(2, 0, 32, Game.Int32);
		EffectRecorder recorder = new(terms, 1, [], []);
		recorder.CheckNotNull(0, unit);
		Term health = recorder.Load(terms.FieldAddress(unit, Game.FindField("Unit", "health")), Game.Int32);
		Term sum = terms.Add(health, recorder.Call(0, Game.FindMethod("Unit", "GetHealth"), [unit])!);
		LiftedMethod lifted = new(method, terms, [],
		[
			CreateBlock(0, BlockExit.Branch(terms.IsZero(terms.Argument(2, Game.Boolean)), new BlockEdge(2, [terms.Constant(0, 32)]), new BlockEdge(1, []))),
			new LiftedBlock(1, 1, [], [], [], [.. recorder.Effects], BlockExit.Jump(new BlockEdge(2, [sum]))),
			CreateBlock(2, BlockExit.Return(result), result),
		]);

		string source = fixture.Print(lifted);

		await Assert.That(source).IsEqualTo("if (!P_1)\n{\nreturn 0;\n}\nreturn P_0.health + P_0.GetHealth();");
	}

	/// <summary>
	/// The machine code checks a reference early on one of the ways, and the source only when it calls the method. There is an empty block in
	/// between.
	/// </summary>
	[Test]
	public async Task ACheckCanWaitForMoreThanOneBlock()
	{
		ManagedMethod method = fixture.AddMethod("Run", null, Game.Int32, Game.Unit);
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, Game.Unit);
		Term other = terms.Argument(2, Game.Unit);
		Term health = terms.Symbol(4, 0, 32, Game.Int32);
		LiftedMethod lifted = new(method, terms, [],
		[
			Create(0, [], [self], BlockExit.Branch(terms.IsZero(terms.Argument(1, Game.Int32)), new BlockEdge(2, []), new BlockEdge(1, [])), r => { }),
			Create(1, [], [self], BlockExit.Jump(new BlockEdge(4, [terms.Constant(5, 32)])), r =>
			{
				r.CheckNotNull(0, other);
				r.Call(0, Game.FindMethod("Unit", "SetHealth"), [other, terms.Constant(3, 32)]);
			}),
			Create(2, [], [self], BlockExit.Jump(new BlockEdge(3, [])), r => r.CheckNotNull(0, other)),
			Create(3, [], [self, other], BlockExit.Jump(new BlockEdge(4, [terms.Constant(7, 32)])), r => { }),
			Create(4, [health], [self, other], BlockExit.Return(null), r => r.Call(0, Game.FindMethod("Unit", "SetHealth"), [other, health])),
		]);
		GeneratedBody body = fixture.Generate(lifted);
		CheckResult result = fixture.Check(lifted, body);

		await Assert.That(result.IsAccepted).IsTrue().Because($"{result.Obligation} {result.Detail}");

		LiftedBlock Create(int index, ImmutableArray<Term> parameters, ImmutableArray<Term> nonNull, BlockExit exit, Action<EffectRecorder> run)
		{
			ImmutableArray<Term> known = [.. nonNull.OrderBy(t => t.Id)];
			EffectRecorder recorder = new(terms, index, known, []);
			run(recorder);
			return new LiftedBlock(index, (ulong)index, parameters, known, [], [.. recorder.Effects], exit);
		}
	}

	/// <summary>
	/// The numbers of a jump table start with zero, so the machine code adds something to the number first.
	/// </summary>
	[Test]
	public async Task SwitchHasTheNumbersOfItsSource()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		Term index = terms.Add(terms.Argument(1, Game.Int32), terms.Constant(2, 32));
		LiftedMethod lifted = new(method, terms, [],
		[
			CreateBlock(0, BlockExit.Switch(index, [new BlockEdge(1, []), new BlockEdge(2, []), new BlockEdge(1, []), new BlockEdge(3, [])], new BlockEdge(4, []))),
			.. Enumerable.Range(1, 4).Select(i => CreateBlock(i, BlockExit.Return(terms.Constant((uint)i * 11, 32)))),
		]);

		string source = fixture.Print(lifted);

		await Assert.That(source).IsEqualTo("switch (P_0)\n{\ncase -2:\ncase 0:\nreturn 11;\ncase -1:\nreturn 22;\ncase 1:\nreturn 33;\ndefault:\nreturn 44;\n}");
	}

	/// <summary>
	/// A compiler can choose between two values without a branch. The source has a variable if the choice is used twice.
	/// </summary>
	[Test]
	public async Task ChoiceThatIsUsedTwiceIsMadeOnce()
	{
		ManagedType number = Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.Single);
		ManagedMethod method = fixture.AddMethod("Run", number, number, Game.Boolean);

		string source = fixture.Print(EmissionFixture.Lift(method, (t, r) =>
		{
			Term half = t.FloatOperation(TermKind.FloatMultiply, t.Argument(1, number), t.Constant(BitConverter.SingleToUInt32Bits(0.5f), 32));
			Term choice = t.IfThenElse(t.IsZero(t.Argument(2, Game.Boolean)), t.Constant(BitConverter.SingleToUInt32Bits(1f), 32), half);
			return t.FloatOperation(TermKind.FloatMultiply, choice, choice);
		}));

		await Assert.That(source).IsEqualTo("float num = ((!P_1) ? 1f : (P_0 * 0.5f));\nreturn num * num;");
	}

	private static LiftedBlock CreateBlock(int index, BlockExit exit, params ImmutableArray<Term> parameters)
	{
		return new LiftedBlock(index, (ulong)index, parameters, [], [], [], exit);
	}
}
