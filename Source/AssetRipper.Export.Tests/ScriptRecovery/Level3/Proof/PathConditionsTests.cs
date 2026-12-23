using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

internal class PathConditionsTests
{
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly SampleGame game = new();

	[Test]
	public async Task AKnownConditionIsConstant()
	{
		Term x = terms.Unknown(32);
		Term y = terms.Unknown(32, 1);
		Term isLess = terms.Less(true, x, y);
		PathConditions conditions = new(terms);
		conditions.Add(terms.Not(isLess), true);

		using (Assert.Multiple())
		{
			await Assert.That(conditions.Apply(isLess)).IsSameReferenceAs(terms.False);
			await Assert.That(conditions.Apply(terms.IfThenElse(isLess, x, y))).IsSameReferenceAs(y);
			await Assert.That(conditions.Apply(terms.Less(true, y, x))).IsNotSameReferenceAs(terms.True).Because("both can be the same");
		}
	}

	[Test]
	public async Task AValueThatEqualsAConstantIsThatConstant()
	{
		Term x = terms.Unknown(32);
		PathConditions conditions = new(terms);
		conditions.Add(terms.Equal(x, terms.Int32(5)), true);

		using (Assert.Multiple())
		{
			await Assert.That(conditions.Apply(terms.Add(x, terms.Int32(1)))).IsSameReferenceAs(terms.Int32(6));
			await Assert.That(conditions.Apply(terms.Less(true, x, terms.Int32(3)))).IsSameReferenceAs(terms.False);
		}
	}

	/// <summary>
	/// Machine code reads the length of an array once and keeps it in a register.
	/// </summary>
	[Test]
	public async Task AVariableWithTheLengthOfAnArrayIsThatLength()
	{
		ManagedType numbers = game.Model.GetArrayType(game.Int32);
		Term array = terms.Symbol(1, 0, 64, numbers);
		Term count = terms.Symbol(1, 1, 32, game.Int32);
		Term length = terms.ZeroExtend(terms.ArrayLength(array), 32);
		Term index = terms.Argument(0, game.Int32);
		PathConditions conditions = new(terms);
		conditions.Add(terms.Equal(count, length), true);
		PathConditions others = new(terms);
		others.Add(terms.Equal(count, length), false);

		using (Assert.Multiple())
		{
			await Assert.That(conditions.Apply(terms.Not(terms.Less(false, index, count)))).IsSameReferenceAs(terms.IsOutOfRange(array, index));
			await Assert.That(others.Apply(count)).IsSameReferenceAs(count);
		}
	}

	/// <summary>
	/// Machine code reads a field once and keeps the object in a register. That says nothing about the field later on.
	/// </summary>
	[Test]
	public async Task AVariableWithTheObjectOfAFieldIsThatObject()
	{
		ManagedField target = game.FindField("Unit", "target");
		ManagedField health = game.FindField("Unit", "health");
		Term self = terms.Argument(0, game.Unit);
		Term memory = terms.Memory(1, 0);
		Term variable = terms.Symbol(1, 0, 64, game.Unit);
		Term load = terms.Load(memory, terms.FieldAddress(self, target), game.Unit);
		Term later = terms.Load(terms.Memory(1, 1), terms.FieldAddress(self, target), game.Unit);
		Term ofVariable = terms.Load(memory, terms.FieldAddress(terms.Symbol(1, 1, 64, game.Unit), target), game.Unit);

		using (Assert.Multiple())
		{
			await Assert.That(Learn(load, true).Apply(GetHealth(variable))).IsSameReferenceAs(GetHealth(load));
			await Assert.That(Learn(load, true).Apply(variable)).IsNotSameReferenceAs(later).Because("something can have stored to the field in between");
			await Assert.That(Learn(load, true).Apply(later)).IsSameReferenceAs(later);
			await Assert.That(Learn(load, false).Apply(variable)).IsSameReferenceAs(variable).Because("it is another object");
			await Assert.That(Learn(ofVariable, true).Apply(variable)).IsSameReferenceAs(variable).Because("replacing could go in circles");
		}

		PathConditions Learn(Term value, bool areEqual)
		{
			PathConditions conditions = new(terms);
			conditions.Add(terms.Equal(variable, value), areEqual);
			return conditions;
		}

		Term GetHealth(Term unit)
		{
			return terms.Load(memory, terms.FieldAddress(unit, health), game.Int32);
		}
	}

