using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class LiftedMethodValidatorTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	/// <summary>
	/// <c>for (int i = 0; i != value; i++) { Tick(); }</c>, which has every kind of block a method with a loop needs.
	/// </summary>
	[Test]
	public async Task ALoopIsWellFormed()
	{
		await Assert.That(LiftedMethodValidator.FindProblem(Loop())).IsNull();
	}

	[Test]
	public async Task ASwitchIsWellFormed()
	{
		Term index = terms.Argument(1, game.Int32);
		LiftedMethod method = SetHealth(
			Block(0, [], BlockExit.Switch(index, [new BlockEdge(1, []), new BlockEdge(2, [])], new BlockEdge(1, []))),
			Block(1, [], BlockExit.Return(null)),
			Block(2, [], BlockExit.Throw(terms.Argument(0, game.Unit))));

		await Assert.That(LiftedMethodValidator.FindProblem(method)).IsNull();
	}

	[Test]
	[Arguments(TermContents.Undefined)]
	[Arguments(TermContents.StackAddress)]
	[Arguments(TermContents.RuntimeValue)]
	[Arguments(TermContents.ReferenceArithmetic)]
	public async Task ValuesThatIlCannotExpressAreRefused(TermContents contents)
	{
		Term value = contents switch
		{
			TermContents.Undefined => terms.Undefined(64),
			TermContents.StackAddress => terms.StackPointer(),
			TermContents.RuntimeValue => terms.Runtime("class", 64),
			_ => terms.Add(terms.Argument(0, game.Unit), terms.Constant(8, 64)),
		};
		LiftedMethod method = new(game.FindMethod("Unit", "GetHealth"), terms, [], [Block(0, [], BlockExit.Return(terms.Truncate(value, 32)))]);

		await Assert.That(LiftedMethodValidator.FindProblem(method)).IsNotNull().And.Contains(contents.ToString());
	}

	[Test]
	public async Task AReturnedValueHasTheWidthOfTheReturnType()
	{
		ManagedMethod getHealth = game.FindMethod("Unit", "GetHealth");
		ManagedMethod tick = game.FindMethod("Unit", "Tick");

		using (Assert.Multiple())
		{
			await Assert.That(Find(getHealth, terms.Constant(1, 32))).IsNull();
			await Assert.That(Find(getHealth, terms.Constant(1, 64))).IsNotNull();
			await Assert.That(Find(getHealth, null)).IsNotNull();
			await Assert.That(Find(tick, null)).IsNull();
			await Assert.That(Find(tick, terms.Constant(1, 32))).IsNotNull();
		}

		string? Find(ManagedMethod method, Term? value)
		{
			return LiftedMethodValidator.FindProblem(new LiftedMethod(method, terms, [], [Block(0, [], BlockExit.Return(value))]));
		}
	}

	[Test]
	public async Task ABlockUsesOnlyItsOwnValues()
	{
		Term foreign = terms.Result(0, 0, game.Int32);
		LiftedMethod method = SetHealth(
			Block(0, [], BlockExit.Branch(Condition(), new BlockEdge(1, []), new BlockEdge(2, []))),
			Block(1, [Store(1, foreign)], BlockExit.Return(null)),
			Block(2, [], BlockExit.Return(null)));

		await Assert.That(LiftedMethodValidator.FindProblem(method)).IsNotNull().And.Contains("another block");
	}

	[Test]
	public async Task TheEntryStatesOnlyWhatACallGuarantees()
	{
		ManagedMethod enlist = game.FindMethod("Unit", "Enlist");
		ManagedMethod register = game.FindMethod("Registry", "Register");

		using (Assert.Multiple())
		{
			await Assert.That(Find(enlist, [terms.Argument(0, game.Unit)], [])).IsNull();
			await Assert.That(Find(enlist, [], [game.Registry])).IsNotNull().Because("Enlist does not belong to Registry");
			await Assert.That(Find(register, [], [game.Registry])).IsNull();
			await Assert.That(Find(register, [terms.Argument(0, game.Unit)], [])).IsNotNull().Because("the argument of a static method can be null");
		}

		string? Find(ManagedMethod method, ImmutableArray<Term> nonNull, ImmutableArray<ManagedType> initialized)
		{
			return LiftedMethodValidator.FindProblem(new LiftedMethod(method, terms, [], [new LiftedBlock(0, 0, [], nonNull, initialized, [], BlockExit.Return(null))]));
		}
	}

	[Test]
	public async Task EdgesFitTheParameters()
	{
		LiftedMethod loop = Loop();
		LiftedBlock entry = loop.Blocks[0];
		BlockEdge missing = new(1, []);
		BlockEdge wide = new(1, [terms.Constant(0, 64)]);

		using (Assert.Multiple())
		{
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth([Block(0, [], BlockExit.Jump(missing)), .. loop.Blocks.RemoveAt(0)]))).IsNotNull();
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth([Block(0, [], BlockExit.Jump(wide)), .. loop.Blocks.RemoveAt(0)]))).IsNotNull();
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth([entry, .. loop.Blocks.RemoveAt(0)]))).IsNull();
		}
	}

	[Test]
	public async Task AReferenceIsPassedAsAReference()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(game.Unit)).IsNull();
			await Assert.That(Find(null)).IsNotNull().And.Contains("is a reference");
		}

		string? Find(ManagedType? type)
		{
			Term parameter = terms.Symbol(1, 0, 64, type);
			return LiftedMethodValidator.FindProblem(SetHealth(
				Block(0, [], BlockExit.Branch(Condition(), new BlockEdge(1, [terms.Argument(0, game.Unit)]), new BlockEdge(1, [terms.Null()]))),
				new LiftedBlock(1, 0, [parameter], [], [], [], BlockExit.Return(null))));
		}
	}

	[Test]
	public async Task BlocksAreConnectedAndMaximal()
	{
		LiftedBlock end = Block(1, [], BlockExit.Return(null));

		using (Assert.Multiple())
		{
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth())).IsEqualTo("no blocks");
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth(Block(0, [], BlockExit.Return(null)), end))).IsNotNull().And.Contains("leads to block 1");
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth(Block(0, [], BlockExit.Jump(new BlockEdge(1, []))), end))).IsNotNull().And.Contains("are one block");
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth(Block(0, [], BlockExit.Jump(new BlockEdge(0, [])))))).IsNotNull().And.Contains("entry");
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth(Block(0, [], BlockExit.Jump(new BlockEdge(5, [])))))).IsNotNull();
			await Assert.That(LiftedMethodValidator.FindProblem(SetHealth(Block(0, [], BlockExit.Branch(terms.True, new BlockEdge(1, []), new BlockEdge(1, []))), end))).IsNotNull();
		}
	}

	[Test]
	public async Task ResultsAreInOrder()
	{
		Effect second = new(EffectKind.Allocate, 0, [], game.Unit, result: terms.Result(0, 1, game.Unit));

		await Assert.That(LiftedMethodValidator.FindProblem(SetHealth(Block(0, [second], BlockExit.Return(null))))).IsNotNull();
	}

	private LiftedMethod Loop()
	{
		Term self = terms.Argument(0, game.Unit);
		Term counter = terms.Symbol(1, 0, 32, game.Int32);
		Term next = terms.Symbol(2, 0, 32, game.Int32);
		EffectRecorder body = new(terms, 2, [self], []);
		body.Call(0, game.FindMethod("Unit", "Tick"), [self]);
		return SetHealth(
			Block(0, [], BlockExit.Jump(new BlockEdge(1, [terms.Constant(0, 32)]))),
			new LiftedBlock(1, 0, [counter], [self], [], [], BlockExit.Branch(terms.Equal(counter, terms.Argument(1, game.Int32)), new BlockEdge(3, []), new BlockEdge(2, [counter]))),
			new LiftedBlock(2, 0, [next], [self], [], [.. body.Effects], BlockExit.Jump(new BlockEdge(1, [terms.Add(next, terms.Constant(1, 32))]))),
			Block(3, [], BlockExit.Return(null)));
	}

	private Term Condition()
	{
		return terms.IsZero(terms.Argument(1, game.Int32));
	}

	private Effect Store(int block, Term value)
	{
		EffectRecorder recorder = new(terms, block, [], []);
		recorder.Store(0, terms.FieldAddress(terms.Argument(0, game.Unit), game.FindField("Unit", "health")), game.Int32, value);
		return recorder.Effects[0];
	}

	private LiftedMethod SetHealth(params ImmutableArray<LiftedBlock> blocks)
	{
		return new LiftedMethod(game.FindMethod("Unit", "SetHealth"), terms, [], blocks);
	}

	private static LiftedBlock Block(int index, ImmutableArray<Effect> effects, BlockExit exit)
	{
		return new LiftedBlock(index, 0, [], [], [], effects, exit);
	}
}
