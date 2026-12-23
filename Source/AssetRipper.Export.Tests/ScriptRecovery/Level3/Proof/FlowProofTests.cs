using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Attacks the proof of bodies with branches and loops, one mistake at a time.
/// </summary>
internal class FlowProofTests
{
	private readonly SampleGame game = new();
	private readonly ProofSamples samples;
	private readonly FlowSamples flow;
	private readonly BodyChecker checker;

	public FlowProofTests()
	{
		samples = new ProofSamples(game);
		flow = new FlowSamples(game, samples);
		SampleRules rules = new(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
	}

	[Test]
	public async Task WrongBranchesAreRefused()
	{
		ProofSample sum = samples.Sum();
		ProofSample greater = samples.Greater();
		ProofSample classify = samples.Classify();
		ProofSample digits = flow.Digits();
		ProofSample isNegative = flow.IsNegative();
		ProofSample both = flow.AreBothPositive();

		using (Assert.Multiple())
		{
			await Refuse("swapped targets", ProofObligation.SameBranches, greater, 2, new(CilOpCodes.Blt_S, 5));
			await Refuse("weakened condition", ProofObligation.SameBranches, greater, 2, new(CilOpCodes.Bgt_S, 5));
			await Refuse("weakened condition of a loop", ProofObligation.SameBranches, sum, 6, new(CilOpCodes.Bgt_S, 16));
			await Refuse("unsigned for signed", ProofObligation.SameBranches, sum, 6, new(CilOpCodes.Bge_Un_S, 16));
			await Refuse("signed for unsigned", ProofObligation.SameBranches, digits, 14, new(CilOpCodes.Bgt_S, 4));
			await Refuse("signed division for unsigned", ProofObligation.SameBranches, digits, 10, new(CilOpCodes.Div));
			await Refuse("missing case", ProofObligation.SameBranches, classify, 3, new(CilOpCodes.Switch, new int[] { 6 }));
			await Refuse("additional case", ProofObligation.SameBranches, classify, 3, new(CilOpCodes.Switch, new int[] { 6, 8, 6 }));
			await Refuse("swapped cases", ProofObligation.SameBranches, classify, 3, new(CilOpCodes.Switch, new int[] { 8, 6 }));
			await Refuse("shifted cases", ProofObligation.SameBranches, classify, 1, new(CilOpCodes.Ldc_I4_0));
			await Refuse("inverted value of a condition", ProofObligation.SameResult, isNegative, 2, new(CilOpCodes.Cgt));
			await Refuse("or for and", ProofObligation.SameResult, both, 7, new(CilOpCodes.Ldc_I4_1));
			await Refuse("wrong second condition", ProofObligation.SameResult, both, 3, new(CilOpCodes.Ldarg_0));
		}
	}

	[Test]
	public async Task WrongLoopsAreRefused()
	{
		ProofSample sum = samples.Sum();
		ProofSample fibonacci = flow.Fibonacci();
		ProofSample pairs = flow.Pairs();
		ProofSample digits = flow.Digits();

		using (Assert.Multiple())
		{
			await Refuse("starts at 1", ProofObligation.SameLocals, sum, 2, new(CilOpCodes.Ldc_I4_1));
			await Refuse("counts in steps of 2", ProofObligation.SameLocals, sum, 12, new(CilOpCodes.Ldc_I4_2));
			await Refuse("counts down", ProofObligation.SameLocals, sum, 13, new(CilOpCodes.Sub));
			await Refuse("adds the limit", ProofObligation.SameLocals, sum, 8, new(CilOpCodes.Ldarg_0));
			await Refuse("returns the counter", ProofObligation.DefinedValues, sum, 16, new(CilOpCodes.Ldloc_1));
			await Refuse("moves the variables one after the other", ProofObligation.SameLocals, fibonacci with
			{
				// a = b; b = a + b;
				Code = fibonacci.Code.SetItem(10, new(CilOpCodes.Stloc_0)).SetItem(11, new(CilOpCodes.Ldloc_0)).SetItem(12, new(CilOpCodes.Ldloc_1)).SetItem(13, new(CilOpCodes.Add)).SetItem(14, new(CilOpCodes.Stloc_1)),
			});
			await Refuse("swaps the variables", ProofObligation.SameLocals, fibonacci with { Code = fibonacci.Code.SetItem(13, new(CilOpCodes.Stloc_0)).SetItem(14, new(CilOpCodes.Stloc_1)) });
			await Refuse("starts with the other variable", ProofObligation.SameLocals, fibonacci with { Code = fibonacci.Code.SetItem(1, new(CilOpCodes.Stloc_1)).SetItem(3, new(CilOpCodes.Stloc_0)) });
			await Refuse("keeps the inner counter", ProofObligation.SameLocals, pairs with { Code = pairs.Code.SetItem(7, new(CilOpCodes.Nop)).SetItem(8, new(CilOpCodes.Nop)) });
			await Refuse("counts the wrong loop", ProofObligation.SameLocals, pairs with { Code = pairs.Code.SetItem(16, new(CilOpCodes.Ldloc_1)) });
			await Refuse("leaves the outer loop", ProofObligation.SameBranches, pairs, 11, new(CilOpCodes.Bge_S, 26));
			await Refuse("tests before the first round", ProofObligation.SameLocals, digits with { Code = digits.Code.SetItem(2, new(CilOpCodes.Br_S, 12)).SetItem(3, new(CilOpCodes.Nop)) });
		}
	}

	/// <summary>
	/// A body that never ends does something else than one that ends, although no effect and no result ever shows it.
	/// </summary>
	[Test]
	public async Task ABodyMustEndWhereTheMachineCodeEnds()
	{
		ProofSample drain = flow.Drain();
		ProofSample sum = samples.Sum();
		ProofSample wait = Wait(true);
		ProofSample done = Wait(false);

		using (Assert.Multiple())
		{
			await Accept(wait);
			await Accept(done);
			await Refuse("never ends", ProofObligation.SameBranches, done with { Code = wait.Code, CutPoints = wait.CutPoints });
			await Refuse("never ends, with a cut point for the end", ProofObligation.SameBranches, done with { Code = wait.Code, CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(1, 1, [])] });
			await Refuse("ends", ProofObligation.SameBranches, wait with { Code = done.Code, CutPoints = done.CutPoints });
			await Refuse("leaves an endless loop", ProofObligation.SameEffects, flow.Serve() with { Code = [.. flow.Serve().Code[..2], new(CilOpCodes.Ret)], CutPoints = t => [new CutPoint(0, 0, [])] });
			await Refuse("stays in a loop", ProofObligation.SameBranches, drain, 4, new(CilOpCodes.Ble_S, 1));
			await Refuse("leaves a loop after one round", ProofObligation.SameEffects, drain, 7, new(CilOpCodes.Br_S, 8));
			await Refuse("leaves a loop without effects after one round", ProofObligation.SameBranches, sum, 15, new(CilOpCodes.Br_S, 16));
			await Refuse("waits forever for something that never changes", ProofObligation.CutCycles, sum, 6, new(CilOpCodes.Bge_S, 5));
		}

		// while (true) { }, or nothing.
		ProofSample Wait(bool isEndless)
		{
			ManagedMethod method = samples.AddMethod(isEndless ? "WaitForever" : "DoNotWait", game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Void), game.Int32);
			ImmutableArray<CilInstruction> code = isEndless ? [new(CilOpCodes.Nop), new(CilOpCodes.Br_S, 1)] : [new(CilOpCodes.Nop), new(CilOpCodes.Ret)];
			return new ProofSample(method,
				t => ProofSamples.Method(method, t, isEndless
					? [
						FlowSamples.Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, []))),
						FlowSamples.Block(t, 1, [], [], r => BlockExit.Jump(new BlockEdge(1, []))),
					]
					: [
						FlowSamples.Block(t, 0, [], [], r => BlockExit.Branch(t.IsZero(t.Argument(0, game.Int32)), new BlockEdge(1, []), new BlockEdge(2, []))),
						FlowSamples.Block(t, 1, [], [], r => BlockExit.Return(null)),
						FlowSamples.Block(t, 2, [], [], r => BlockExit.Return(null)),
					]),
				code, [], isEndless ? t => [new CutPoint(0, 0, []), new CutPoint(1, 1, [])] : t => [new CutPoint(0, 0, [])], []);
		}
	}

	[Test]
	public async Task EffectsStayOnTheirSideOfABranch()
	{
		ProofSample restore = flow.Restore();
		ProofSample finish = flow.Finish();
		ProofSample drain = flow.Drain();
		CilInstruction[] restoreCode = [.. restore.Code];
		CilInstruction[] drainCode = [.. drain.Code];

		using (Assert.Multiple())
		{
			// unit.alive = true; if (health < 0) { unit.health = 0; }
			await Refuse("moved before the branch", ProofObligation.SameEffects, restore with
			{
				Code = [.. restoreCode[6..9], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Bge_S, 9), .. restoreCode[3..6], new(CilOpCodes.Ret)],
				CutPoints = t => [new CutPoint(0, 0, [])],
			});
			// if (health < 0) { unit.health = 0; unit.alive = true; }
			await Refuse("moved into the branch", ProofObligation.SameEffects, restore with { Code = restore.Code.SetItem(2, new(CilOpCodes.Bge_S, 9)), CutPoints = t => [new CutPoint(0, 0, [])] });
			// if (health < 0) { unit.alive = true; } unit.health = 0;
			await Refuse("exchanged", ProofObligation.SameEffects, restore with { Code = [.. restoreCode[..3], .. restoreCode[6..9], .. restoreCode[3..6], restoreCode[9]] });
			await Refuse("lost on one of two ways", ProofObligation.SameEffects, finish with { Code = finish.Code.SetItem(5, new(CilOpCodes.Nop)).SetItem(6, new(CilOpCodes.Nop)).SetItem(7, new(CilOpCodes.Nop)) });
			await Refuse("another argument on one of two ways", ProofObligation.SameEffects, finish, 13, new(CilOpCodes.Ldc_I4_0));
			await Refuse("another call on one of two ways", ProofObligation.SameEffects, finish, 11, new(CilOpCodes.Callvirt, finish.Code[4].Operand));
			// unit.Tick(); while (unit.GetHealth() > 0) { }
			await Refuse("moved out of a loop", ProofObligation.SameEffects, drain with
			{
				Code = [.. drainCode[5..7], .. drainCode[1..4], new(CilOpCodes.Ble_S, 8), new(CilOpCodes.Nop), new(CilOpCodes.Br_S, 2), drainCode[8]],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(1, 2, []), new CutPoint(2, 6, []), new CutPoint(3, 8, [])],
			});
		}
	}

	[Test]
	public async Task AFactMustHoldOnEveryWay()
	{
		ProofSample restore = flow.Restore();
		ProofSample drain = flow.Drain();
		Term GetUnit(TermFactory terms) => terms.Argument(0, game.Unit);

		using (Assert.Multiple())
		{
			await Accept(restore);
			await Refuse("checked on one of two ways", ProofObligation.EntryFacts, restore with { Lift = t => WithFact(restore.Lift(t), 2, GetUnit(t)) });
			await Refuse("checked on one of two ways, without cut points", ProofObligation.EntryFacts, restore with { Lift = t => WithFact(restore.Lift(t), 2, GetUnit(t)), CutPoints = t => [new CutPoint(0, 0, [])] });
			await Refuse("checked only in the rounds before", ProofObligation.EntryFacts, drain with { Lift = t => WithFact(drain.Lift(t), 1, GetUnit(t)) });
			await Refuse("not checked yet", ProofObligation.EntryFacts, flow.Serve() with { Lift = t => WithoutEffects(flow.Serve().Lift(t), 0) });
		}
	}

	/// <summary>
	/// <c>static uint Share(uint x) { if (x == 0) { return 0; } return 100 / x; }</c>, whose machine code does not check the divisor again.
	/// </summary>
	[Test]
	public async Task AConditionMustHoldOnEveryWay()
	{
		ManagedType number = game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.UInt32);
		ManagedMethod method = samples.AddMethod("Share", number, number);
		ProofSample sample = new(method, t => Lift(t, x => [t.Not(t.IsZero(x))], false),
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brtrue_S, 4), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldc_I4_S, (sbyte)100), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Div_Un), new(CilOpCodes.Ret),
			],
			[], t => [new CutPoint(0, 0, []), new CutPoint(1, 2, []), new CutPoint(2, 4, [])], []);
		ProofSample onEntry = ProofSamples.OneBlock(method, (t, r) => t.Constant(0, 32), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Accept(sample);
			await Refuse("the condition is not stated", ProofObligation.SameEffects, sample with { Lift = t => Lift(t, x => [], false) });
			await Refuse("the opposite holds", ProofObligation.EntryFacts, sample with { Lift = t => Lift(t, x => [t.IsZero(x)], false) });
			await Refuse("more is stated than the branch says", ProofObligation.EntryFacts, sample with { Lift = t => Lift(t, x => [t.Not(t.IsZero(x)), t.Less(false, t.Constant(5, 32), x)], false) });
			await Refuse("one of two ways does not check it", ProofObligation.EntryFacts, sample with { Lift = t => Lift(t, x => [t.Not(t.IsZero(x))], true) });
			await Refuse("nothing is known at the start", ProofObligation.EntryFacts, onEntry with { Lift = t => new LiftedMethod(method, t, [], [new LiftedBlock(0, 0, [], [], [], [], BlockExit.Return(t.Constant(0, 32)), [t.Not(t.IsZero(t.Argument(0, number)))])]) });
		}

		LiftedMethod Lift(TermFactory t, Func<Term, ImmutableArray<Term>> getConditions, bool isUnchecked)
		{
			Term x = t.Argument(0, number);
			return new LiftedMethod(method, t, [],
			[
				new LiftedBlock(0, 0, [], [], [], [], BlockExit.Branch(t.IsZero(x), new BlockEdge(isUnchecked ? 2 : 1, []), new BlockEdge(2, []))),
				new LiftedBlock(1, 0, [], [], [], [], BlockExit.Return(t.Constant(0, 32))),
				new LiftedBlock(2, 0, [], [], [], [], BlockExit.Return(t.Divide(false, t.Constant(100, 32), x)), getConditions(x)),
			]);
		}
	}

	/// <summary>
	/// <c>static void TickTarget(Unit unit, Unit other) { if (unit.target != null) { unit.target.Tick(); } }</c>, whose machine code reads the
	/// field again and does not check it again. That is only right as long as the field still has the value that was tested.
	/// </summary>
	[Test]
	public async Task AFactAboutAFieldMustHoldForWhatTheFieldHoldsThen()
	{
		ManagedField target = game.FindField("Unit", "target");
		ManagedField health = game.FindField("Unit", "health");
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		ManagedMethod enlist = game.FindMethod("Unit", "Enlist");
		ManagedMethod method = samples.AddMethod("TickTarget", game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Void), game.Unit, game.Unit);
		ProofSample nothing = Create(null, Fact);
		ProofSample changesHealth = Create((t, r) => r.Store(0, t.FieldAddress(Other(t), health), game.Int32, t.Constant(5, 32)), Fact,
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stfld, health.Definition));
		ProofSample changesField = Create((t, r) => r.Store(0, t.FieldAddress(Unit(t), target), game.Unit, r.Load(t.FieldAddress(Other(t), target), game.Unit)), Fact,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, target.Definition), new(CilOpCodes.Stfld, target.Definition));
		ProofSample changesToKnown = Create((t, r) => r.Store(0, t.FieldAddress(Unit(t), target), game.Unit, Other(t)), Fact,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, target.Definition));
		ProofSample changesOther = Create((t, r) => r.Store(0, t.FieldAddress(Other(t), target), game.Unit, t.Constant(0, 64)), Fact,
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldnull), new(CilOpCodes.Stfld, target.Definition));
		ProofSample calls = Create((t, r) => r.Call(0, enlist, [Other(t)]), Fact, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Callvirt, enlist.Definition));

		using (Assert.Multiple())
		{
			await Accept(nothing);
			await Accept(changesHealth);
			await Accept(changesToKnown);
			await Refuse("the fact is not stated", ProofObligation.SameEffects, Create(null, (t, b) => null));
			await Refuse("another object", ProofObligation.EntryFacts, Create(null, (t, b) => b == 1 ? ReadTarget(t, b, Other(t)) : null));
			await Refuse("a field of the field", ProofObligation.EntryFacts, Create(null, (t, b) => b == 1 ? ReadTarget(t, b, ReadTarget(t, b, Unit(t))) : null));
			await Refuse("the ways have met again", ProofObligation.EntryFacts, Create(null, (t, b) => ReadTarget(t, b, Unit(t))));
			await Refuse("the field has got another value", ProofObligation.EntryFacts, changesField);
			await Refuse("an object that can be the same has got another value", ProofObligation.EntryFacts, changesOther);
			await Refuse("a called method can have changed it", ProofObligation.EntryFacts, calls);
			await Refuse("the other way", ProofObligation.EntryFacts, nothing with { Lift = t => Turn(nothing.Lift(t)) });
		}

		Term Unit(TermFactory t) => t.Argument(0, game.Unit);
		Term Other(TermFactory t) => t.Argument(1, game.Unit);
		Term ReadTarget(TermFactory t, int block, Term unit) => t.Load(t.Memory(block, 0), t.FieldAddress(unit, target), game.Unit);
		Term? Fact(TermFactory t, int block) => block == 1 ? ReadTarget(t, block, Unit(t)) : null;

		static LiftedMethod Turn(LiftedMethod lifted)
		{
			LiftedBlock first = lifted.Blocks[0];
			BlockExit exit = BlockExit.Branch(first.Exit.Value!, first.Exit.Edges[1], first.Exit.Edges[0]);
			return new LiftedMethod(lifted.Method, lifted.Terms, [], lifted.Blocks.SetItem(0, new LiftedBlock(0, 0, [], first.KnownNonNull, [], first.Effects, exit)));
		}

		// The field is tested, then something can happen, and only then the method branches.
		ProofSample Create(Action<TermFactory, EffectRecorder>? change, Func<TermFactory, int, Term?> getFact, params CilInstruction[] code)
		{
			CilInstruction[] checkOther = [new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Pop)];
			ImmutableArray<CilInstruction> start =
			[
				.. checkOther, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, target.Definition), new(CilOpCodes.Ldnull), new(CilOpCodes.Cgt_Un), .. code,
			];
			int use = start.Length + 1;
			return new ProofSample(method,
				t => ProofSamples.Method(method, t,
				[
					FlowSamples.Block(t, 0, [], [], r =>
					{
						r.CheckNotNull(0, Other(t));
						r.CheckNotNull(0, Unit(t));
						Term tested = r.Load(t.FieldAddress(Unit(t), target), game.Unit);
						change?.Invoke(t, r);
						return BlockExit.Branch(t.IsZero(tested), new BlockEdge(2, []), new BlockEdge(1, []));
					}),
					FlowSamples.Block(t, 1, [], getFact(t, 1) is { } fact ? [Unit(t), fact] : [Unit(t)], r =>
					{
						r.VirtualCall(0, tick, [r.Load(t.FieldAddress(Unit(t), target), game.Unit)]);
						return BlockExit.Jump(new BlockEdge(2, []));
					}),
					FlowSamples.Block(t, 2, [], getFact(t, 2) is { } last ? [last] : [], r => BlockExit.Return(null)),
				]),
				[
					.. start, new(CilOpCodes.Brfalse_S, use + 3),
					new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, target.Definition), new(CilOpCodes.Callvirt, tick.Definition), new(CilOpCodes.Ret),
				],
				[], t => [new CutPoint(0, 0, []), new CutPoint(1, use, []), new CutPoint(2, use + 3, [])], []);
		}
	}

	[Test]
	public async Task AWrongWitnessNeverHelps()
	{
		ProofSample sum = samples.Sum();
		ProofSample fibonacci = flow.Fibonacci();
		ProofSample finish = flow.Finish();

		using (Assert.Multiple())
		{
			await RefuseWitness("no cut point in the loop", ProofObligation.CutCycles, sum, points => points.RemoveAt(1));
			await RefuseWitness("cut point at the end of the loop", ProofObligation.SameLocals, sum, points => points.SetItem(1, points[1] with { Instruction = 7 }));
			await RefuseWitness("cut point for another block", ProofObligation.SameBranches, sum, points => [points[0], new CutPoint(2, 4, [points[2].Locals[0]])]);
			await RefuseWitness("claims nothing", ProofObligation.DefinedValues, sum, points => points.SetItem(1, points[1] with { Locals = [] }));
			await Refuse("claims a constant", ProofObligation.SameResult, fibonacci with
			{
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(1, 6, [new LocalBinding(0, t.Constant(0, 32)), .. fibonacci.CutPoints(t)[1].Locals[1..]])],
			});
			await RefuseWitness("exchanges two claims", ProofObligation.SameLocals, fibonacci, points => points.SetItem(1, points[1] with { Locals = [new LocalBinding(0, points[1].Locals[1].Value), new LocalBinding(1, points[1].Locals[0].Value), points[1].Locals[2]] }));
			await RefuseWitness("claims a local twice as good", ProofObligation.SameLocals, fibonacci, points => points.SetItem(1, points[1] with { Locals = [points[1].Locals[0], new LocalBinding(1, points[1].Locals[2].Value), points[1].Locals[2]] }));
			await RefuseWitness("the copy belongs to another block", ProofObligation.SameEffects, finish, points => points.SetItem(4, new CutPoint(2, 12, [])));
		}
	}

	/// <summary>
	/// The checker finds the way through all blocks by itself, so only loops need cut points.
	/// </summary>
	[Test]
	public async Task OnlyLoopsNeedCutPoints()
	{
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in samples.GetBranching().Concat(flow.GetAll()))
			{
				TermFactory terms = new(EngineLimits.Default);
				LiftedMethod method = sample.Lift(terms);
				bool isLoop = method.Blocks.Any(b => b.Exit.Edges.Any(e => e.Target <= b.Index));

				CheckResult result = Check(sample with { CutPoints = t => [new CutPoint(0, 0, [])] });

				ProofObligation expected = !isLoop ? ProofObligation.None : sample.Code.Any(i => i.Operand is 0) ? ProofObligation.SameEffects : ProofObligation.CutCycles;
				await Assert.That(result.Obligation).IsEqualTo(expected).Because($"{sample.Method}: {result.Detail}");
			}
		}
	}

	/// <summary>
	/// The effects of blocks without a cut point are recorded a second time, so every kind has to be known there.
	/// </summary>
	[Test]
	public async Task EveryKindOfEffectCanBeRepeated()
	{
		TermFactory terms = new(EngineLimits.Default);
		Term unit = terms.Argument(0, game.Unit);
		EffectRecorder original = new(terms, 0, [], []);
		original.CheckNotNull(0, unit);
		original.Store(0, terms.FieldAddress(unit, game.FindField("Unit", "health")), game.Int32, terms.Constant(1, 32));
		original.Call(0, game.FindMethod("Unit", "GetHealth"), [unit]);
		original.VirtualCall(0, game.FindMethod("Unit", "Tick"), [unit]);
		original.Allocate(0, game.Unit);
		original.AllocateArray(0, game.Model.GetArrayType(game.Int32), terms.Constant(3, 32));
		original.Box(0, game.Int32, terms.Constant(3, 32), game.Model.ObjectType);
		original.InitializeClass(0, game.Registry);
		original.ThrowIf(0, terms.IsZero(terms.Argument(1, game.Int32)), RuntimeException.DivideByZero);
		original.CacheLambda(0, game.Unit, terms.FieldAddress(null, game.FindField("Registry", "current")), terms.FieldAddress(null, game.FindField("Registry", "current")), terms.MethodHandle(game.FindMethod("Unit", "Tick")));
		original.MemoryBarrier(0);
		EffectRecorder copy = new(terms, 0, [], []);

		foreach (Effect effect in original.Effects)
		{
			EffectRepetition.Repeat(copy, effect, effect.Arguments);
		}

		using (Assert.Multiple())
		{
			await Assert.That(original.Effects.Select(e => e.Kind).Distinct().Count()).IsEqualTo(Enum.GetValues<EffectKind>().Length).Because("a new kind needs an example here");
			await Assert.That(copy.Effects.Count).IsEqualTo(original.Effects.Count);
			await Assert.That(copy.Effects.Zip(original.Effects).All(p => p.First.IsSameAs(p.Second))).IsTrue();
			await Assert.That(copy.Memory).IsSameReferenceAs(original.Memory);
		}
	}

	/// <summary>
	/// The memory and the results of a block without a cut point are those of the blocks before it.
	/// </summary>
	[Test]
	public async Task ValuesAreFollowedThroughBlocksWithoutACutPoint()
	{
		ManagedField health = game.FindField("Unit", "health");
		ManagedMethod getHealth = game.FindMethod("Unit", "GetHealth");
		ManagedMethod method = samples.AddMethod("Sample", game.Int32, game.Unit, game.Int32);
		ImmutableArray<CilInstruction> code =
		[
			// unit.health = 7; int x = unit.GetHealth(); if (n < 0) { unit.health = 8; } return unit.health + unit.GetHealth() + x;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Stfld, health.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, getHealth.Definition), new(CilOpCodes.Stloc_0),
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Bge_S, 12),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_8), new(CilOpCodes.Stfld, health.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, getHealth.Definition), new(CilOpCodes.Add), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Add), new(CilOpCodes.Ret),
		];
		ProofSample sample = new(method, t => Lift(t, 8), code, [game.Int32], t => [new CutPoint(0, 0, [])], []);
		ProofSample withCutPoint = sample with { CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 12, [new LocalBinding(0, t.Symbol(2, 0, 32, game.Int32))])] };

		using (Assert.Multiple())
		{
			await Accept(sample);
			await Accept(withCutPoint);
			await Refuse("another value on one way", ProofObligation.SameEffects, sample with { Lift = t => Lift(t, 9) });
			await Refuse("a value that the field had before the call", ProofObligation.SameLocals, sample with
			{
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 12, [new LocalBinding(0, t.Constant(7, 32))])],
			});
		}

		LiftedMethod Lift(TermFactory t, uint value)
		{
			Term unit = t.Argument(0, game.Unit);
			Term address = t.FieldAddress(unit, health);
			Term x = t.Symbol(2, 0, 32, game.Int32);
			Term first = null!;
			return ProofSamples.Method(method, t,
				FlowSamples.Block(t, 0, [], [], r =>
				{
					r.CheckNotNull(0, unit);
					r.Store(0, address, game.Int32, t.Constant(7, 32));
					first = r.Call(0, getHealth, [unit])!;
					return BlockExit.Branch(t.Less(true, t.Argument(1, game.Int32), t.Constant(0, 32)), new BlockEdge(1, [first]), new BlockEdge(2, [first]));
				}),
				// A block may not name the result of another one. This one gets it as a parameter.
				new LiftedBlock(1, 0, [t.Symbol(1, 0, 32, game.Int32)], [unit], [], [new Effect(EffectKind.Store, 0, [address, t.Constant(value, 32)], game.Int32)], BlockExit.Jump(new BlockEdge(2, [t.Symbol(1, 0, 32, game.Int32)]))),
				FlowSamples.Block(t, 2, [x], [unit], r =>
				{
					Term loaded = r.Load(address, game.Int32);
					return BlockExit.Return(t.Add(t.Add(loaded, r.Call(0, getHealth, [unit])!), x));
				}));
		}
	}

	private static LiftedMethod WithFact(LiftedMethod method, int index, Term fact)
	{
		LiftedBlock block = method.Blocks[index];
		LiftedBlock changed = new(index, 0, block.Parameters, [fact], block.InitializedClasses, [.. block.Effects.Where(e => e.Kind is not EffectKind.NullCheck)], block.Exit);
		return new LiftedMethod(method.Method, method.Terms, [], method.Blocks.SetItem(index, changed));
	}

	private static LiftedMethod WithoutEffects(LiftedMethod method, int index)
	{
		LiftedBlock block = method.Blocks[index];
		return new LiftedMethod(method.Method, method.Terms, [], method.Blocks.SetItem(index, new LiftedBlock(index, 0, block.Parameters, block.KnownNonNull, block.InitializedClasses, [], block.Exit)));
	}

	private Task Refuse(string mistake, ProofObligation obligation, ProofSample sample, int index, CilInstruction instruction)
	{
		return Refuse(mistake, obligation, sample with { Code = sample.Code.SetItem(index, instruction) });
	}

	/// <summary>
	/// A local can hold what is in memory at the start of a block, but only there and only what is there at that moment.
	/// </summary>
	[Test]
	public async Task ClaimsAboutMemoryAreChecked()
	{
		ProofSample follow = flow.Follow(false);
		ManagedField target = game.FindField("Unit", "target");
		ManagedField current = game.FindField("Registry", "current");

		using (Assert.Multiple())
		{
			await Accept(follow);
			await RefuseClaim("reads another field", ProofObligation.SameLocals, t => t.Load(t.Memory(1, 0), t.FieldAddress(null, current), game.Unit));
			await RefuseClaim("holds the object itself", ProofObligation.SameLocals, t => t.Argument(0, game.Unit));
			await RefuseClaim("reads the field of the target", ProofObligation.SameLocals, t => Read(t, t.Memory(1, 0), Read(t, t.Memory(1, 0), t.Argument(0, game.Unit))));
			await RefuseClaim("reads the memory of another block", ProofObligation.WitnessShape, t => Read(t, t.Memory(2, 0), t.Argument(0, game.Unit)));
			await RefuseClaim("reads the memory of the start", ProofObligation.WitnessShape, t => Read(t, t.Memory(0, 0), t.Argument(0, game.Unit)));
			await RefuseClaim("reads the memory after a call", ProofObligation.WitnessShape, t => Read(t, t.Memory(1, 1), t.Argument(0, game.Unit)));
			await RefuseClaim("reads the memory after a store", ProofObligation.WitnessShape, t => Read(t, t.MemoryUpdate(t.Memory(1, 0), t.FieldAddress(t.Argument(0, game.Unit), target), game.Unit, t.Argument(0, game.Unit)), Read(t, t.Memory(1, 0), t.Argument(0, game.Unit))));
			await Refuse("has read the field before it was changed", ProofObligation.SameLocals, flow.Follow(true));
		}

		Term Read(TermFactory terms, Term memory, Term unit)
		{
			return terms.Load(memory, terms.FieldAddress(unit, target), game.Unit);
		}

		Task RefuseClaim(string mistake, ProofObligation obligation, Func<TermFactory, Term> claim)
		{
			return Refuse(mistake, obligation, follow with { CutPoints = t => follow.CutPoints(t).SetItem(1, new CutPoint(1, 3, [new LocalBinding(0, claim(t))])) });
		}
	}


	private async Task Refuse(string mistake, ProofObligation obligation, ProofSample sample)
	{
		CheckResult result = Check(sample);
		await Assert.That(result.Obligation).IsEqualTo(obligation).Because($"{sample.Method.Name}, {mistake}: {result.Detail ?? "it was accepted"}");
	}

	private Task RefuseWitness(string mistake, ProofObligation obligation, ProofSample sample, Func<ImmutableArray<CutPoint>, ImmutableArray<CutPoint>> change)
	{
		return Refuse(mistake, obligation, sample with { CutPoints = t => change(sample.CutPoints(t)) });
	}

	private async Task Accept(ProofSample sample)
	{
		CheckResult result = Check(sample);
		await Assert.That(result.IsAccepted).IsTrue().Because($"{sample.Method}: {result.Obligation} {result.Detail}");
	}

	private CheckResult Check(ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		return checker.Check(sample.Lift(terms), sample.Generate(terms));
	}
}
