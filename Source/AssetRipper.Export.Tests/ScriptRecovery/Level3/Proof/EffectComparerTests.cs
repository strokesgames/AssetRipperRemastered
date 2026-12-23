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

	/// <summary>
	/// <c>int number = 1; unit.Read(ref number);</c>, where the compiler has checked the unit first. Without a handler, nobody sees a variable
	/// after an exception.
	/// </summary>
	[Test]
	public async Task AStoreToAVariableCanPassANullCheck()
	{
		Term variable = terms.VariableAddress(0, game.Int32);
		ManagedField health = game.FindField("Unit", "health");
		PathConditions isNull = new(terms);
		isNull.Add(terms.IsZero(First), true);

		using (Assert.Multiple())
		{
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => { Give(r, 1); Check(r, First); })).IsNull();
			await Assert.That(CompareBoth(r => { Check(r, First, Second); Give(r, 1); }, r => { Check(r, Second); Give(r, 1); Check(r, First); })).IsNull();
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => { Give(r, 1); Check(r, First); }, null, false)).IsNotNull().Because("a handler could read the variable");
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => { Give(r, 2); Check(r, First); })).IsNotNull().Because("the value is wrong");
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => Give(r, 1))).IsNotNull().Because("the check is missing");
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => Check(r, First))).IsNotNull().Because("the store is missing");
			await Assert.That(CompareBoth(r => { Check(r, First); Store(r, Second, 1); }, r => { Store(r, Second, 1); Check(r, First); })).IsNotNull().Because("others can see a field");
			await Assert.That(CompareBoth(r => { r.Allocate(0, game.Unit); Give(r, 1); }, r => { Give(r, 1); r.Allocate(0, game.Unit); })).IsNotNull().Because("only null checks are passed");
			await Assert.That(CompareBoth(r => { Fail(r); Give(r, 1); }, r => { Give(r, 1); Fail(r); })).IsNotNull();
			await Assert.That(CompareBoth(r => { Check(r, First); Copy(r); }, r => { Copy(r); Check(r, First); })).IsNotNull().Because("the value cannot be read before the check");
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => { Give(r, 2); Check(r, First); }, isNull)).IsNull().Because("the variable is gone");
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => { Give(r, 2); Store(r, Second, 1); Check(r, First); }, isNull)).IsNotNull().Because("the field is not");
			await Assert.That(CompareBoth(r => { Check(r, First); Give(r, 1); }, r => { Give(r, 2); Check(r, First); }, isNull, false)).IsNotNull().Because("a handler could read it");
			// The store of the machine code is in the next block.
			await Assert.That(IsUnfinished(r => Check(r, First), r => { Give(r, 1); Check(r, First); })).IsTrue();
			await Assert.That(IsUnfinished(r => Check(r, First), r => { Store(r, Second, 1); Check(r, First); })).IsFalse().Because("others can see a field");
			await Assert.That(IsUnfinished(r => { Check(r, First); Store(r, Second, 1); }, r => { Give(r, 1); Check(r, First); Store(r, Second, 1); })).IsFalse().Because("the store cannot come before another one");
		}

		bool IsUnfinished(Action<EffectRecorder> expected, Action<EffectRecorder> actual)
		{
			return EffectComparer.Compare(new PathConditions(terms), Record(expected).Effects, Record(actual).Effects, null, true) is { Difference: not null, IsUnfinished: true };
		}

		void Give(EffectRecorder recorder, int value)
		{
			recorder.Store(0, variable, game.Int32, terms.Constant((UInt128)value, 32));
		}

		void Copy(EffectRecorder recorder)
		{
			recorder.Store(0, variable, game.Int32, recorder.Load(terms.FieldAddress(First, health), game.Int32));
		}

		void Fail(EffectRecorder recorder)
		{
			recorder.ThrowIf(0, terms.Equal(terms.Argument(2, game.Int32), terms.Constant(3, 32)), RuntimeException.IndexOutOfRange);
		}

		string? CompareBoth(Action<EffectRecorder> expected, Action<EffectRecorder> actual, PathConditions? conditions = null, bool endsAtException = true)
		{
			return EffectComparer.Compare(conditions ?? new PathConditions(terms), Record(expected).Effects, Record(actual).Effects, null, endsAtException).Difference;
		}

		EffectRecorder Record(Action<EffectRecorder> record)
		{
			EffectRecorder recorder = new(terms, 0, [], []);
			record(recorder);
			return recorder;
		}
	}

	/// <summary>
	/// If the first unit is null, its check is the end. Everything before it still counts, and so does which check it is.
	/// </summary>
	[Test]
	public async Task NothingHappensBehindACheckThatAlwaysFails()
	{
		PathConditions isNull = new(terms);
		isNull.Add(terms.IsZero(First), true);
		Term tested = terms.IfThenElse(terms.IsInstance(First, game.Unit), First, terms.Null());
		EffectRecorder expected = Record(r =>
		{
			Check(r, First);
			Store(r, Second, 1);
		});

		using (Assert.Multiple())
		{
			await Assert.That(CompareWith(isNull, r => { Check(r, First); Store(r, Second, 2); })).IsEqualTo((true, true));
			await Assert.That(CompareWith(isNull, r => Check(r, First))).IsEqualTo((true, true));
			await Assert.That(CompareWith(new PathConditions(terms), r => { Check(r, First); Store(r, Second, 2); })).IsEqualTo((false, false)).Because("it need not be null");
			await Assert.That(CompareWith(isNull, r => { Store(r, Second, 1); Check(r, First); })).IsEqualTo((false, false)).Because("the store comes first");
			await Assert.That(CompareWith(isNull, r => { Check(r, Second); Store(r, Second, 1); })).IsEqualTo((false, false)).Because("the other one need not be null");
			await Assert.That(CompareWith(isNull, r => Store(r, Second, 1))).IsEqualTo((false, false)).Because("nothing throws");
			await Assert.That(CompareWith(isNull, r => r.ThrowIf(0, terms.IsZero(First), RuntimeException.IndexOutOfRange))).IsEqualTo((false, false)).Because("it is another exception");
			await Assert.That(CompareWith(isNull, r => { r.CheckNotNull(0, terms.Null()); Store(r, Second, 2); })).IsEqualTo((true, true)).Because("the compiler has put the null there");
			await Assert.That(CompareWith(isNull, r => { r.CheckNotNull(0, tested); Store(r, Second, 2); })).IsEqualTo((true, true)).Because("a test of the type leaves null");
			await Assert.That(CompareWith(new PathConditions(terms), r => { r.CheckNotNull(0, terms.Null()); Store(r, Second, 1); })).IsEqualTo((false, false)).Because("only one side always throws");
			await Assert.That(CompareWith(isNull, r => { Check(r, First); Store(r, Second, 2); }, false)).IsEqualTo((false, false)).Because("a handler can go on");
		}

		(bool IsSame, bool HasThrown) CompareWith(PathConditions conditions, Action<EffectRecorder> actual, bool endsAtException = true)
		{
			EffectComparison comparison = EffectComparer.Compare(conditions, expected.Effects, Record(actual).Effects, null, endsAtException);
			return (comparison.Difference is null, comparison.HasThrown);
		}

		EffectRecorder Record(Action<EffectRecorder> record)
		{
			EffectRecorder recorder = new(terms, 0, [], []);
			record(recorder);
			return recorder;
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
