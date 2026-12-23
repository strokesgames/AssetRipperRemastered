using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

internal class BodyCheckerTests
{
	private readonly SampleGame game = new();
	private readonly SampleRules rules;
	private readonly BodyChecker checker;
	private ProofSamples? samples;

	private ProofSamples Samples => samples ??= new ProofSamples(game);

	public BodyCheckerTests()
	{
		rules = new SampleRules(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
	}

	[Test]
	public async Task EverySampleIsAccepted()
	{
		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				CheckResult result = checker.Check(sample.Lift(new TermFactory(EngineLimits.Default)), sample.Generate());

				await Assert.That(result.IsAccepted).IsTrue().Because($"{sample}: {result.Obligation} {result.Detail}");
			}
		}
	}

	[Test]
	public async Task EveryProofSampleIsAccepted()
	{
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in Samples.GetStraightLine().Concat(Samples.GetBranching()).Concat(new FlowSamples(game, Samples).GetAll()))
			{
				CheckResult result = Check(sample);

				await Assert.That(result.IsAccepted).IsTrue().Because($"{sample.Method}: {result.Obligation} {result.Detail}");
			}
		}
	}

	[Test]
	public async Task AStackThatIsTooShortIsNoValidBody()
	{
		await Reject(ProofObligation.ValidBody, "takes a value from an empty stack", Samples.Subtract(), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Sub), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task ValuesThatStayOnTheStackAreNoValidBody()
	{
		ProofSample sample = Samples.Subtract();

		await Reject(ProofObligation.ValidBody, "ret leaves values on the stack", sample, [new(CilOpCodes.Ldarg_0), .. sample.Code]);
	}

	[Test]
	public async Task AValueOfAnotherTypeIsNoValidBody()
	{
		ManagedField name = game.FindField("Unit", "name");
		ManagedMethod method = Samples.AddMethod("Rename", game.Unit, game.Unit);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => t.Argument(0, game.Unit), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).IsAccepted).IsTrue();
			// The machine code would return the string, but C# cannot return a string as a unit.
			ProofSample wrong = ProofSamples.OneBlock(method, (t, r) =>
				{
					r.CheckNotNull(0, t.Argument(0, game.Unit));
					return r.Load(t.FieldAddress(t.Argument(0, game.Unit), name), game.Model.StringType);
				},
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, name.Definition), new(CilOpCodes.Ret));
			await Assert.That(Check(wrong).Obligation).IsEqualTo(ProofObligation.ValidBody);
		}
	}

	/// <summary>
	/// <c>return x ? (double)y : z;</c>. Each way alone is right if they meet before the conversion, but the runtime would then take the bits of
	/// one number for another kind of number.
	/// </summary>
	[Test]
	public async Task WaysOnlyMeetWithTheSameKindsOfValues()
	{
		ManagedType real = game.FindSystemType("Double");
		ManagedMethod method = Samples.AddMethod("Mix", real, game.Boolean, game.Int64, real);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => t.IfThenElse(t.IsZero(t.Argument(0, game.Boolean)), t.Argument(2, real), t.ConvertIntegerToFloat(true, t.Argument(1, game.Int64), 64)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 5), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Conv_R8), new(CilOpCodes.Br_S, 6), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).Detail).IsNull();
			await Reject(ProofObligation.ValidBody, "different values are on the stack at instruction 5", sample,
				[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 4), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Br_S, 5), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Conv_R8), new(CilOpCodes.Ret)]);
		}
	}

	[Test]
	public async Task ANumberIsNoBool()
	{
		ManagedMethod method = Samples.AddMethod("ToBool", game.Boolean, game.Int32);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => t.Truncate(t.Argument(0, game.Int32), 8), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret));

		await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.ValidBody);
	}

	[Test]
	public async Task CodeThatIsNeverReachedIsNoValidBody()
	{
		ProofSample sample = Samples.Subtract();

		await Reject(ProofObligation.ValidBody, "never reached", sample, [.. sample.Code, new(CilOpCodes.Ret)]);
	}

	[Test]
	public async Task ABodyWithoutAnEndIsNotValid()
	{
		ProofSample sample = Samples.Subtract();

		await Reject(ProofObligation.ValidBody, "does not end with ret", sample, [.. sample.Code[..^1]]);
	}

	[Test]
	public async Task ABranchToNowhereIsNotValid()
	{
		ProofSample sample = Samples.Subtract();

		await Reject(ProofObligation.ValidBody, "branch 0 has no target", sample, [new(CilOpCodes.Br_S, 100), .. sample.Code]);
	}

	[Test]
	public async Task OnlyBaseCallsAMethodDirectlyThatCanBeOverridden()
	{
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		ManagedMethod method = Samples.AddMethod("TickDirectly", game.FindMethod("Unit", "Tick").ReturnType, game.Unit);
		ProofSample onAnother = ProofSamples.OneBlock(method, (t, r) => r.Call(0, tick, [t.Argument(0, game.Unit)]),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, tick.Definition), new(CilOpCodes.Ret));
		ManagedMethod own = game.FindMethod("Unit", "Enlist");
		ProofSample onItself = ProofSamples.OneBlock(own, (t, r) => r.Call(0, tick, [t.Argument(0, game.Unit)]),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, tick.Definition), new(CilOpCodes.Ret));
		(ManagedMethod derived, ManagedMethod moreDerived) = AddDerivedTypes();
		ProofSample throughBase = CallTick(derived);
		ProofSample pastBase = CallTick(moreDerived);

		using (Assert.Multiple())
		{
			await Assert.That(Check(onAnother).Obligation).IsEqualTo(ProofObligation.ValidBody);
			await Assert.That(Check(onItself).Obligation).IsEqualTo(ProofObligation.ValidBody).Because("this.Tick() calls the override");
			await Assert.That(Check(throughBase).IsAccepted).IsTrue().Because("that is base.Tick()");
			await Assert.That(Check(pastBase).Obligation).IsEqualTo(ProofObligation.ValidBody).Because("base.Tick() means the method of the type in between");
		}

		ProofSample CallTick(ManagedMethod caller)
		{
			return ProofSamples.OneBlock(caller, (t, r) => r.Call(0, tick, [t.Argument(0, caller.Owner)]),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, tick.Definition), new(CilOpCodes.Ret));
		}
	}

	[Test]
	public async Task ADirectCallNeedsAnObjectThatIsNotNull()
	{
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		ManagedMethod method = Samples.AddMethod("Reset", setHealth.ReturnType, game.Unit);
		ImmutableArray<CilInstruction> call = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Call, setHealth.Definition)];
		ProofSample withoutCheck = ProofSamples.OneBlock(method, (t, r) => r.Call(0, setHealth, [t.Argument(0, game.Unit), t.Constant(0, 32)]), [.. call, new(CilOpCodes.Ret)]);
		ProofSample withCheck = ProofSamples.OneBlock(method, (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(0, game.Unit));
				r.Call(0, setHealth, [t.Argument(0, game.Unit), t.Constant(0, 32)]);
				return r.Call(0, setHealth, [t.Argument(0, game.Unit), t.Constant(0, 32)]);
			},
			[.. call[..2], new(CilOpCodes.Callvirt, setHealth.Definition), .. call, new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(Check(withoutCheck).Obligation).IsEqualTo(ProofObligation.ValidBody).Because("C# would check the object");
			await Assert.That(Check(withCheck).IsAccepted).IsTrue();
		}
	}

	[Test]
	public async Task ABranchOnAnUndefinedValueIsRejected()
	{
		ProofSample sample = Samples.TickIfAny();
		TermFactory terms = new(EngineLimits.Default);
		// Both ways do the same, but which one is taken would depend on a local that was never set.
		ImmutableArray<CilInstruction> code = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Brfalse_S, 2), new(CilOpCodes.Ret)];
		GeneratedBody body = ProofSamples.OneBlock(sample.Method, (t, r) => null, code).Generate(terms);
		body.Body.LocalVariables.Add(new CilLocalVariable(game.Int32.Signature));
		body.Body.InitializeLocals = false;

		CheckResult result = checker.Check(ProofSamples.OneBlock(sample.Method, (t, r) => null, code).Lift(terms), body);

		await Assert.That(result.Obligation).IsEqualTo(ProofObligation.DefinedValues);
	}

	[Test]
	public async Task AnUnknownInstructionIsRejected()
	{
		ProofSample sample = Samples.Subtract();

		await Reject(ProofObligation.KnownInstructions, "sizeof", sample, [new(CilOpCodes.Sizeof, game.Point.Definition), new(CilOpCodes.Pop), .. sample.Code]);
	}

	/// <summary>
	/// IL could load the bits, but the exported source would only say <c>float.NaN</c>.
	/// </summary>
	[Test]
	[Arguments(0x7FC00000u, true)]
	[Arguments(0xFFFFFFFFu, false)]
	[Arguments(0xFFC00000u, false)]
	public async Task AConstantThatIsNotANumberHasTheBitsOfIl2Cpp(uint bits, bool isAccepted)
	{
		ManagedMethod method = Samples.AddMethod("GetSpeed", game.Single);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => t.Constant(bits, 32), new(CilOpCodes.Ldc_R4, BitConverter.UInt32BitsToSingle(bits)), new(CilOpCodes.Ret));

		await Assert.That(Check(sample).IsAccepted).IsEqualTo(isAccepted);
	}

	[Test]
	public async Task AShiftByAnUnlimitedCountIsUnknown()
	{
		ManagedMethod method = Samples.AddMethod("Shift", game.Int32, game.Int32, game.Int32);
		// IL does not say what a count of 32 or more does. The machine code takes the count modulo 32.
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => t.ShiftLeft(t.Argument(0, game.Int32), t.And(t.Argument(1, game.Int32), t.Constant(31, 32))),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_S, (sbyte)31), new(CilOpCodes.And), new(CilOpCodes.Shl), new(CilOpCodes.Ret));

		await Assert.That(Check(sample).IsAccepted).IsTrue();
		await Reject(ProofObligation.KnownInstructions, "count that may be too large", sample, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Shl), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AnExceptionFilterIsUnknown()
	{
		ProofSample sample = new ProofSamplesWithHandlers(game, Samples).Report();
		TermFactory terms = new(EngineLimits.Default);
		GeneratedBody body = sample.Generate(terms);
		CilExceptionHandler handler = body.Body.ExceptionHandlers.Single();
		handler.HandlerType = CilExceptionHandlerType.Filter;
		handler.FilterStart = handler.HandlerStart;

		await Assert.That(checker.Check(sample.Lift(terms), body).Obligation).IsEqualTo(ProofObligation.KnownInstructions);
	}

	[Test]
	public async Task AWitnessMustFitTheBody()
	{
		ProofSample sum = Samples.Sum();
		TermFactory terms = new(EngineLimits.Default);
		Term unknown = terms.Symbol(1, 0, 32, game.Int32);

		using (Assert.Multiple())
		{
			await RejectWitness(sum, points => []);
			await RejectWitness(sum, points => points.RemoveAt(0));
			await RejectWitness(sum, points => points.SetItem(0, new CutPoint(0, 1, [])));
			await RejectWitness(sum, points => points.Add(new CutPoint(0, 4, [])));
			await RejectWitness(sum, points => points.Add(points[1]));
			await RejectWitness(sum, points => points.SetItem(2, points[2] with { Block = 3 }));
			await RejectWitness(sum, points => points.SetItem(2, points[2] with { Block = -1 }));
			await RejectWitness(sum, points => points.SetItem(2, points[2] with { Block = 1 }));
			await RejectWitness(sum, points => points.SetItem(2, points[2] with { Instruction = 100 }));
			await RejectWitness(sum, points => points.SetItem(0, points[0] with { Locals = [new LocalBinding(0, points[1].Locals[0].Value)] }));
			await RejectWitness(sum, points => points.SetItem(1, points[1] with { Locals = [new LocalBinding(2, points[1].Locals[0].Value)] }));
			await RejectWitness(sum, points => points.SetItem(1, points[1] with { Locals = [points[1].Locals[0], points[1].Locals[0]] }));
			await RejectWitness(sum, points => points.SetItem(2, points[2] with { Locals = points[1].Locals }));
			// The values on the stack would be lost at a cut point.
			await RejectWitness(sum, points => points.SetItem(1, points[1] with { Instruction = 5 }));
			await Assert.That(Check(Samples.Subtract() with { EmptyCalls = [1] }).Obligation).IsEqualTo(ProofObligation.WitnessShape);
		}

		async Task RejectWitness(ProofSample sample, Func<ImmutableArray<CutPoint>, ImmutableArray<CutPoint>> change)
		{
			CheckResult result = Check(sample with { CutPoints = t => change(sample.CutPoints(t)) });
			await Assert.That(result.Obligation).IsEqualTo(ProofObligation.WitnessShape).Because(result.Detail ?? "it was accepted");
		}
	}

	[Test]
	public async Task ALoopNeedsACutPoint()
	{
		ProofSample sample = Samples.Subtract();
		// Waits until the first argument is not zero. The loop does not go back to the start of the method, which is a cut point.
		ImmutableArray<CilInstruction> loop = [new(CilOpCodes.Nop), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 1)];

		await Reject(ProofObligation.CutCycles, "repeats without a cut point", sample, [.. loop, .. sample.Code]);
	}

	[Test]
	public async Task FactsOnEntryAreShownAgain()
	{
		ProofSample sample = Samples.TickIfAny();
		// The machine code looks at another argument, so nothing says that the object is not null.
		ManagedMethod method = Samples.AddMethod("TickIfAnyOther", sample.Method.ReturnType, game.Unit, game.Unit);
		ProofSample wrong = sample with { Method = method, Lift = Lift, Code = sample.Code.SetItem(0, new(CilOpCodes.Ldarg_1)) };
		ProofSample invented = ProofSamples.OneBlock(method, (t, r) => null, new CilInstruction(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(Check(wrong).Obligation).IsEqualTo(ProofObligation.EntryFacts);
			await Assert.That(Check(invented).IsAccepted).IsTrue();
			await Assert.That(Check(invented with { Lift = InventFact }).Obligation).IsEqualTo(ProofObligation.EntryFacts);
			await Assert.That(Check(invented with { Lift = InventInitialization }).Obligation).IsEqualTo(ProofObligation.EntryFacts);
		}

		LiftedMethod Lift(TermFactory terms)
		{
			LiftedMethod original = sample.Lift(terms);
			BlockExit exit = BlockExit.Branch(terms.IsZero(terms.Argument(1, game.Unit)), new BlockEdge(2, []), new BlockEdge(1, []));
			return new LiftedMethod(method, terms, [], original.Blocks.SetItem(0, new LiftedBlock(0, 0, [], [], [], [], exit)));
		}

		LiftedMethod InventFact(TermFactory terms)
		{
			return new LiftedMethod(method, terms, [], [new LiftedBlock(0, 0, [], [terms.Argument(0, game.Unit)], [], [], BlockExit.Return(null))]);
		}

		LiftedMethod InventInitialization(TermFactory terms)
		{
			return new LiftedMethod(method, terms, [], [new LiftedBlock(0, 0, [], [], [game.Registry], [], BlockExit.Return(null))]);
		}
	}

	[Test]
	public async Task InitializationsAreShownForEveryWayIntoABlock()
	{
		ManagedField size = game.FindField("Registry", "size");
		ManagedMethod method = Samples.AddMethod("Count", game.Int32, game.Boolean);
		ImmutableArray<CilInstruction> code =
		[
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 4),
			new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stsfld, size.Definition),
			new(CilOpCodes.Ldsfld, size.Definition), new(CilOpCodes.Ret),
		];
		ProofSample sample = new(method, t => Lift(t, []), code, [], _ => [new CutPoint(0, 0, []), new CutPoint(1, 2, []), new CutPoint(2, 4, [])], []);

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).IsAccepted).IsTrue().Because(Check(sample).Detail ?? "");
			await Assert.That(Check(sample with { Lift = t => Lift(t, [game.Registry]) }).Obligation).IsEqualTo(ProofObligation.EntryFacts).Because("one way does not initialize the class");
		}

		LiftedMethod Lift(TermFactory terms, ImmutableArray<ManagedType> initialized)
		{
			Term address = terms.FieldAddress(null, size);
			EffectRecorder store = new(terms, 1, [], []);
			store.InitializeClass(0, game.Registry);
			store.Store(0, address, game.Int32, terms.Constant(1, 32));
			EffectRecorder load = new(terms, 2, [], initialized);
			load.InitializeClass(0, game.Registry);
			return new LiftedMethod(method, terms, [],
			[
				new LiftedBlock(0, 0, [], [], [], [], BlockExit.Branch(terms.IsZero(terms.Argument(0, game.Boolean)), new BlockEdge(2, []), new BlockEdge(1, []))),
				new LiftedBlock(1, 0, [], [], [], [.. store.Effects], BlockExit.Jump(new BlockEdge(2, []))),
				new LiftedBlock(2, 0, [], [], initialized, [.. load.Effects], BlockExit.Return(load.Load(address, game.Int32))),
			]);
		}
	}

	[Test]
	public async Task AMissingStoreChangesTheEffects()
	{
		ProofSample sample = Samples.Heal();

		await Reject(ProofObligation.SameEffects, "is missing", sample with { Lift = WithoutTheCall }, [.. sample.Code[..3], sample.Code[^1]]);

		LiftedMethod WithoutTheCall(TermFactory terms)
		{
			LiftedMethod method = sample.Lift(terms);
			LiftedBlock block = method.Blocks[0];
			return new LiftedMethod(method.Method, terms, [], [new LiftedBlock(0, 0, [], [], [], block.Effects[..^1], block.Exit)]);
		}
	}

	[Test]
	public async Task NullChecksInARowCanComeInAnyOrder()
	{
		ManagedMethod method = Samples.AddMethod("CheckBoth", game.Int32, game.Unit, game.Unit);
		ManagedField health = game.FindField("Unit", "health");
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => Lift(t, r, false),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Add), new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).IsAccepted).IsTrue();
			await Assert.That(Check(sample with { Lift = ProofSamples.OneBlock(method, (t, r) => Lift(t, r, true)).Lift }).IsAccepted).IsTrue().Because("both throw the same exception from the same state");
		}

		Term Lift(TermFactory terms, EffectRecorder recorder, bool isReversed)
		{
			Term first = terms.Argument(isReversed ? 1 : 0, game.Unit);
			Term second = terms.Argument(isReversed ? 0 : 1, game.Unit);
			recorder.CheckNotNull(0, first);
			recorder.CheckNotNull(0, second);
			return terms.Add(recorder.Load(terms.FieldAddress(first, health), game.Int32), recorder.Load(terms.FieldAddress(second, health), game.Int32));
		}
	}

	[Test]
	public async Task AnotherConstantChangesTheResult()
	{
		ProofSample sample = Samples.GreaterWithoutBranch();

		await Reject(ProofObligation.SameResult, "instead of", sample, sample.Code.SetItem(3, new(CilOpCodes.Ldc_I4_0)));
	}

	[Test]
	public async Task AThrowIsNoReturn()
	{
		ManagedMethod method = Samples.AddMethod("Pass", game.Unit, game.Unit);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(0, game.Unit));
				return t.Argument(0, game.Unit);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Throw));

		await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.SameResult);
	}

	[Test]
	public async Task AnInvertedBranchIsNoticed()
	{
		ProofSample sample = Samples.TickIfAny();
		ProofSample withoutCall = sample with { Lift = WithoutEffects, Code = [.. sample.Code[..2], new(CilOpCodes.Nop), new(CilOpCodes.Nop), .. sample.Code[4..]] };

		await Assert.That(Check(withoutCall).IsAccepted).IsTrue();
		await Reject(ProofObligation.SameBranches, "block 1 ends with Return, the IL goes on at instruction 5", withoutCall, withoutCall.Code.SetItem(1, new(CilOpCodes.Brtrue_S, 5)));

		LiftedMethod WithoutEffects(TermFactory terms)
		{
			LiftedMethod method = sample.Lift(terms);
			return new LiftedMethod(method.Method, terms, [], method.Blocks.SetItem(1, new LiftedBlock(1, 0, [], [], [], [], BlockExit.Return(null))));
		}
	}

	[Test]
	public async Task ALoopThatCountsDifferentlyIsNoticed()
	{
		ProofSample sample = Samples.Sum();

		await Reject(ProofObligation.SameLocals, "local 1 holds", sample, sample.Code.SetItem(12, new(CilOpCodes.Ldc_I4_2)));
	}

	[Test]
	public async Task AnArgumentMustKeepItsValueUntilTheNextBlock()
	{
		ProofSample sample = Samples.Sum();
		ImmutableArray<CilInstruction> code = sample.Code.SetItem(14, new(CilOpCodes.Starg_S, (byte)0));
		// The loop variable never changes in the machine code of this method, so only the argument is wrong.
		ProofSample wrong = sample with { Lift = WithoutStep, Code = code };

		CheckResult result = Check(wrong);

		using (Assert.Multiple())
		{
			await Assert.That(result.Obligation).IsEqualTo(ProofObligation.SameLocals);
			await Assert.That(result.Detail).Contains("argument 0 is changed");
		}

		LiftedMethod WithoutStep(TermFactory terms)
		{
			LiftedMethod method = sample.Lift(terms);
			LiftedBlock loop = method.Blocks[1];
			BlockEdge again = loop.Exit.Edges[0] with { Arguments = [loop.Exit.Edges[0].Arguments[0], loop.Parameters[1]] };
			LiftedBlock changed = new(1, 0, loop.Parameters, [], [], [], BlockExit.Branch(loop.Exit.Value!, again, loop.Exit.Edges[1]));
			return new LiftedMethod(method.Method, terms, [], method.Blocks.SetItem(1, changed));
		}
	}

	[Test]
	public async Task ALocalThatWasNeverSetIsUndefined()
	{
		ProofSample sample = Samples.Exchange();
		TermFactory terms = new(EngineLimits.Default);
		GeneratedBody body = (sample with { Code = sample.Code.SetItem(2, new(CilOpCodes.Pop)) }).Generate(terms);
		body.Body.InitializeLocals = false;

		await Assert.That(checker.Check(sample.Lift(terms), body).Obligation).IsEqualTo(ProofObligation.DefinedValues);
	}

	[Test]
	public async Task AReferenceIsNoNumber()
	{
		ManagedType reference = game.Model.GetByReferenceType(game.Int32);
		ManagedMethod method = Samples.AddMethod("GetAddress", game.Int64, reference);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => t.Constant(0, 64),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Conv_U), new(CilOpCodes.Conv_U8), new(CilOpCodes.Ret));

		await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.DefinedValues);
	}

	[Test]
	public async Task AnAddedCallMustBeEmpty()
	{
		SampleMethod unitConstructor = SampleMethods.GetAll(game).Single(s => s.Method == game.FindMethod("Unit", ".ctor"));
		ProofSample sample = ProofSamples.Convert(unitConstructor);
		TypeDefinition entity = game.FindType("Entity").Definition!;

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).IsAccepted).IsTrue();
			await Assert.That(Check(sample with { EmptyCalls = [] }).Obligation).IsEqualTo(ProofObligation.SameEffects).Because("the call is not claimed to be empty");
			rules.Empty.Clear();
			await Assert.That(Check(sample).IsAccepted).IsTrue().Because("the only constructor of the base type is a part of this one, which does nothing");
			MethodDefinition other = new(".ctor", entity.Methods.First(m => m.IsConstructor).Attributes, MethodSignature.CreateInstance(entity.DeclaringModule!.CorLibTypeFactory.Void, [entity.DeclaringModule.CorLibTypeFactory.Int32]));
			entity.Methods.Add(other);
			await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.EmptyCall).Because("the source could have called the other constructor");
		}
	}

	[Test]
	public async Task AnAddedCallReturnsNothing()
	{
		ManagedMethod getCount = game.FindMethod("Unit", "GetCount");
		ManagedMethod method = Samples.AddMethod("Forget", game.FindMethod("Unit", "Tick").ReturnType);
		rules.Empty.Add(getCount);
		ProofSample sample = ProofSamples.OneBlock(method, (t, r) => null, new(CilOpCodes.Call, getCount.Definition), new(CilOpCodes.Pop), new(CilOpCodes.Ret));

		CheckResult result = Check(sample with { EmptyCalls = [0] });

		using (Assert.Multiple())
		{
			await Assert.That(result.Obligation).IsEqualTo(ProofObligation.ValidBody);
			await Assert.That(result.Detail).Contains("it returns a value");
		}
	}

	[Test]
	public async Task MembersMustBeAccessible()
	{
		ProofSample sample = Samples.Heal();
		ManagedField alive = game.FindField("Unit", "alive");
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).IsAccepted).IsTrue();
			await Assert.That(rules.Questions!.All(q => q.Receiver == game.Unit)).IsTrue();
			await RejectMember(rules.Hidden, alive, sample);
			await RejectMember(rules.Hidden, setHealth, sample);
			await RejectMember(rules.CompilerGenerated, alive, sample);
			await RejectMember(rules.CompilerGenerated, setHealth, sample);
			await RejectMember(rules.Hidden, game.Int32, Samples.Exchange());
		}

		async Task RejectMember(HashSet<object> list, object member, ProofSample user)
		{
			list.Add(member);
			await Assert.That(Check(user).Obligation).IsEqualTo(ProofObligation.AccessibleMembers).Because(member.ToString()!);
			list.Remove(member);
		}
	}

	/// <summary>
	/// A body that uses a hidden member but also does something else has the worse problem of the two.
	/// </summary>
	[Test]
	public async Task WhatABodyDoesCountsBeforeItsNames()
	{
		ProofSample sample = Samples.Heal();
		rules.Hidden.Add(game.FindField("Unit", "alive"));

		using (Assert.Multiple())
		{
			await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.AccessibleMembers);
			await Assert.That(Check(sample with { Code = [new(CilOpCodes.Nop), .. sample.Code[3..]] }).Obligation).IsEqualTo(ProofObligation.SameEffects);
		}
	}

	/// <summary>
	/// Native compilers put the accessors of properties into their callers.
	/// </summary>
	[Test]
	public async Task AnAccessorCanBeACallOrItsCode()
	{
		(ManagedField rank, ManagedMethod getRank, ManagedMethod setRank) = AddProperty();
		ManagedMethod method = Samples.AddMethod("Promote", setRank.ReturnType, game.Unit);
		ImmutableArray<CilInstruction> code =
		[
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, getRank.Definition), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add),
			new(CilOpCodes.Callvirt, setRank.Definition), new(CilOpCodes.Ret),
		];
		ProofSample called = ProofSamples.OneBlock(method, (t, r) =>
			{
				Term unit = t.Argument(0, game.Unit);
				r.CheckNotNull(0, unit);
				Term old = r.Call(0, getRank, [unit])!;
				return r.Call(0, setRank, [unit, t.Add(old, t.Constant(1, 32))]);
			}, code);

		using (Assert.Multiple())
		{
			await Assert.That(Check(called).IsAccepted).IsTrue();
			await Assert.That(Check(Inlined(rank, 1)).IsAccepted).IsTrue();
			await Assert.That(Check(Inlined(rank, 2)).Obligation).IsEqualTo(ProofObligation.SameEffects);
			await Assert.That(Check(Inlined(game.FindField("Unit", "health"), 1)).Obligation).IsEqualTo(ProofObligation.SameEffects).Because("it is another field");
			// Any other body of an accessor stays behind its call.
			getRank.Definition.CilMethodBody!.Instructions.Insert(0, new CilInstruction(CilOpCodes.Nop));
			await Assert.That(Check(Inlined(rank, 1)).Obligation).IsEqualTo(ProofObligation.SameEffects);
		}

		ProofSample Inlined(ManagedField field, uint amount)
		{
			return ProofSamples.OneBlock(method, (t, r) =>
				{
					Term unit = t.Argument(0, game.Unit);
					Term address = t.FieldAddress(unit, field);
					r.CheckNotNull(0, unit);
					r.Store(0, address, game.Int32, t.Add(r.Load(address, game.Int32), t.Constant(amount, 32)));
					return null;
				}, code);
		}
	}

	[Test]
	public async Task OnlyAConstructorWritesAReadOnlyField()
	{
		ManagedField health = game.FindField("Unit", "health");
		ProofSample constructor = ProofSamples.OneBlock(game.FindMethod("Unit", ".ctor"), (t, r) =>
			{
				r.Store(0, t.FieldAddress(t.Argument(0, game.Unit), health), game.Int32, t.Constant(5, 32));
				return r.Call(0, game.FindMethod("Entity", ".ctor"), [t.Argument(0, game.Unit)]);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stfld, health.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, game.FindMethod("Entity", ".ctor").Definition), new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(Check(Samples.Heal()).IsAccepted).IsTrue();
			health.Definition.IsInitOnly = true;
			await Assert.That(Check(Samples.Heal()).Obligation).IsEqualTo(ProofObligation.AccessibleMembers);
			await Assert.That(Check(constructor).IsAccepted).IsTrue().Because("that is a field initializer");
		}
	}

	[Test]
	public async Task ALimitIsAStubAndNoVerdict()
	{
		ProofSample sample = Samples.Sum();
		TermFactory terms = new(EngineLimits.Default);
		LiftedMethod method = sample.Lift(terms);
		GeneratedBody body = sample.Generate(terms);
		TermFactory small = new(EngineLimits.Default with { TermWork = terms.Work + 1 });
		LiftedMethod limited = sample.Lift(small);

		using (Assert.Multiple())
		{
			await Assert.That(checker.Check(method, body).IsAccepted).IsTrue();
			await Assert.That(() => checker.Check(limited, sample.Generate(small))).Throws<StubException>();
		}
	}

	/// <summary>
	/// Adds <c>public int Rank { get; set; }</c> to Unit.
	/// </summary>
	private (ManagedField Field, ManagedMethod Getter, ManagedMethod Setter) AddProperty()
	{
		TypeSignature number = game.Int32.Signature;
		TypeDefinition unit = game.Unit.Definition!;
		FieldDefinition field = new("<Rank>k__BackingField", FieldAttributes.Private, new FieldSignature(number));
		unit.Fields.Add(field);
		MethodDefinition getter = new("get_Rank", MethodAttributes.Public | MethodAttributes.SpecialName, MethodSignature.CreateInstance(number));
		getter.CilMethodBody = ProofSample.CreateBody([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, field), new(CilOpCodes.Ret)], []);
		unit.Methods.Add(getter);
		MethodDefinition setter = new("set_Rank", MethodAttributes.Public | MethodAttributes.SpecialName, MethodSignature.CreateInstance(game.Scripts.CorLibTypeFactory.Void, [number]));
		setter.CilMethodBody = ProofSample.CreateBody([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, field), new(CilOpCodes.Ret)], []);
		unit.Methods.Add(setter);
		PropertyDefinition property = new("Rank", PropertyAttributes.None, PropertySignature.CreateInstance(number));
		property.SetSemanticMethods(getter, setter);
		unit.Properties.Add(property);
		return (game.Model.GetManagedField(field), game.Model.GetManagedMethod(getter), game.Model.GetManagedMethod(setter));
	}

	/// <summary>
	/// Two types below Unit, of which the first one overrides Tick. Each gets a method in which it could call the original.
	/// </summary>
	private (ManagedMethod Derived, ManagedMethod MoreDerived) AddDerivedTypes()
	{
		TypeSignature nothing = game.Scripts.CorLibTypeFactory.Void;
		TypeDefinition elite = new(null, "Elite", TypeAttributes.Public, game.Unit.Definition);
		game.Scripts.TopLevelTypes.Add(elite);
		MethodDefinition tick = new("Tick", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, MethodSignature.CreateInstance(nothing));
		elite.Methods.Add(tick);
		TypeDefinition champion = new(null, "Champion", TypeAttributes.Public, elite);
		game.Scripts.TopLevelTypes.Add(champion);
		MethodDefinition rest = new("Rest", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(nothing));
		champion.Methods.Add(rest);
		return (game.Model.GetManagedMethod(tick), game.Model.GetManagedMethod(rest));
	}

	/// <summary>
	/// Checks that a sample is accepted and that with other IL it violates exactly the given obligation.
	/// </summary>
	private async Task Reject(ProofObligation obligation, string detail, ProofSample sample, params ImmutableArray<CilInstruction> code)
	{
		CheckResult result = Check(sample with { Code = code });

		using (Assert.Multiple())
		{
			await Assert.That(result.Obligation).IsEqualTo(obligation).Because(result.Detail ?? "it was accepted");
			await Assert.That(result.Detail ?? "").Contains(detail);
		}
	}

	private CheckResult Check(ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		return checker.Check(sample.Lift(terms), sample.Generate(terms));
	}
}
