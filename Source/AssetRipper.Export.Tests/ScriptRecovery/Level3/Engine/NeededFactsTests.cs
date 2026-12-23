using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

/// <summary>
/// What a block may rely on because of the blocks before it, and what it may not.
/// </summary>
internal class NeededFactsTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private int count;

	private SampleGame Game => fixture.Game;

	private ManagedType Numbers => Game.Model.GetArrayType(Game.Int32);

	private ManagedField Target => Game.FindField("Unit", "target");

	private ManagedField Alive => Game.FindField("Unit", "alive");

	[Test]
	public async Task AFieldStillHasTheObjectThatWasWrittenIntoIt()
	{
		LiftedMethod method = CreateTarget(true);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(method)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(Print(method)).IsEqualTo("target = P_0;\nif (P_0.health > 0)\n{\ntarget.SetHealth(5);\n}");
		}
	}

	/// <summary>
	/// The same without anything that has looked at the object.
	/// </summary>
	[Test]
	public async Task AnObjectThatNobodyHasCheckedCanBeNull()
	{
		LiftedMethod method = CreateTarget(false);
		LiftedMethod wrong = Claim(method, 1, terms.Load(terms.Memory(1, 0), terms.FieldAddress(terms.Argument(0, Game.Unit), Target), Game.Unit));

		using (Assert.Multiple())
		{
			await Assert.That(NeededFacts.TryAdd(method)).IsNull();
			await Refuse(wrong, ProofObligation.EntryFacts);
		}
	}

	/// <summary>
	/// <c>if (entity is Unit unit) { unit.SetHealth(5); }</c>
	/// </summary>
	[Test]
	public async Task TheResultOfATypeTestIsNotNullIfTheTestHasPassed()
	{
		ManagedMethod method = fixture.AddMethod($"Run{count++}", null, Entity);
		Term entity = terms.Argument(1, Entity);
		Term isUnit = terms.IsInstance(entity, Game.Unit);
		Term unit = terms.Symbol(1, 0, 64, Game.Unit);
		LiftedMethod lifted = new(method, terms, [],
		[
			Block(0, [], BlockExit.Branch(isUnit, new BlockEdge(1, [terms.IfThenElse(isUnit, entity, terms.Null())]), new BlockEdge(2, [])), r => { }),
			Block(1, [unit], BlockExit.Return(null), r => r.Call(0, SetHealth, [unit, terms.Constant(5, 32)])),
			Block(2, [], BlockExit.Return(null), r => { }),
		]);

		await Assert.That(Print(lifted)).IsEqualTo("if (P_0 is Unit)\n{\nUnit unit = P_0 as Unit;\nunit.SetHealth(5);\n}");
	}

	/// <summary>
	/// <c>if (entity is Unit) { target = (Unit)entity; }</c>, where nothing in the machine code of the second block shows the type.
	/// </summary>
	[Test]
	public async Task AnObjectHasTheTypeForWhichItWasTested()
	{
		LiftedMethod right = Create(false);
		LiftedMethod wrong = Create(true);
		Term fact = terms.IsInstance(terms.Symbol(1, 0, 64, Entity), Game.Unit);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(right)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(Print(right)).IsEqualTo("if (P_0 is Unit)\n{\ntarget = (Unit)P_0;\n}");
			await Assert.That(NeededFacts.TryAdd(wrong)).IsNull();
			await Refuse(Claim(wrong, 1, fact), ProofObligation.EntryFacts);
		}

		LiftedMethod Create(bool isOpposite)
		{
			ManagedMethod method = fixture.AddMethod($"Run{count++}", null, Entity);
			Term entity = terms.Argument(1, Entity);
			Term isUnit = terms.IsInstance(entity, Game.Unit);
			Term parameter = terms.Symbol(1, 0, 64, Entity);
			return new LiftedMethod(method, terms, [],
			[
				Block(0, [], BlockExit.Branch(isOpposite ? terms.Not(isUnit) : isUnit, new BlockEdge(1, [entity]), new BlockEdge(2, [])), r => { }),
				Block(1, [parameter], BlockExit.Return(null), r => r.Store(0, terms.FieldAddress(terms.Argument(0, Game.Unit), Target), Game.Unit, parameter)),
				Block(2, [], BlockExit.Return(null), r => { }),
			]);
		}
	}

	/// <summary>
	/// Behind the test of the same object, the machine code checks the type once more, which nothing in the source would say.
	/// </summary>
	[Test]
	public async Task ACheckThatAlwaysPassesIsNotNeeded()
	{
		LiftedMethod method = CreateCast(Game.Unit);
		LiftedMethod other = CreateCast(fixture.Game.Model.GetManagedType(fixture.AddType("Tower", Entity.Definition!).ToTypeSignature()));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(method)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(Print(method)).IsEqualTo("if (P_0 is Unit)\n{\nUnit unit = P_0 as Unit;\ntarget = unit;\n}");
			await Assert.That(NeededFacts.TryAdd(other)?.Blocks[1].KnownConditions.IsEmpty ?? true).IsTrue().Because("the other type is checked for a reason");
		}
	}

	/// <summary>
	/// <c>if (number == 1) { alive = true; }</c>, where the compiler stores the lowest byte of the number.
	/// </summary>
	[Test]
	public async Task ANumberThatIsKnownBecauseOfABranchIsAConstant()
	{
		LiftedMethod isOne = CreateFlag(1, 1);
		LiftedMethod isZero = CreateFlag(0, 1);
		LiftedMethod isTwo = CreateFlag(2, 1);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(isOne)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(Print(isOne)).IsEqualTo("if (P_0 == 1)\n{\nalive = true;\n}");
			await Assert.That(Print(isZero)).IsEqualTo("if (P_0 == 0)\n{\nalive = false;\n}");
			await Assert.That(fixture.FindReason(KnownValues.Apply(NeededFacts.TryAdd(isTwo)!))).IsEqualTo(StubReason.NotExpressible).Because("2 is no bool");
		}
	}

	[Test]
	public async Task ANumberIsOnlyKnownIfAllWaysSayTheSame()
	{
		LiftedMethod method = CreateFlag(1, 2);

		using (Assert.Multiple())
		{
			await Assert.That(NeededFacts.TryAdd(method)).IsNull();
			await Refuse(Claim(method, 2, terms.Equal(terms.Argument(1, Game.Int32), terms.Constant(1, 32))), ProofObligation.EntryFacts);
			await Refuse(Claim(CreateFlag(0, 1), 2, terms.Equal(terms.Argument(1, Game.Int32), terms.Constant(1, 32))), ProofObligation.EntryFacts);
		}
	}

	/// <summary>
	/// The length is read once before the loop, and the array is passed from round to round next to it.
	/// </summary>
	[Test]
	public async Task ALengthThatIsReadOnceIsTheLengthOfTheArray()
	{
		LiftedMethod method = CreateSum((array, length) => (array, length));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(method)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(Print(method)).IsEqualTo("int num = 0;\nforeach (int num2 in P_0)\n{\nnum += num2;\n}\nreturn num;");
		}
	}

	/// <summary>
	/// A round that goes on with another array or another number leaves nothing that holds in every round.
	/// </summary>
	[Test]
	public async Task ALengthMustBelongToTheArrayInEveryRound()
	{
		Term other = terms.Argument(2, Numbers);
		LiftedMethod newArray = CreateSum((array, length) => (other, length));
		LiftedMethod newLength = CreateSum((array, length) => (array, terms.Add(length, terms.Constant(1, 32))));
		LiftedMethod right = CreateSum((array, length) => (array, length));

		using (Assert.Multiple())
		{
			await Assert.That(FindLengths(newArray)).IsEmpty();
			await Assert.That(FindLengths(newLength)).IsEmpty();
			await Refuse(ClaimLength(newArray, null), ProofObligation.EntryFacts);
			await Refuse(ClaimLength(newLength, null), ProofObligation.EntryFacts);
			await Refuse(ClaimLength(right, other), ProofObligation.EntryFacts, right);
		}

		// Says in both blocks of the loop that the third variable is the length of an array, which is the second variable if there is no other.
		LiftedMethod ClaimLength(LiftedMethod method, Term? array)
		{
			return Enumerable.Range(1, 2).Aggregate(method, (m, i) =>
				Claim(m, i, terms.Equal(terms.Symbol(i, 2, 32, Game.Int32), terms.ZeroExtend(terms.ArrayLength(array ?? terms.Symbol(i, 1, 64, Numbers)), 32))));
		}
	}

	/// <summary>
	/// True facts do not make a wrong body right.
	/// </summary>
	[Test]
	public async Task AWrongBodyIsRefusedInSpiteOfTheFacts()
	{
		LiftedMethod flag = NeededFacts.TryAdd(CreateFlag(1, 1))!;
		LiftedMethod sum = NeededFacts.TryAdd(CreateSum((array, length) => (array, length)))!;
		LiftedMethod target = NeededFacts.TryAdd(CreateTarget(true))!;
		LiftedMethod cast = NeededFacts.TryAdd(CreateCast(Game.Unit))!;

		using (Assert.Multiple())
		{
			await RefuseBody("another constant", flag, KnownValues.Apply(CreateFlag(1, 1, (t, x) => t.Constant(0, 8))));
			await RefuseBody("a store on the other way", flag, KnownValues.Apply(NeededFacts.TryAdd(CreateFlag(0, 1))!));
			await RefuseBody("a loop over another array", sum, KnownValues.Apply(NeededFacts.TryAdd(CreateSum((array, length) => (array, length), 2))!));
			await RefuseBody("a call on another object", target, CreateTarget(true, true));
			await RefuseBody("no store", cast, new LiftedMethod(cast.Method, terms, [], [cast.Blocks[0], Block(1, [cast.Blocks[1].Parameters[0]], BlockExit.Return(null), r => { }), cast.Blocks[2]]));
		}

		async Task RefuseBody(string mistake, LiftedMethod method, LiftedMethod other)
		{
			CheckResult result = fixture.Check(method, fixture.Generate(other));
			await Assert.That(result.IsAccepted).IsFalse().Because(mistake);
		}
	}

	private ManagedType Entity => Game.FindType("Entity");

	private ManagedMethod SetHealth => Game.FindMethod("Unit", "SetHealth");

	/// <summary>
	/// <c>target = other; if (other.health &gt; 0) { target.SetHealth(5); }</c>, or a condition that says nothing about the object.
	/// </summary>
	private LiftedMethod CreateTarget(bool isChecked, bool isOtherObject = false)
	{
		ManagedMethod method = fixture.AddMethod($"Run{count++}", null, Game.Unit);
		Term self = terms.Argument(0, Game.Unit);
		Term other = terms.Argument(1, Game.Unit);
		EffectRecorder recorder = new(terms, 0, [self], []);
		recorder.Store(0, terms.FieldAddress(self, Target), Game.Unit, other);
		if (isChecked)
		{
			recorder.CheckNotNull(0, other);
		}
		Term health = recorder.Load(terms.FieldAddress(isChecked ? other : self, Game.FindField("Unit", "health")), Game.Int32);
		return new LiftedMethod(method, terms, [],
		[
			new LiftedBlock(0, 0, [], [self], [], [.. recorder.Effects], BlockExit.Branch(terms.Less(true, terms.Constant(0, 32), health), new BlockEdge(1, []), new BlockEdge(2, []))),
			Block(1, [], BlockExit.Return(null), r => r.Call(0, SetHealth, [isOtherObject ? self : r.Load(terms.FieldAddress(self, Target), Game.Unit), terms.Constant(5, 32)])),
			Block(2, [], BlockExit.Return(null), r => { }),
		]);
	}

	/// <summary>
	/// <c>if (entity is Unit) { target = (T)(entity as Unit); }</c>
	/// </summary>
	private LiftedMethod CreateCast(ManagedType checkedType)
	{
		ManagedMethod method = fixture.AddMethod($"Run{count++}", null, Entity);
		Term self = terms.Argument(0, Game.Unit);
		Term entity = terms.Argument(1, Entity);
		Term isUnit = terms.IsInstance(entity, Game.Unit);
		Term unit = terms.Symbol(1, 0, 64, Game.Unit);
		return new LiftedMethod(method, terms, [],
		[
			Block(0, [], BlockExit.Branch(isUnit, new BlockEdge(1, [terms.IfThenElse(isUnit, entity, terms.Null())]), new BlockEdge(2, [])), r => { }),
			Block(1, [unit], BlockExit.Return(null), r =>
			{
				r.CheckCast(0, unit, checkedType);
				r.Store(0, terms.FieldAddress(self, Target), Game.Unit, unit);
			}),
			Block(2, [], BlockExit.Return(null), r => { }),
		]);
	}

	/// <summary>
	/// <c>if (number == first) { alive = (bool)number; }</c>. If the second number is not 1, that also happens for this number.
	/// </summary>
	private LiftedMethod CreateFlag(uint first, uint second, Func<TermFactory, Term, Term>? convert = null)
	{
		ManagedMethod method = fixture.AddMethod($"Run{count++}", null, Game.Int32);
		Term self = terms.Argument(0, Game.Unit);
		Term number = terms.Argument(1, Game.Int32);
		Term value = convert?.Invoke(terms, number) ?? terms.Truncate(number, 8);
		BlockExit otherwise = second == 1 ? BlockExit.Return(null) : BlockExit.Branch(terms.Equal(number, terms.Constant(second, 32)), new BlockEdge(2, []), new BlockEdge(3, []));
		LiftedBlock store = Block(2, [], BlockExit.Return(null), r => r.Store(0, terms.FieldAddress(self, Alive), Game.Boolean, value));
		LiftedBlock[] blocks =
		[
			Block(0, [], BlockExit.Branch(terms.Equal(number, terms.Constant(first, 32)), new BlockEdge(2, []), new BlockEdge(1, [])), r => { }),
			Block(1, [], otherwise, r => { }),
			store,
		];
		return new LiftedMethod(method, terms, [], second == 1 ? [.. blocks] : [.. blocks, Block(3, [], BlockExit.Return(null), r => { })]);
	}

	/// <summary>
	/// <c>int sum = 0; for (int i = 0; i &lt; array.Length; i++) { sum += array[i]; } return sum;</c>
	/// </summary>
	/// <param name="next">What the next round gets for the array and its length.</param>
	/// <param name="argument">The number of the array among the arguments.</param>
	private LiftedMethod CreateSum(Func<Term, Term, (Term Array, Term Length)> next, int argument = 1)
	{
		ManagedMethod method = fixture.AddMethod($"Run{count++}", Game.Int32, Numbers, Numbers);
		Term self = terms.Argument(0, Game.Unit);
		Term numbers = terms.Argument(argument, Numbers);
		Term zero = terms.Constant(0, 32);
		Term one = terms.Constant(1, 32);
		(Term sum, Term array, Term length, Term index) = GetVariables(1);
		(Term s, Term a, Term l, Term i) = GetVariables(2);
		Term result = terms.Symbol(3, 0, 32, Game.Int32);
		EffectRecorder recorder = new(terms, 2, [self, a], []);
		recorder.ThrowIf(0, terms.Not(terms.Less(false, i, l)), RuntimeException.IndexOutOfRange);
		Term element = recorder.Load(terms.ElementAddress(a, i, Game.Int32), Game.Int32);
		(Term nextArray, Term nextLength) = next(a, l);
		return new LiftedMethod(method, terms, [],
		[
			Block(0, [], BlockExit.Jump(new BlockEdge(1, [zero, numbers, terms.ZeroExtend(terms.ArrayLength(numbers), 32), zero])), r => r.CheckNotNull(0, numbers)),
			new LiftedBlock(1, 1, [sum, array, length, index], [self, array], [], [], BlockExit.Branch(terms.Less(true, index, length), new BlockEdge(2, [sum, array, length, index]), new BlockEdge(3, [sum]))),
			new LiftedBlock(2, 2, [s, a, l, i], [self, a], [], [.. recorder.Effects], BlockExit.Jump(new BlockEdge(1, [terms.Add(s, element), nextArray, nextLength, terms.Add(i, one)]))),
			Block(3, [result], BlockExit.Return(result), r => { }),
		]);

		(Term, Term, Term, Term) GetVariables(int block)
		{
			return (terms.Symbol(block, 0, 32, Game.Int32), terms.Symbol(block, 1, 64, Numbers), terms.Symbol(block, 2, 32, Game.Int32), terms.Symbol(block, 3, 32, Game.Int32));
		}
	}

	private static List<Term> FindLengths(LiftedMethod method)
	{
		return [.. (NeededFacts.TryAdd(method)?.Blocks ?? []).SelectMany(b => b.KnownConditions).Where(c => ConditionFacts.FindKnownLength(c) is not null)];
	}

	private LiftedBlock Block(int index, ImmutableArray<Term> parameters, BlockExit exit, Action<EffectRecorder> run)
	{
		ImmutableArray<Term> known = [terms.Argument(0, Game.Unit)];
		EffectRecorder recorder = new(terms, index, known, []);
		run(recorder);
		return new LiftedBlock(index, (ulong)index, parameters, known, [], [.. recorder.Effects], exit);
	}

	/// <summary>
	/// Does what the engine does for a method that has no body without more facts.
	/// </summary>
	private string Print(LiftedMethod method)
	{
		LiftedMethod extended = NeededFacts.TryAdd(method) ?? throw new InvalidOperationException("There are no facts.");
		return fixture.Print(extended, KnownValues.Apply(extended));
	}

	/// <summary>
	/// The method with a fact that nobody has looked at.
	/// </summary>
	private static LiftedMethod Claim(LiftedMethod method, int index, Term fact)
	{
		LiftedBlock block = method.Blocks[index];
		LiftedBlock changed = new(index, block.Address, block.Parameters, fact.Width == 1 ? block.KnownNonNull : [.. block.KnownNonNull, fact], block.InitializedClasses, block.Effects, block.Exit, fact.Width == 1 ? [fact] : []);
		return new LiftedMethod(method.Method, method.Terms, method.Variables, method.Blocks.SetItem(index, changed), method.Types);
	}

	/// <summary>
	/// Expects that the checker refuses the body that the generator makes when it believes a wrong fact.
	/// </summary>
	/// <param name="method">The method with the wrong fact.</param>
	/// <param name="obligation">What the checker complains about.</param>
	/// <param name="other">A method whose true facts give the body, or null if it comes from the wrong one.</param>
	private async Task Refuse(LiftedMethod method, ProofObligation obligation, LiftedMethod? other = null)
	{
		CheckResult result = fixture.Check(method, fixture.Generate(KnownValues.Apply(other is null ? method : NeededFacts.TryAdd(other)!)));

		await Assert.That(result.Obligation).IsEqualTo(obligation).Because(result.Detail ?? "it was accepted");
	}
}
