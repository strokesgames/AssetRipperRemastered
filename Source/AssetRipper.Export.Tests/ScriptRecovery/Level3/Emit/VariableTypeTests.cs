using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// How variables get their types. The bits of a number do not say whether it is an integer, but the places where it goes do.
/// </summary>
internal class VariableTypeTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// <c>return new Spot { angle = flag ? 1f : -1f };</c>
	/// </summary>
	[Test]
	public async Task AVariableThatBecomesAPartOfAStructureHasTheTypeOfTheField()
	{
		ManagedType spot = Game.FindType("Spot");
		Term angle = terms.Symbol(3, 0, 32, null);
		Term zero = terms.Constant(0, 32);

		string source = Print(spot, Single(1), Single(-1), angle, terms.Aggregate(spot, [zero, zero, angle, terms.Null()]));

		await Assert.That(source).IsEqualTo("float angle = ((!P_0) ? (-1f) : 1f);\nreturn new Spot\n{\nangle = angle\n};");
	}

	[Test]
	public async Task AVariableThatIsNegatedForAFloatIsAFloat()
	{
		Term value = terms.Symbol(3, 0, 32, null);

		string source = Print(Game.Single, Single(2), Single(0.5f), value, Negate(value));

		await Assert.That(source).IsEqualTo("float num = ((!P_0) ? 0.5f : 2f);\nreturn -num;");
	}

	[Test]
	public async Task AVariableThatGetsANegatedFloatIsAFloat()
	{
		Term value = terms.Symbol(3, 0, 32, null);
		Term half = terms.FloatOperation(TermKind.FloatMultiply, terms.Argument(2, Game.Single), Single(0.5f));

		string source = Print(Game.Single, Negate(terms.Argument(2, Game.Single)), Negate(half), value, value);

		await Assert.That(source).IsEqualTo("if (P_0)\n{\nreturn -P_1;\n}\nreturn -(P_1 * 0.5f);");
	}

	[Test]
	public async Task ANegatedNumberThatIsUsedTwiceIsAFloat()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Single, Game.Single, Game.Single);

		string source = fixture.Print(method, (t, r) =>
		{
			Term opposite = Negate(t.FloatOperation(TermKind.FloatSubtract, t.Argument(1, Game.Single), t.Argument(2, Game.Single)), t);
			return t.FloatOperation(TermKind.FloatMultiply, t.FloatOperation(TermKind.FloatMultiply, opposite, t.Argument(1, Game.Single)), opposite);
		});

		await Assert.That(source).IsEqualTo("float num = -(P_0 - P_1);\nreturn num * (P_0 * num);");
	}

	/// <summary>
	/// The highest bit of an integer is no sign of a floating-point number.
	/// </summary>
	[Test]
	public async Task AnIntegerWithAnotherHighestBitIsStillAnInteger()
	{
		ManagedType int32 = Game.Int32;
		Term argument = terms.Argument(1, int32);

		using (Assert.Multiple())
		{
			await Assert.That(NumberTypes.IsFloat(Negate(argument), t => t.Type)).IsFalse();
			await Assert.That(NumberTypes.IsFloat(Negate(Negate(argument)), t => t.Type)).IsFalse();
			await Assert.That(NumberTypes.FindUnsigned(terms.Xor(argument, terms.Constant(0x40000000, 32)))).IsNull();
			await Assert.That(NumberTypes.IsFloat(Negate(terms.Argument(1, Game.Single)), t => t.Type)).IsTrue();
		}
	}

	/// <summary>
	/// A method that brings one of two values to the same place and returns something that is made of it.
	/// </summary>
	private string Print(ManagedType returnType, Term whenTrue, Term whenFalse, Term parameter, Term result)
	{
		ManagedMethod method = fixture.AddMethod("Run", returnType, Game.Boolean, Game.Single);
		return fixture.Print(new LiftedMethod(method, terms, [],
		[
			Block(0, BlockExit.Branch(terms.IsZero(terms.Argument(1, Game.Boolean)), new BlockEdge(2, []), new BlockEdge(1, []))),
			Block(1, BlockExit.Jump(new BlockEdge(3, [whenTrue]))),
			Block(2, BlockExit.Jump(new BlockEdge(3, [whenFalse]))),
			Block(3, BlockExit.Return(result), parameter),
		], new SampleTypeLayout(Game.Model)));
	}

	private static LiftedBlock Block(int index, BlockExit exit, params ImmutableArray<Term> parameters)
	{
		return new LiftedBlock(index, (ulong)index, parameters, [], [], [], exit);
	}

	private Term Single(float value)
	{
		return terms.Constant(BitConverter.SingleToUInt32Bits(value), 32);
	}

	private Term Negate(Term value)
	{
		return Negate(value, terms);
	}

	private static Term Negate(Term value, TermFactory terms)
	{
		return terms.Xor(value, terms.Constant(TermFactory.SignBit(value.Width), value.Width));
	}
}
