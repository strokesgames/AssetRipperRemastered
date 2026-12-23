using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class TermRulesTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task EveryKindRebuildsToItself()
	{
		HashSet<Term> all = [];
		foreach (Term term in CreateAllKinds())
		{
			Collect(term, all);
		}

		using (Assert.Multiple())
		{
			await Assert.That(Enum.GetValues<TermKind>().Except(all.Select(t => t.Kind))).IsEmpty().Because("a new kind has to be added here");
			foreach (Term term in all)
			{
				await Assert.That(TermRules.Rebuild(factory, term, term.Arguments)).IsSameReferenceAs(term);
			}
		}
	}

	[Test]
	public async Task ReplacingTheObjectOfABooleanFieldKeepsASingleBit()
	{
		Term symbol = factory.Symbol(1, 0, 64, game.Unit);
		Term self = factory.Argument(0, game.Unit);
		ManagedField alive = game.FindField("Unit", "alive");
		Term load = factory.Load(factory.Memory(0, 0), factory.FieldAddress(symbol, alive), game.Boolean);
		Dictionary<Term, Term> replacements = [];
		replacements.Add(symbol, self);

		await Assert.That(factory.Substitute(load, replacements)).IsSameReferenceAs(factory.Load(factory.Memory(0, 0), factory.FieldAddress(self, alive), game.Boolean));
	}

	[Test]
	public async Task NullIsAnInstanceOfNothing()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.IsInstance(factory.Null(), game.Unit)).IsSameReferenceAs(factory.False);
			await Assert.That(factory.IsInstance(factory.Argument(0, game.Unit), game.Unit).IsConstant).IsFalse().Because("the reference can be null");
		}
	}

	private ImmutableArray<Term> CreateAllKinds()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Term n = factory.Unknown(8);
		Term condition = factory.Unknown(1);
		Term unit = factory.Argument(0, game.Unit);
		Term point = factory.Argument(1, game.Point);
		Term array = factory.Result(0, 0, game.Model.GetArrayType(game.Boolean));
		Term variable = factory.VariableAddress(0, game.Int32);
		Term memory = factory.MemoryUpdate(factory.Memory(0, 0), variable, game.Int32, x);
		Term element = factory.ElementAddress(array, x, game.Boolean);
		return
		[
			factory.Int32(7),
			factory.StringLiteral("text"),
			factory.TypeHandle(game.Unit),
			factory.TypeToken(game.Unit),
			factory.MethodHandle(game.FindMethod("Unit", "Tick")),
			factory.NeverReturned(game.FindMethod("Unit", "Tick")),
			factory.FieldHandle(game.FindField("Unit", "health")),
			factory.Undefined(32),
			factory.StackPointer(),
			factory.Runtime("table", 64),
			factory.Load(memory, element, game.Boolean),
			factory.Load(factory.MemoryUpdate(memory, factory.Result(0, 1, game.Model.GetByReferenceType(game.Int32)), game.Int32, y), variable, game.Int32),
			factory.Load(memory, factory.FieldAddress(unit, game.FindField("Unit", "health")), game.Int32),
			factory.Load(memory, factory.FieldAddress(null, game.FindField("Unit", "count")), game.Int32),
			factory.ArrayLength(array), factory.FitsArray(array, array), factory.IsBoxed(array, game.Int32), factory.BoxedValueAddress(array, game.Int32),
			factory.Aggregate(game.Point, [x, y]),
			factory.Member(point, 1, game.Int32),
			factory.Member(point, 0, game.Boolean),
			factory.Add(factory.Scale(x, 3), y),
			factory.Multiply(x, y),
			factory.Divide(true, x, y),
			factory.Divide(false, x, y),
			factory.Remainder(true, x, y),
			factory.Remainder(false, x, y),
			factory.And(x, factory.Constant(0xF0F0F0F0, 32)),
			factory.Or(x, factory.Int32(6)),
			factory.Xor(x, factory.Int32(6)),
			factory.ShiftLeft(x, n),
			factory.ShiftRight(x, n),
			factory.ShiftRightSigned(x, n),
			factory.ZeroExtend(n, 32),
			factory.SignExtend(n, 32),
			factory.Extract(x, 8, 8),
			factory.Concat(n, x),
			factory.Not(condition),
			factory.Equal(x, y),
			factory.Less(true, x, y),
			factory.Less(false, x, y),
			factory.IfThenElse(condition, x, y),
			factory.FloatOperation(TermKind.FloatAdd, x, y),
			factory.FloatOperation(TermKind.FloatSubtract, x, y),
			factory.FloatOperation(TermKind.FloatMultiply, x, y),
			factory.FloatOperation(TermKind.FloatDivide, x, y),
			factory.FloatOperation(TermKind.FloatRemainder, x, y),
			factory.FloatOperation(TermKind.FloatSquareRoot, x),
			factory.FloatRound(FloatRounding.Ceiling, x),
			factory.FloatFunction(NumberFunction.Sine, x),
			factory.FloatFunction(NumberFunction.Power, x, y),
			factory.FloatCompare(TermKind.FloatEqual, x, y),
			factory.FloatCompare(TermKind.FloatEqualOrUnordered, x, y),
			factory.FloatCompare(TermKind.FloatGreater, x, y),
			factory.FloatCompare(TermKind.FloatGreaterOrEqual, x, y),
			factory.FloatCompare(TermKind.FloatUnordered, x, y),
			factory.ConvertIntegerToFloat(false, factory.Unknown(64), 64),
			factory.ConvertFloatToSigned(x, 64),
			factory.ConvertFloat(x, 64),
			factory.IsInstance(unit, game.Unit),
		];
	}

	private static void Collect(Term term, HashSet<Term> all)
	{
		if (all.Add(term))
		{
			foreach (Term argument in term.Arguments)
			{
				Collect(argument, all);
			}
		}
	}
}