	/// <summary>
	/// Two variables that are the lengths of arrays which are found with the other variable. Replacing one by the other would never end.
	/// </summary>
	[Test]
	public async Task LengthsThatDependOnEachOtherAreNotReplacedForever()
	{
		ManagedType numbers = game.Model.GetArrayType(game.Int32);
		Term arrays = terms.Argument(0, game.Model.GetArrayType(numbers));
		Term a = terms.Symbol(1, 0, 32, game.Int32);
		Term b = terms.Symbol(1, 1, 32, game.Int32);
		PathConditions conditions = new(terms);
		conditions.Add(terms.Equal(a, GetLength(b)), true);
		conditions.Add(terms.Equal(b, GetLength(a)), true);
		PathConditions own = new(terms);
		own.Add(terms.Equal(a, GetLength(a)), true);

		using (Assert.Multiple())
		{
			await Assert.That(conditions.Apply(a)).IsSameReferenceAs(GetLength(b));
			await Assert.That(conditions.Apply(b)).IsSameReferenceAs(b);
			await Assert.That(own.Apply(a)).IsSameReferenceAs(a);
		}

		Term GetLength(Term index)
		{
			return terms.ZeroExtend(terms.ArrayLength(terms.Load(terms.Memory(1, 0), terms.ElementAddress(arrays, index, numbers), numbers)), 32);
		}
	}

	/// <summary>
	/// The order in which a path learns things makes no difference.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AConstantIsPutIntoTheComparisonsBeforeIt(bool areEqual)
	{
		Term x = terms.Unknown(64);
		Term y = terms.Unknown(64, 1);
		Term z = terms.Unknown(64, 2);
		PathConditions conditions = new(terms);
		conditions.Add(terms.Equal(x, y), areEqual);
		PathConditions before = conditions.Clone();
		conditions.Add(terms.IsZero(x), true);
		PathConditions other = before.Clone();
		other.Add(terms.IsZero(x), false);

		using (Assert.Multiple())
		{
			await Assert.That(conditions.Apply(terms.IsZero(y))).IsSameReferenceAs(areEqual ? terms.True : terms.False);
			await Assert.That(conditions.Apply(terms.IsZero(z)).IsConstant).IsFalse();
			await Assert.That(before.Apply(terms.IsZero(y)).IsConstant).IsFalse().Because("nothing is known about x");
			await Assert.That(other.Apply(terms.IsZero(y))).IsNotSameReferenceAs(terms.True).Because("x is not zero, and y can be anything else");
		}
	}

	/// <summary>
	/// A switch asks for 0, 1 and 2 one by one, and machine code asks once whether a number is less than 3.
	/// </summary>
	[Test]
	public async Task ANumberThatIsNoneOfTheSmallestOnesIsLarger()
	{
		Term x = terms.Unknown(32);
		PathConditions conditions = new(terms);
		conditions.Add(terms.IsZero(x), false);
		conditions.Add(terms.Equal(x, terms.Int32(2)), false);
		Term before = conditions.Apply(terms.Less(false, x, terms.Int32(2)));
		PathConditions copy = conditions.Clone();
		conditions.Add(terms.Equal(x, terms.Int32(1)), false);

		using (Assert.Multiple())
		{
			await Assert.That(before.IsConstant).IsFalse().Because("it can still be 1");
			await Assert.That(conditions.Apply(terms.Less(false, x, terms.Int32(1)))).IsSameReferenceAs(terms.False);
			await Assert.That(conditions.Apply(terms.Less(false, x, terms.Int32(2)))).IsSameReferenceAs(terms.False);
			await Assert.That(conditions.Apply(terms.Less(false, x, terms.Int32(3)))).IsSameReferenceAs(terms.False);
			await Assert.That(conditions.Apply(terms.Less(false, terms.Int32(2), x))).IsSameReferenceAs(terms.True);
			await Assert.That(conditions.Apply(terms.Less(false, x, terms.Int32(4))).IsConstant).IsFalse().Because("it can be 3");
			await Assert.That(conditions.Apply(terms.Less(false, terms.Int32(3), x)).IsConstant).IsFalse().Because("it can be 3 or 4");
			await Assert.That(conditions.Apply(terms.Less(true, x, terms.Int32(3))).IsConstant).IsFalse().Because("it can be negative");
			await Assert.That(conditions.Apply(terms.Less(false, terms.Unknown(32, 1), terms.Int32(2))).IsConstant).IsFalse().Because("that is another number");
			await Assert.That(copy.Apply(terms.Less(false, x, terms.Int32(2))).IsConstant).IsFalse().Because("the copy has not learned it");
		}
	}

