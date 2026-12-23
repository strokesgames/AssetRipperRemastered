using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

internal class EffectComparerTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private Term First => terms.Argument(0, game.Unit);

	private Term Second => terms.Argument(1, game.Unit);

	[Test]
	public async Task TheSameEffectsHaveNoDifference()
	{
		await Assert.That(Compare(Describe, Describe)).IsNull();

		void Describe(EffectRecorder recorder)
		{
			recorder.CheckNotNull(0, First);
			Store(recorder, First, 1);
			recorder.Allocate(0, game.Unit);
			recorder.InitializeClass(0, game.Registry);
			recorder.MemoryBarrier(0);
		}
	}

	[Test]
	public async Task TheOrderOfStoresCounts()
	{
		string? difference = Compare(
			r =>
			{
				Store(r, First, 1);
				Store(r, Second, 2);
			},
			r =>
			{
				Store(r, Second, 2);
				Store(r, First, 1);
			});

		await Assert.That(difference).StartsWith("effect 0 is Store");
	}

	[Test]
	public async Task TheOrderOfArgumentsCounts()
	{
		ManagedMethod attack = game.FindMethod("Unit", "Attack");

		string? difference = Compare(r => r.Call(0, attack, [First, Second]), r => r.Call(0, attack, [Second, First]));

		await Assert.That(difference).StartsWith("effect 0 is Call");
	}

	[Test]
	public async Task NullChecksInARowAreASet()
	{
		string? swapped = Compare(r => Check(r, First, Second), r => Check(r, Second, First));
		string? missing = Compare(r => Check(r, First, Second), r => Check(r, First));
		string? separated = Compare(
			r =>
			{
				Check(r, First);
				Store(r, First, 1);
				Check(r, Second);
			},
			r =>
			{
				Check(r, First, Second);
				Store(r, First, 1);
			});

		using (Assert.Multiple())
		{
			await Assert.That(swapped).IsNull();
			await Assert.That(missing).IsEqualTo("null checks before effect 1 of the IL differ");
			await Assert.That(separated).IsNotNull().Because("the store would not happen if the second one is null");
		}
	}

	[Test]
	public async Task AMissingOrAdditionalEffectIsNamed()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Compare(r => Store(r, First, 1), _ => { })).EndsWith("is missing");
			await Assert.That(Compare(_ => { }, r => Store(r, First, 1))).EndsWith("is not in the machine code");
		}
	}

	[Test]
	public async Task WhatCannotHappenOnThePathDoesNotCount()
	{
		PathConditions conditions = new(terms);
		Term index = terms.Argument(2, game.Int32);
		conditions.Add(terms.IsZero(First), false);
		conditions.Add(terms.IsZero(index), false);
		string? difference = Compare(
			r =>
			{
				r.CheckNotNull(0, First);
				r.ThrowIf(0, terms.IsZero(index), RuntimeException.DivideByZero);
			},
			_ => { }, conditions);

		using (Assert.Multiple())
		{
			await Assert.That(difference).IsNull();
			await Assert.That(Compare(r => r.CheckNotNull(0, Second), _ => { }, conditions)).IsNotNull();
			await Assert.That(Compare(r => r.CheckNotNull(0, terms.StringLiteral("a")), _ => { })).IsNull().Because("a string literal is never null");
		}
	}

	/// <summary>
	/// On one way the index is 1, and the array has more than 5 elements. Only the path knows the first part.
	/// </summary>
	[Test]
	public async Task AnEarlierCheckCanDecideALaterOneOnAPath()
	{
		Term array = terms.Argument(2, game.Model.GetArrayType(game.Int32));
		Term flag = terms.IsZero(terms.Argument(3, game.Int32));
		Term index = terms.IfThenElse(flag, terms.Constant(1, 32), terms.Argument(4, game.Int32));
		PathConditions isOne = new(terms);
		isOne.Add(flag, true);
		PathConditions isOther = new(terms);
		isOther.Add(flag, false);
		void Expected(EffectRecorder r)
		{
			r.CheckIndex(0, array, terms.Constant(5, 32));
			r.CheckIndex(0, array, index);
		}

		using (Assert.Multiple())
		{
			await Assert.That(Compare(Expected, r => r.CheckIndex(0, array, terms.Constant(5, 32)), isOne)).IsNull();
			await Assert.That(Compare(Expected, r => r.CheckIndex(0, array, terms.Constant(5, 32)), isOther)).IsNotNull();
			await Assert.That(Compare(Expected, r => r.CheckIndex(0, array, terms.Constant(1, 32)), isOne)).IsNotNull().Because("the array can have 3 elements");
		}
	}

	/// <summary>
	/// <c>first.Tick(); (flag ? second : first).Tick();</c> checks the first object once if the flag is not set.
	/// </summary>
	[Test]
	public async Task AnObjectIsCheckedOnlyOnceOnAPath()
	{
		Term flag = terms.IsZero(terms.Argument(3, game.Int32));
		Term chosen = terms.IfThenElse(flag, Second, First);
		PathConditions isSet = new(terms);
		isSet.Add(flag, true);
		PathConditions isNotSet = new(terms);
		isNotSet.Add(flag, false);
		void Expected(EffectRecorder r)
		{
			Check(r, First);
			Store(r, First, 1);
			Check(r, chosen);
			Store(r, Second, 2);
		}
		void Once(EffectRecorder r)
		{
			Check(r, First);
			Store(r, First, 1);
			Store(r, Second, 2);
		}

		using (Assert.Multiple())
		{
			await Assert.That(Compare(Expected, Once, isNotSet)).IsNull();
			await Assert.That(Compare(Expected, Once, isSet)).IsNotNull().Because("nobody has checked the second object");
			await Assert.That(Compare(Expected, Once)).IsNotNull().Because("the flag is not known");
			await Assert.That(Compare(Once, r => { Store(r, First, 1); Check(r, First); Store(r, Second, 2); })).IsNotNull().Because("the first check comes too late");
			await Assert.That(FindDifference([First])).IsNull();
			await Assert.That(FindDifference([Second])).IsNotNull().Because("the other object is not null");
			await Assert.That(FindDifference(null)).IsNotNull();
		}

		// The entry of a block can say that the object is not null, which the recorder of the machine code does not see behind the choice.
		string? FindDifference(Term[]? nonNull)
		{
			EffectRecorder expected = new(terms, 0, [], []);
			Check(expected, chosen);
			return EffectComparer.Compare(isNotSet, expected.Effects, [], nonNull).Difference;
		}
	}

	/// <summary>
	/// After <c>(x as Unit).health</c>, the object itself and the result of the test are the same.
	/// </summary>
	[Test]
	public async Task ATypeTestThatDidNotFailGivesTheObject()
	{
		ManagedMethod attack = game.FindMethod("Unit", "Attack");
		Term value = terms.Argument(2, game.Model.ObjectType);
		Term tested = terms.IfThenElse(terms.IsInstance(value, game.Unit), value, terms.Null());

		using (Assert.Multiple())
		{
			await Assert.That(Compare(r => { r.CheckNotNull(0, tested); r.Call(0, attack, [value, First]); }, r => { r.CheckNotNull(0, tested); r.Call(0, attack, [tested, First]); })).IsNull();
			await Assert.That(Compare(r => r.Call(0, attack, [First, value]), r => r.Call(0, attack, [First, tested]))).IsNotNull().Because("nothing has tested it");
			await Assert.That(Compare(r => { r.Call(0, attack, [First, value]); r.CheckNotNull(0, tested); }, r => { r.Call(0, attack, [First, tested]); r.CheckNotNull(0, tested); })).IsNotNull().Because("the test comes later");
		}
	}

	private string? Compare(Action<EffectRecorder> expected, Action<EffectRecorder> actual, PathConditions? conditions = null)
	{
		EffectRecorder a = new(terms, 0, [], []);
		EffectRecorder b = new(terms, 0, [], []);
		expected(a);
		actual(b);
		return EffectComparer.FindDifference(conditions ?? new PathConditions(terms), a.Effects, b.Effects);
	}

	private void Store(EffectRecorder recorder, Term unit, int value)
	{
		recorder.Store(0, terms.FieldAddress(unit, game.FindField("Unit", "health")), game.Int32, terms.Constant((UInt128)value, 32));
	}

	private static void Check(EffectRecorder recorder, params Term[] references)
	{
		foreach (Term reference in references)
		{
			recorder.CheckNotNull(0, reference);
		}
	}
}
