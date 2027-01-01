using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Attacks the proof of bodies with exception handlers, one mistake at a time.
/// </summary>
internal class HandlerProofTests
{
	private readonly SampleGame game = new();
	private readonly ProofSamplesWithHandlers samples;
	private readonly BodyChecker checker;

	public HandlerProofTests()
	{
		samples = new ProofSamplesWithHandlers(game, new ProofSamples(game));
		SampleRules rules = new(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
	}

	private ManagedType Format => game.FindSystemType("FormatException");
	private ManagedType Overflow => game.FindSystemType("OverflowException");
	private ManagedType Exception => game.FindSystemType("Exception");
	private CilInstruction Tick => new(CilOpCodes.Callvirt, game.FindMethod("Unit", "Tick").Definition);
	private CilInstruction Count => new(CilOpCodes.Stsfld, game.FindField("Unit", "count").Definition);

	[Test]
	public async Task RightBodiesAreAccepted()
	{
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in samples.GetAll())
			{
				CheckResult result = Check(sample);
				await Assert.That(result.IsAccepted).IsTrue().Because($"{sample.Method}: {result.Obligation} {result.Detail}");
				await Assert.That(LiftedMethodValidator.FindProblem(sample.Lift(new TermFactory(EngineLimits.Default)))).IsNull();
			}
		}
	}

	/// <summary>
	/// A <c>throw</c> of the source says which method it is in. An exception that goes on by itself has none.
	/// </summary>
	[Test]
	public async Task AThrowStatementIsNotTheEndOfAFinallyBlock()
	{
		CheckResult result = Check(samples.Shared(false));

		using (Assert.Multiple())
		{
			await Assert.That(result.Obligation).IsEqualTo(ProofObligation.SameResult);
			await Assert.That(result.Detail).StartsWith("Rethrow");
		}
	}

	/// <summary>
	/// On the path where the other unit is null, its check ends a method without handlers. If there is one, what comes behind the check
	/// still has to be the same.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ACertainExceptionIsOnlyTheEndWithoutAHandler(bool hasHandler)
	{
		ManagedMethod method = game.FindMethod("Unit", "Attack");
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, game.Unit);
		Term other = terms.Argument(1, game.Unit);
		LiftedBlock start = new(0, 0, [], [self], [], [.. Record(1)], BlockExit.Return(null));
		LiftedBlock last = new(1, 0, [], [self], [], [], BlockExit.Return(null)) { Handler = hasHandler ? new BlockEdge(1, []) : null };
		MachineWalk walk = new(new LiftedMethod(method, terms, [], [start, last]), 0, new CutPointMap([new CutPoint(0, 0, [])]), new IlPaths(terms, [terms.IsZero(other)]), e => false);
		CheckResult? problem = walk.Run(Record(2), new IlExit(IlExitKind.Return, null, 0));

		using (Assert.Multiple())
		{
			await Assert.That(walk.HasThrown).IsEqualTo(!hasHandler);
			await Assert.That(problem?.Obligation).IsEqualTo(hasHandler ? ProofObligation.SameEffects : null);
		}

		IReadOnlyList<Effect> Record(int health)
		{
			EffectRecorder recorder = new(terms, 0, [self], []);
			recorder.CheckNotNull(0, other);
			recorder.Store(0, terms.FieldAddress(self, game.FindField("Unit", "health")), game.Int32, terms.Constant((UInt128)health, 32));
			return recorder.Effects;
		}
	}

	/// <summary>
	/// The engine changes some methods before the checker sees them. A handler that got lost there would make a body without it look right.
	/// </summary>
	[Test]
	public async Task ALostHandlerIsNoticed()
	{
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in samples.GetAll())
			{
				LiftedMethod lifted = sample.Lift(new TermFactory(EngineLimits.Default));
				int index = lifted.Blocks.First(b => b.Handler is not null).Index;
				LiftedBlock block = lifted.Blocks[index];
				LiftedBlock without = new(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, block.Effects, block.Exit, block.KnownConditions);
				LiftedMethod changed = new(lifted.Method, lifted.Terms, lifted.Variables, lifted.Blocks.SetItem(index, without), lifted.Types);

				await Assert.That(LiftedMethodValidator.HasSameHandlers(lifted, lifted)).IsTrue();
				await Assert.That(LiftedMethodValidator.HasSameHandlers(lifted, changed)).IsFalse().Because(sample.Method.ToString());
				await Assert.That(LiftedMethodValidator.HasSameHandlers(lifted, NeededFacts.TryAdd(lifted) ?? lifted)).IsTrue();
				await Assert.That(LiftedMethodValidator.HasSameHandlers(lifted, StoreSequence.Apply(KnownValues.Apply(lifted)))).IsTrue();
			}
		}
	}

	/// <summary>
	/// What is in a <c>try</c> block and what is not decides who sees its exceptions.
	/// </summary>
	[Test]
	public async Task EffectsStayOnTheirSideOfATryBlock()
	{
		ProofSample guard = samples.Guard();
		ProofSample rescue = samples.Rescue();
		ProofSample nested = samples.Nested();

		using (Assert.Multiple())
		{
			await Refuse("a call before the block", ProofObligation.SameHandlers, guard with
			{
				Code = [guard.Code[0], guard.Code[1], new(CilOpCodes.Nop), new(CilOpCodes.Leave_S, 7), .. guard.Code[3..]],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 8, [])],
				Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Finally, null, 2, 4, 4, 7)],
			});
			await Refuse("the first call before the block", ProofObligation.SameHandlers, rescue with { Handlers = [rescue.Handlers[0] with { Start = 4 }] });
			await Refuse("a second call behind the block", ProofObligation.SameHandlers, rescue with
			{
				Code =
				[
					.. rescue.Code[..8], new(CilOpCodes.Leave_S, 15),
					new(CilOpCodes.Pop), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Mul), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 17),
					new(CilOpCodes.Ldarg_0), Tick, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
				],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(3, 19, [new LocalBinding(0, t.Symbol(3, 0, 32, game.Int32))])],
				Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, Format, 2, 9, 9, 15)],
			});
			await Refuse("no block at all", ProofObligation.WitnessShape, guard with { Handlers = [] });
			await Refuse("a call of the outer block in the inner one", ProofObligation.SameHandlers, nested with
			{
				Code =
				[
					nested.Code[0], nested.Code[1], new(CilOpCodes.Ldarg_0), Tick, new(CilOpCodes.Leave_S, 9),
					new(CilOpCodes.Pop), new(CilOpCodes.Ldarg_0), Tick, new(CilOpCodes.Rethrow),
					new(CilOpCodes.Leave_S, 14), new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_5), Count, new(CilOpCodes.Leave_S, 14), new(CilOpCodes.Ret),
				],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(3, 15, []), new CutPoint(2, 16, [])],
				Handlers =
				[
					new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 0, 5, 5, 9),
					new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 0, 10, 10, 14),
				],
			});
		}
	}

	[Test]
	public async Task AFinallyBlockRunsExactlyOnceOnEveryWay()
	{
		ProofSample guard = samples.Guard();
		ProofSample early = samples.Early();

		using (Assert.Multiple())
		{
			await Refuse("missing", ProofObligation.SameEffects, guard with { Code = guard.Code.SetItem(3, new(CilOpCodes.Nop)).SetItem(4, new(CilOpCodes.Nop)) });
			await Refuse("doubled", ProofObligation.SameEffects, guard with
			{
				Code = [.. guard.Code[..2], new(CilOpCodes.Leave_S, 6), .. guard.Code[3..6], new(CilOpCodes.Ldc_I4_1), Count, new(CilOpCodes.Ret)],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 9, [])],
			});
			await Refuse("a fault block, which does not run without an exception", ProofObligation.SameEffects, guard with { Handlers = [guard.Handlers[0] with { Kind = CilExceptionHandlerType.Fault }] });
			await Refuse("a catch block that passes the exception on", ProofObligation.SameEffects, guard with
			{
				Code = [.. guard.Code[..3], new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_1), Count, new(CilOpCodes.Rethrow), new(CilOpCodes.Ret)],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 8, [])],
				Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 0, 3, 3, 7)],
			} with { Code = [.. guard.Code[..2], new(CilOpCodes.Leave_S, 7), new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_1), Count, new(CilOpCodes.Rethrow), new(CilOpCodes.Ret)] });
			await Refuse("another value", ProofObligation.SameEffects, guard with { Code = guard.Code.SetItem(3, new(CilOpCodes.Ldc_I4_2)) });
			await Refuse("only on one of two ways", ProofObligation.SameEffects, early with
			{
				Code = [.. early.Code[..9], new(CilOpCodes.Br_S, 9 + 1), .. early.Code[10..]],
				Handlers = [early.Handlers[0] with { End = 7 }],
			}, ProofObligation.ValidBody);
			await Refuse("goes on at the wrong place", ProofObligation.SameResult, early with { Code = early.Code.SetItem(6, new(CilOpCodes.Leave_S, 13)) });
		}
	}

	[Test]
	public async Task ACatchBlockGetsExactlyItsExceptions()
	{
		ProofSample rescue = samples.Rescue();
		ProofSample choose = samples.Choose();
		ProofSample report = samples.Report();
		ProofSample wrap = samples.Wrap();

		using (Assert.Multiple())
		{
			await Refuse("a wider type", ProofObligation.SameBranches, rescue with { Handlers = [rescue.Handlers[0] with { Type = Exception }] });
			await Refuse("every type", ProofObligation.SameBranches, rescue with { Handlers = [rescue.Handlers[0] with { Type = game.Model.ObjectType }] });
			await Refuse("another type", ProofObligation.SameBranches, rescue with { Handlers = [rescue.Handlers[0] with { Type = Overflow }] });
			await Refuse("a narrower type", ProofObligation.SameBranches, report with { Handlers = [report.Handlers[0] with { Type = Format }] }, ProofObligation.SameEffects);
			await Refuse("types of two blocks exchanged", ProofObligation.SameResult, choose with
			{
				Handlers = [choose.Handlers[0] with { Type = Overflow }, choose.Handlers[1] with { Type = Format }],
			}, ProofObligation.SameBranches);
			await Refuse("only the first block", ProofObligation.SameBranches, choose with
			{
				Code = [.. choose.Code[..4], new(CilOpCodes.Leave_S, 9), .. choose.Code[5..8], new(CilOpCodes.Leave_S, 9), .. choose.Code[13..]],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 11, [])],
				Handlers = [choose.Handlers[0]],
			}, ProofObligation.SameResult);
			await Refuse("swallows an exception", ProofObligation.SameResult, report with { Code = report.Code.SetItem(6, new(CilOpCodes.Leave_S, 7)) }, ProofObligation.SameBranches);
			await Refuse("throws the exception again", ProofObligation.SameResult, report with
			{
				Code = [.. report.Code[..2], new(CilOpCodes.Leave_S, 8), new(CilOpCodes.Stloc_0), .. report.Code[4..6], new(CilOpCodes.Ldloc_0), new(CilOpCodes.Throw), new(CilOpCodes.Ret)],
				Locals = [Exception],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(2, 9, [])],
				Handlers = [report.Handlers[0] with { Type = Exception, HandlerEnd = 8 }],
			});
			await Refuse("passes the exception on", ProofObligation.SameResult, wrap with
			{
				Code = [.. wrap.Code[..4], new(CilOpCodes.Pop), new(CilOpCodes.Rethrow)],
				CutPoints = t => [new CutPoint(0, 0, []), new CutPoint(1, 1, []), new CutPoint(2, 6, [])],
				Handlers = [wrap.Handlers[0] with { HandlerEnd = 6 }],
			});
		}
	}

	/// <summary>
	/// A handler finds in a variable what was there when the exception was thrown.
	/// </summary>
	[Test]
	public async Task AHandlerFindsTheValuesOfTheMoment()
	{
		ProofSample rescue = samples.Rescue();
		ImmutableArray<CilInstruction> code = rescue.Code;
		ImmutableArray<CilInstruction> addition = code[4..8];

		using (Assert.Multiple())
		{
			await Refuse("changed too early", ProofObligation.SameHandlers, rescue with { Code = [.. code[..2], .. addition, .. code[2..4], .. code[8..]] });
			await Refuse("changed too late", ProofObligation.SameHandlers, rescue with { Code = [.. code[..4], .. code[8..10], .. addition, .. code[10..]] });
			await Refuse("changed by another number", ProofObligation.SameHandlers, rescue with { Code = code.SetItem(5, new(CilOpCodes.Ldc_I4_2)) });
			await Refuse("claims nothing", ProofObligation.SameLocals, rescue with { CutPoints = t => rescue.CutPoints(t).SetItem(2, new CutPoint(3, 19, [])) });
			await Refuse("claims another value", ProofObligation.SameHandlers, rescue with
			{
				CutPoints = t => rescue.CutPoints(t).SetItem(2, new CutPoint(3, 19, [new LocalBinding(0, t.Argument(1, game.Int32))])),
			});
			await Refuse("connects the handler with an instruction", ProofObligation.WitnessShape, rescue with { CutPoints = t => rescue.CutPoints(t).SetItem(2, new CutPoint(3, 11, [])) });
			await Refuse("connects nothing with the handler", ProofObligation.SameHandlers, rescue with { CutPoints = t => rescue.CutPoints(t).RemoveAt(2) });
			await Refuse("connects the wrong block", ProofObligation.WitnessShape, rescue with { CutPoints = t => rescue.CutPoints(t).SetItem(2, new CutPoint(4, 19, [new LocalBinding(0, t.Symbol(4, 0, 32, game.Int32))])) });
			await Refuse("claims to know the memory", ProofObligation.WitnessShape, rescue with
			{
				CutPoints = t => rescue.CutPoints(t).SetItem(2, new CutPoint(3, 19, [new LocalBinding(0, t.Load(t.Memory(3, 0), t.FieldAddress(null, game.FindField("Unit", "count")), game.Int32))])),
			});
		}
	}

	/// <summary>
	/// The runtime refuses a body in which control enters or leaves a block in the wrong way.
	/// </summary>
	[Test]
	public async Task TheRulesOfIlAreChecked()
	{
		ProofSample guard = samples.Guard();
		ProofSample rescue = samples.Rescue();
		ProofSample report = samples.Report();

		using (Assert.Multiple())
		{
			await Refuse("a branch out of a try block", ProofObligation.ValidBody, guard with { Code = guard.Code.SetItem(2, new(CilOpCodes.Br_S, 6)) });
			await Refuse("a branch out of a finally block", ProofObligation.ValidBody, guard with { Code = guard.Code.SetItem(5, new(CilOpCodes.Leave_S, 6)) });
			await Refuse("a return in a try block", ProofObligation.ValidBody, guard with { Code = guard.Code.SetItem(2, new(CilOpCodes.Ret)) });
			await Refuse("a way into the middle of a try block", ProofObligation.ValidBody, rescue with { Handlers = [rescue.Handlers[0] with { Start = 0, End = 2 }] });
			await Refuse("a handler that starts in its block", ProofObligation.ValidBody, rescue with { Handlers = [rescue.Handlers[0] with { HandlerStart = 10 }] });
			await Refuse("a try block without an end", ProofObligation.ValidBody, guard with { Code = guard.Code.SetItem(2, new(CilOpCodes.Nop)) });
			await Refuse("endfinally in a catch block", ProofObligation.ValidBody, report with { Code = report.Code.SetItem(6, new(CilOpCodes.Endfinally)) });
			await Refuse("rethrow in a finally block", ProofObligation.ValidBody, guard with { Code = guard.Code.SetItem(5, new(CilOpCodes.Rethrow)) });
			await Refuse("the exception stays on the stack", ProofObligation.ValidBody, report with { Handlers = [report.Handlers[0] with { Kind = CilExceptionHandlerType.Finally, Type = null }] });
			await Refuse("a type that is no exception", ProofObligation.ValidBody, rescue with { Handlers = [rescue.Handlers[0] with { Type = game.Unit }] });
		}
	}

	/// <summary>
	/// The changes that make no difference, each with its reason.
	/// </summary>
	private static readonly Dictionary<string, string> Harmless = new(StringComparer.Ordinal)
	{
		["Rescue: exchange 4"] = "the order of the operands of an addition does not matter",
		["Rescue: exchange 12"] = "the order of the operands of a product does not matter",
		["Report: type of handler 0 System.Exception"] = "IL2CPP throws nothing else",
		["Nested: type of handler 1 System.Exception"] = "IL2CPP throws nothing else",
		["Wrap: start of block 0 -1"] = "the instruction before the block does nothing",
		["Nested: end of block 1 -1"] = "the last instruction of the block only jumps behind it",
		["Rest: end of block 1 -1"] = "the last instruction of the block only jumps behind it",
		["Rest: 2 leave.s 7 -> leave.s 11"] = "both leave the block around it, and the first one only gets there later",
		["Rest: 6 leave.s 7 -> leave.s 11"] = "both leave the block around it, and the first one only gets there later",
	};

	[Test]
	public async Task OnlyHarmlessChangesAreAccepted()
	{
		List<string> accepted = [];
		int count = 0;
		foreach (ProofSample sample in samples.GetAll())
		{
			foreach ((string description, ProofSample mutant) in IlMutations.GetAll(game, sample).Where(m => m.Sample.Code.Length == sample.Code.Length).Concat(GetHandlerMutations(sample)))
			{
				count++;
				if (BodyMutationTests.FindReason(checker, mutant) is null)
				{
					accepted.Add($"{sample.Method.Name}: {description}");
				}
			}
		}
		Console.WriteLine($"{count} changes, accepted: {string.Join("; ", accepted)}");
		using (Assert.Multiple())
		{
			await Assert.That(accepted.Except(Harmless.Keys)).IsEmpty();
			await Assert.That(Harmless.Keys.Except(accepted)).IsEmpty().Because("the list should not grow old");
			await Assert.That(count).IsGreaterThan(400);
		}
	}

	/// <summary>
	/// Moves each border of each block by one instruction, and gives each handler another type and another place in the table.
	/// </summary>
	private IEnumerable<(string Description, ProofSample Sample)> GetHandlerMutations(ProofSample sample)
	{
		for (int i = 0; i < sample.Handlers.Length; i++)
		{
			ProofSampleHandler handler = sample.Handlers[i];
			foreach (int step in new[] { -1, 1 })
			{
				yield return ($"start of block {i} {step}", Change(handler with { Start = handler.Start + step }));
				yield return ($"end of block {i} {step}", Change(handler with { End = handler.End + step }));
				yield return ($"border between block and handler {i} {step}", Change(handler with { End = handler.End + step, HandlerStart = handler.HandlerStart + step }));
				yield return ($"start of handler {i} {step}", Change(handler with { HandlerStart = handler.HandlerStart + step }));
				yield return ($"end of handler {i} {step}", Change(handler with { HandlerEnd = handler.HandlerEnd + step }));
			}
			foreach (ManagedType type in new[] { Format, Overflow, Exception }.Where(t => t != handler.Type && handler.Type is not null))
			{
				yield return ($"type of handler {i} {type}", Change(handler with { Type = type }));
			}
			yield return ($"no handler {i}", sample with { Handlers = sample.Handlers.RemoveAt(i) });

			ProofSample Change(ProofSampleHandler changed)
			{
				return sample with { Handlers = sample.Handlers.SetItem(i, changed) };
			}
		}
		if (sample.Handlers.Length > 1)
		{
			yield return ("order of the handlers", sample with { Handlers = [.. sample.Handlers.Reverse()] });
		}
	}

	private async Task Refuse(string mistake, ProofObligation obligation, ProofSample sample, ProofObligation? other = null)
	{
		CheckResult result = Check(sample);
		await Assert.That(result.Obligation == obligation || result.Obligation == other).IsTrue().Because($"{sample.Method.Name}, {mistake}: {result.Obligation} {result.Detail ?? "it was accepted"}");
	}

	private CheckResult Check(ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		return checker.Check(sample.Lift(terms), sample.Generate(terms));
	}
}
