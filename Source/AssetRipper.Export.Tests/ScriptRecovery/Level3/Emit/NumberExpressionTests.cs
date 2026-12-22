using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// How operations on floating-point numbers become expressions.
/// </summary>
internal class NumberExpressionTests
{
	private readonly EmissionFixture fixture = new();
	private int count;

	private SampleGame Game => fixture.Game;

	[Test]
	public async Task ANegationIsPrintedAsOne()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PrintSingle((t, a, b) => Negate(t, a))).IsEqualTo("-P_0");
			await Assert.That(PrintSingle((t, a, b) => Negate(t, t.FloatOperation(TermKind.FloatAdd, a, b)))).IsEqualTo("-(P_0 + P_1)");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatMultiply, Negate(t, a), b))).IsEqualTo("P_1 * -P_0");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatSubtract, a, Negate(t, b)))).IsEqualTo("P_0 - -P_1");
			await Assert.That(Print(fixture.Double, [fixture.Double], t => Negate(t, t.Argument(1, fixture.Double)))).IsEqualTo("-P_0");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatSubtract, Single(t, 0), a))).IsEqualTo("0f - P_0").Because("that gives another number for zero");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatSubtract, Single(t, -0f), a))).IsEqualTo("-0f - P_0");
		}
	}

	[Test]
	public async Task SumsWithNegativeConstantsAreSubtractions()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatAdd, a, Single(t, -1.5f)))).IsEqualTo("P_0 - 1.5f");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatAdd, Single(t, 1.5f), a))).IsEqualTo("P_0 + 1.5f");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatSubtract, Single(t, 1), a))).IsEqualTo("1f - P_0");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatAdd, a, a))).IsEqualTo("P_0 * 2f");
		}
	}

	[Test]
	public async Task FunctionsAreCallsOfTheMethodsOfUnity()
	{
		Game.AddNumberMethods();

		using (Assert.Multiple())
		{
			await Assert.That(PrintSingle((t, a, b) => t.FloatFunction(NumberFunction.Absolute, a))).IsEqualTo("Mathf.Abs(P_0)");
			await Assert.That(PrintSingle((t, a, b) => t.FloatFunction(NumberFunction.Ceiling, a))).IsEqualTo("Mathf.Ceil(P_0)");
			await Assert.That(PrintSingle((t, a, b) => t.FloatFunction(NumberFunction.Power, a, b))).IsEqualTo("Mathf.Pow(P_0, P_1)");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatMultiply, t.FloatFunction(NumberFunction.Sine, a), b))).IsEqualTo("P_1 * Mathf.Sin(P_0)");
			await Assert.That(Print(Game.Int32, [Game.Single], t => t.ConvertFloatToSigned(t.FloatFunction(NumberFunction.Floor, t.Argument(1, Game.Single)), 32))).IsEqualTo("(int)Mathf.Floor(P_0)");
		}
	}

	[Test]
	public async Task FunctionsWith64BitsAreCallsOfTheMethodsOfTheCoreLibrary()
	{
		Game.AddNumberMethods();
		ManagedType real = fixture.Double;
		ManagedMethod method = fixture.AddMethod("Compute", real, real);
		LiftedMethod lifted = EmissionFixture.Lift(method, (t, r) => t.FloatFunction(NumberFunction.Logarithm, t.Argument(1, real)));

		// The machine code shows whether the class is initialized at this place.
		await Assert.That(fixture.Print(method, (t, r) =>
		{
			r.InitializeClass(0, NumberType(NumberFunction.Logarithm));
			return t.FloatFunction(NumberFunction.Logarithm, t.Argument(1, real));
		})).IsEqualTo("return Math.Log(P_0);");
		await Assert.That(fixture.Generate(lifted).Body.Instructions).HasCount(3);
	}

	[Test]
	public async Task TheInitializedClassSaysWhichMethodTheSourceCalls()
	{
		Game.AddNumberMethods();
		ManagedType real = Game.Single;

		await Assert.That(fixture.Print(fixture.AddMethod("Compute", real, real), (t, r) =>
		{
			r.InitializeClass(0, NumberType(NumberFunction.SquareRoot));
			return t.FloatFunction(NumberFunction.SquareRoot, t.Argument(1, real));
		})).IsEqualTo("return (float)Math.Sqrt(P_0);");
	}

	[Test]
	public async Task AFunctionWithoutAMethodIsNotExpressible()
	{
		Game.AddNumberMethods();

		using (Assert.Multiple())
		{
			await Assert.That(FindReason((t, a) => t.FloatFunction(NumberFunction.Sine, a))).IsNull();
			await Assert.That(FindReason((t, a) => t.FloatFunction(NumberFunction.Tangent, a))).IsEqualTo(StubReason.NotExpressible).Because("the method was removed from the game");
			await Assert.That(FindReason((t, a) => t.FloatRound(FloatRounding.TowardsZero, a))).IsEqualTo(StubReason.NotExpressible);
		}
	}

	[Test]
	public async Task NumbersAreConvertedInOneStep()
	{
		CorLibTypes types = new(Game);

		using (Assert.Multiple())
		{
			await Assert.That(Print(types.UInt32, [Game.Single], t => t.Truncate(t.ConvertFloatToSigned(t.Argument(1, Game.Single), 64), 32))).IsEqualTo("(uint)P_0");
			await Assert.That(Print(Game.Byte, [Game.Single], t => t.Truncate(t.ConvertFloatToSigned(t.Argument(1, Game.Single), 32), 8))).IsEqualTo("(byte)P_0");
			await Assert.That(Print(types.Int16, [Game.Single], t => t.Truncate(t.ConvertFloatToSigned(t.Argument(1, Game.Single), 32), 16))).IsEqualTo("(short)P_0");
			await Assert.That(Print(Game.Single, [types.UInt32], t => t.ConvertIntegerToFloat(false, t.Argument(1, types.UInt32), 32))).IsEqualTo("P_0");
			await Assert.That(Print(Game.Single, [Game.Byte], t => t.ConvertIntegerToFloat(false, t.Argument(1, Game.Byte), 32))).IsEqualTo("(int)P_0");
		}
	}

	[Test]
	public async Task OnlyAValueThatIsNotANumberDiffersFromItself()
	{
		await Assert.That(Print(Game.Boolean, [Game.Single], t => t.ZeroExtend(t.FloatCompare(TermKind.FloatUnordered, t.Argument(1, Game.Single), t.Constant(0x3F800000, 32)), 8))).IsEqualTo("P_0 != P_0");
	}

	private ManagedType NumberType(NumberFunction function)
	{
		return Game.Model.NumberMethods.FindAll(function, 64)[0].Owner;
	}

	private StubReason? FindReason(Func<TermFactory, Term, Term> compute)
	{
		return fixture.FindReason(fixture.AddMethod($"Compute{count++}", Game.Single, Game.Single), (t, r) => compute(t, t.Argument(1, Game.Single)));
	}

	private string PrintSingle(Func<TermFactory, Term, Term, Term> compute)
	{
		return Print(Game.Single, [Game.Single, Game.Single], t => compute(t, t.Argument(1, Game.Single), t.Argument(2, Game.Single)));
	}

	private string Print(ManagedType returnType, ManagedType[] parameters, Func<TermFactory, Term> compute)
	{
		string source = fixture.Print(fixture.AddMethod($"Compute{count++}", returnType, parameters), (terms, recorder) => compute(terms));
		return source.StartsWith("return ", StringComparison.Ordinal) && source.EndsWith(';') ? source[7..^1] : source;
	}

	private static Term Negate(TermFactory terms, Term value)
	{
		return terms.Xor(value, terms.Constant(TermFactory.SignBit(value.Width), value.Width));
	}

	private static Term Single(TermFactory terms, float value)
	{
		return terms.Constant(BitConverter.SingleToUInt32Bits(value), 32);
	}

	private sealed class CorLibTypes(SampleGame game)
	{
		public ManagedType UInt32 => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.UInt32);
		public ManagedType Int16 => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Int16);
	}
}
