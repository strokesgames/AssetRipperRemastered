using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Structures that are cleared and then get their fields one after the other.
/// </summary>
internal class StoreSequenceTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private ManagedMethod? method;

	private SampleGame Game => fixture.Game;

	private ManagedType PointReference => Game.Model.GetByReferenceType(Game.Point);

	/// <summary>
	/// <c>point = default; point.X = health; point.Y = count;</c>, where the point could contain either field.
	/// </summary>
	[Test]
	public async Task AStructureIsClearedBeforeItGetsItsFields()
	{
		LiftedMethod method = Create((t, r, x, y) =>
		{
			Clear(t, r, x, y);
			r.Store(0, x, Game.Int32, ReadHealth(t, r));
			r.Store(0, y, Game.Int32, ReadCount(t, r));
		});
		LiftedMethod plan = StoreSequence.Apply(method);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(method)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(fixture.Print(method, plan)).IsEqualTo("P_0 = default;\nP_0.X = health;\nP_0.Y = count;");
		}
	}

	[Test]
	public async Task StoresToDifferentPlacesStayAsTheyAre()
	{
		LiftedMethod method = Create((t, r, x, y) =>
		{
			r.Store(0, y, Game.Int32, t.Constant(1, 32));
			r.Store(0, x, Game.Int32, t.Constant(2, 32));
		});

		await Assert.That(StoreSequence.Apply(method)).IsSameReferenceAs(method);
	}

	/// <summary>
	/// Both references can lead to the same point, so the last value has to be written last.
	/// </summary>
	[Test]
	public async Task StoresThatMayGoToTheSamePlaceKeepTheirOrder()
	{
		ManagedMethod method = fixture.AddMethod("Run", null, PointReference, PointReference);
		LiftedMethod lifted = EmissionFixture.Lift(method, (t, r) =>
		{
			ManagedField field = Game.FindField("Point", "X");
			Term first = t.FieldAddress(t.Argument(1, PointReference), field);
			Term second = t.FieldAddress(t.Argument(2, PointReference), field);
			r.Store(0, first, Game.Int32, t.Constant(1, 32));
			r.Store(0, second, Game.Int32, t.Constant(2, 32));
			r.Store(0, first, Game.Int32, t.Constant(3, 32));
			return null;
		}, types: new SampleTypeLayout(Game.Model));

		await Assert.That(StoreSequence.Apply(lifted).Blocks[0].Effects.Select(e => (int)e.Arguments[1].Value)).IsEquivalentTo([1, 2, 3], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>
	/// <c>int num = 5; unit.AddTo(ref num);</c>, where the compiler checks the unit before it gives the variable its value.
	/// </summary>
	[Test]
	public async Task AVariableGetsItsValueBeforeTheCheckForTheCall()
	{
		ManagedMethod run = fixture.AddMethod("Run", null, Game.Unit, Game.Unit);
		LiftedMethod lifted = Lift((t, r, variable) => t.Constant(5, 32), 1);
		LiftedMethod dependent = Lift((t, r, variable) => r.Load(t.FieldAddress(t.Argument(1, Game.Unit), Game.FindField("Unit", "health")), Game.Int32), 1);
		LiftedMethod other = Lift((t, r, variable) => t.Constant(5, 32), 2);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(lifted)).IsEqualTo("int num = 5;\nP_0.AddTo(ref num);");
			await Assert.That(fixture.Print(dependent)).IsEqualTo("int num = P_0.health;\nP_0.AddTo(ref num);");
			await Assert.That(fixture.FindReason(other)).IsEqualTo(StubReason.NullCheckWithoutSource).Because("the check is about another unit");
		}

		LiftedMethod Lift(Func<TermFactory, EffectRecorder, Term, Term> compute, int @checked)
		{
			LiftedMethod result = EmissionFixture.Lift(run, (t, r) =>
			{
				Term variable = t.VariableAddress(0, Game.Int32);
				r.CheckNotNull(0, t.Argument(1, Game.Unit));
				r.CheckNotNull(0, t.Argument(@checked, Game.Unit));
				r.Store(0, variable, Game.Int32, compute(t, r, variable));
				r.Call(0, Game.FindMethod("Unit", "AddTo"), [t.Argument(1, Game.Unit), variable]);
				return null;
			});
			return new LiftedMethod(run, result.Terms, [new FrameVariable(0, Game.Int32)], result.Blocks);
		}
	}

	/// <summary>
	/// <c>int number = (int)Math.Ceiling(value); AddTo(ref number);</c>, where the class of the function is initialized first.
	/// </summary>
	[Test]
	public async Task AVariableCanGetTheResultOfAFunction()
	{
		Game.AddNumberMethods();
		ManagedMethod run = fixture.AddMethod("Run", null, fixture.Double);
		LiftedMethod rounded = Lift(t => t.FloatFunction(NumberFunction.Ceiling, t.Argument(1, fixture.Double)));
		LiftedMethod plain = Lift(t => t.Argument(1, fixture.Double));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(rounded)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(fixture.Print(rounded, StoreSequence.Apply(rounded))).IsEqualTo("int num = (int)Math.Ceiling(P_0);\nAddTo(ref num);");
			await Assert.That(StoreSequence.Apply(plain)).IsSameReferenceAs(plain).Because("the class belongs to something else");
		}

		LiftedMethod Lift(Func<TermFactory, Term> compute)
		{
			LiftedMethod lifted = EmissionFixture.Lift(run, (t, r) =>
			{
				Term variable = t.VariableAddress(0, Game.Int32);
				r.InitializeClass(0, Game.Model.NumberMethods.FindAll(NumberFunction.Ceiling, 64)[0].Owner);
				r.Store(0, variable, Game.Int32, t.ConvertFloatToSigned(compute(t), 32));
				r.Call(0, Game.FindMethod("Unit", "AddTo"), [t.Argument(0, Game.Unit), variable]);
				return null;
			});
			return new LiftedMethod(run, lifted.Terms, [new FrameVariable(0, Game.Int32)], lifted.Blocks);
		}
	}

	/// <summary>
	/// <c>int number = purse.GetCoins(); AddTo(ref number);</c>, where the static constructor of the structure runs first.
	/// </summary>
	[Test]
	public async Task AVariableCanGetAPartOfAStructure()
	{
		TypeDefinition definition = fixture.AddType("Purse", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		fixture.AddMethod(definition, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
		ManagedType purse = Game.Model.GetManagedType(definition);
		ManagedField coins = fixture.AddField(definition, "coins", Game.Int32, FieldAttributes.Private);
		SampleTypeLayout layout = new(Game.Model);
		ManagedMethod getCoins = fixture.AddMethod(definition, "GetCoins", MethodAttributes.Public, Game.Int32);
		fixture.Meanings[getCoins] = new CalleeMeaning(EmissionFixture.Lift(getCoins, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getCoins.ArgumentTypes[0]), coins), Game.Int32), null, layout));
		ManagedMethod run = fixture.AddMethod("Run", null, purse);
		LiftedMethod lifted = EmissionFixture.Lift(run, (t, r) =>
		{
			Term variable = t.VariableAddress(0, Game.Int32);
			r.InitializeClass(0, purse);
			r.Store(0, variable, Game.Int32, t.Member(t.Argument(1, purse), 0, Game.Int32));
			r.Call(0, Game.FindMethod("Unit", "AddTo"), [t.Argument(0, Game.Unit), variable]);
			return null;
		}, null, layout);
		LiftedMethod method = new(run, lifted.Terms, [new FrameVariable(0, Game.Int32)], lifted.Blocks, layout);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(method)).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(fixture.Print(method, StoreSequence.Apply(method))).IsEqualTo("int coins = P_0.GetCoins();\nAddTo(ref coins);");
		}
	}

	/// <summary>
	/// The order of the plan is only a guess. The checker still sees when each value was read.
	/// </summary>
	[Test]
	public async Task ABodyWithAnotherOrderIsRefused()
	{
		LiftedMethod right = Create((t, r, x, y) =>
		{
			Clear(t, r, x, y);
			r.Store(0, x, Game.Int32, ReadHealth(t, r));
			r.Store(0, y, Game.Int32, ReadCount(t, r));
		});
		LiftedMethod early = Create((t, r, x, y) =>
		{
			Term health = ReadHealth(t, r);
			Clear(t, r, x, y);
			r.Store(0, x, Game.Int32, health);
			r.Store(0, y, Game.Int32, ReadCount(t, r));
		});
		LiftedMethod swapped = Create((t, r, x, y) =>
		{
			Clear(t, r, x, y);
			r.Store(0, y, Game.Int32, ReadCount(t, r));
			r.Store(0, x, Game.Int32, ReadHealth(t, r));
		});
		LiftedMethod half = Create((t, r, x, y) =>
		{
			r.Store(0, x, Game.Int32, t.Constant(0, 32));
			r.Store(0, x, Game.Int32, ReadHealth(t, r));
			r.Store(0, y, Game.Int32, ReadCount(t, r));
		});
		LiftedMethod other = Create((t, r, x, y) =>
		{
			Clear(t, r, x, y);
			r.Store(0, x, Game.Int32, ReadCount(t, r));
			r.Store(0, y, Game.Int32, ReadHealth(t, r));
		});
		LiftedMethod uncleared = Create((t, r, x, y) =>
		{
			r.Store(0, x, Game.Int32, ReadHealth(t, r));
			r.Store(0, y, Game.Int32, ReadCount(t, r));
		});
		GeneratedBody body = fixture.Generate(StoreSequence.Apply(right));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Check(right, body).IsAccepted).IsTrue();
			await Refuse("read before the structure is cleared", early);
			await Refuse("the second field first", swapped);
			await Refuse("only one field is cleared", half);
			await Refuse("the values the other way round", other);
			await Refuse("not cleared at all", uncleared);
		}

		async Task Refuse(string mistake, LiftedMethod method)
		{
			await Assert.That(fixture.Check(method, body).IsAccepted).IsFalse().Because(mistake);
		}
	}

	private static void Clear(TermFactory terms, EffectRecorder recorder, Term x, Term y)
	{
		foreach (Term address in new[] { x, y })
		{
			recorder.Store(0, address, ((ManagedField)address.Tag!).Type, terms.Constant(0, 32));
		}
	}

	private Term ReadHealth(TermFactory terms, EffectRecorder recorder)
	{
		return recorder.Load(terms.FieldAddress(terms.Argument(0, Game.Unit), Game.FindField("Unit", "health")), Game.Int32);
	}

	private Term ReadCount(TermFactory terms, EffectRecorder recorder)
	{
		return recorder.Load(terms.FieldAddress(null, Game.FindField("Unit", "count")), Game.Int32);
	}

	/// <summary>
	/// A method with a point that belongs to the caller.
	/// </summary>
	private LiftedMethod Create(Action<TermFactory, EffectRecorder, Term, Term> store)
	{
		method ??= fixture.AddMethod("Run", null, PointReference);
		return EmissionFixture.Lift(method, (t, r) =>
		{
			Term point = t.Argument(1, PointReference);
			store(t, r, t.FieldAddress(point, Game.FindField("Point", "X")), t.FieldAddress(point, Game.FindField("Point", "Y")));
			return null;
		}, terms, new SampleTypeLayout(Game.Model));
	}
}