	[Test]
	public async Task PartsOfAConjunctionAreKnownToo()
	{
		Term a = terms.Less(true, terms.Unknown(32), terms.Unknown(32, 1));
		Term b = terms.Less(false, terms.Unknown(32, 2), terms.Unknown(32, 3));
		PathConditions both = new(terms);
		both.Add(terms.And(a, b), true);
		PathConditions neither = new(terms);
		neither.Add(terms.Or(a, b), false);
		PathConditions notBoth = new(terms);
		notBoth.Add(terms.And(a, b), false);

		using (Assert.Multiple())
		{
			await Assert.That(both.Apply(a)).IsSameReferenceAs(terms.True);
			await Assert.That(both.Apply(b)).IsSameReferenceAs(terms.True);
			await Assert.That(neither.Apply(a)).IsSameReferenceAs(terms.False);
			await Assert.That(neither.Apply(b)).IsSameReferenceAs(terms.False);
			await Assert.That(notBoth.Apply(a)).IsSameReferenceAs(a);
			await Assert.That(notBoth.Apply(terms.And(a, b))).IsSameReferenceAs(terms.False);
		}
	}

	[Test]
	public async Task AComparisonWithNullTellsWhatIsNotNull()
	{
		SampleGame game = new();
		Term unit = terms.Argument(0, game.Unit);
		PathConditions conditions = new(terms);

		using (Assert.Multiple())
		{
			await Assert.That(conditions.IsNotNull(unit)).IsFalse();
			await Assert.That(conditions.IsNotNull(terms.StringLiteral("a"))).IsTrue();
			conditions.Add(terms.IsZero(unit), false);
			await Assert.That(conditions.IsNotNull(unit)).IsTrue();
			await Assert.That(conditions.IsNotNull(terms.Argument(1, game.Unit))).IsFalse();
		}
	}

	/// <summary>
	/// On a path where <c>x is int</c> holds, <c>(int)x</c> cannot fail.
	/// </summary>
	[Test]
	public async Task AnInstanceOfAValueTypeCanBeUnboxed()
	{
		SampleGame game = new();
		Term value = terms.Argument(0, game.Model.ObjectType);
		Term isInstance = terms.IsInstance(value, game.Int32);
		Term isBoxed = terms.IsBoxed(value, game.Int32);
		PathConditions isNumber = new(terms);
		isNumber.Add(isInstance, true);
		PathConditions isNone = new(terms);
		isNone.Add(isInstance, false);
		PathConditions hasUnderlying = new(terms);
		hasUnderlying.Add(isBoxed, true);

		using (Assert.Multiple())
		{
			await Assert.That(isNumber.Apply(isBoxed)).IsSameReferenceAs(terms.True);
			await Assert.That(isNumber.IsNotNull(value)).IsTrue();
			await Assert.That(isNumber.Apply(terms.IsBoxed(value, game.Boolean))).IsNotSameReferenceAs(terms.True).Because("it is another type");
			await Assert.That(isNone.Apply(isBoxed).IsConstant).IsFalse().Because("it can be an enum");
			await Assert.That(hasUnderlying.Apply(isInstance).IsConstant).IsFalse().Because("it can be an enum");
		}
	}

	[Test]
	public async Task EveryCombinationOfBranchesIsVisitedOnce()
	{
		Term a = terms.Unknown(1);
		Term b = terms.Unknown(1, 1);
		IlPaths paths = new(terms, []);
		List<string> visited = [];
		while (paths.MoveNext())
		{
			bool isA = paths.Decide(a);
			bool isB = isA && paths.Decide(b);
			// The same condition again is no new branch.
			visited.Add($"{isA} {isB} {paths.Decide(terms.Not(a))}");
		}

		await Assert.That(visited).IsEquivalentTo(["True True False", "True False False", "False False True"]);
	}

	[Test]
	public async Task TooManyPathsAreAStub()
	{
		IlPaths paths = new(terms, []);

		StubException? exception = await Assert.That(() =>
		{
			while (paths.MoveNext())
			{
				for (int i = 0; i < 12; i++)
				{
					paths.Decide(terms.Unknown(1, i));
				}
			}
		}).Throws<StubException>();
		StubException? endless = await Assert.That(() =>
		{
			IlPaths loop = new(terms, []);
			loop.MoveNext();
			for (int i = 0; i < 1000; i++)
			{
				loop.Decide(terms.Unknown(1, i));
			}
		}).Throws<StubException>();

		using (Assert.Multiple())
		{
			await Assert.That(exception!.Reason).IsEqualTo(StubReason.WorkLimit);
			await Assert.That(endless!.Reason).IsEqualTo(StubReason.WorkLimit);
		}
	}
}
