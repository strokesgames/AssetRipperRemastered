using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// How terms become expressions, seen in the source code that the decompiler prints.
/// </summary>
internal class ExpressionTests
{
	private readonly EmissionFixture fixture = new();
	private readonly ManagedType int16;
	private int count;

	private SampleGame Game => fixture.Game;

	public ExpressionTests()
	{
		int16 = Game.FindField("Unit", "level").Type;
	}

	[Test]
	public async Task SumsLookLikePeopleWriteThem()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PrintInt32((t, a, b) => t.Subtract(a, t.Constant(10, 32)))).IsEqualTo("P_0 - 10");
			await Assert.That(PrintInt32((t, a, b) => t.Subtract(a, b))).IsEqualTo("P_0 - P_1");
			await Assert.That(PrintInt32((t, a, b) => t.Subtract(b, a))).IsEqualTo("P_1 - P_0");
			await Assert.That(PrintInt32((t, a, b) => t.Subtract(t.Constant(1, 32), a))).IsEqualTo("1 - P_0");
			await Assert.That(PrintInt32((t, a, b) => t.Negate(a))).IsEqualTo("-P_0");
			await Assert.That(PrintInt32((t, a, b) => t.Complement(a))).IsEqualTo("~P_0");
			await Assert.That(PrintInt32((t, a, b) => t.Add(t.Scale(a, 3), b))).IsEqualTo("P_0 * 3 + P_1");
			await Assert.That(PrintInt32((t, a, b) => t.Add(a, t.SignedConstant(int.MinValue, 32)))).IsEqualTo("P_0 ^ -2147483648");
			await Assert.That(PrintInt32((t, a, b) => t.Multiply(a, b))).IsEqualTo("P_0 * P_1");
		}
	}

	[Test]
	public async Task BitOperationsAndShiftsKeepTheirMeaning()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PrintInt32((t, a, b) => t.And(a, t.Constant(0xF0, 32)))).IsEqualTo("P_0 & 0xF0");
			await Assert.That(PrintInt32((t, a, b) => t.Or(a, b))).IsEqualTo("P_0 | P_1");
			await Assert.That(PrintInt32((t, a, b) => t.ShiftRightSigned(a, t.Constant(3, 8)))).IsEqualTo("P_0 >> 3");
			await Assert.That(PrintInt32((t, a, b) => t.ShiftRight(a, t.Constant(3, 8)))).IsEqualTo("(int)((uint)P_0 >> 3)");
			await Assert.That(PrintInt32((t, a, b) => t.ShiftLeft(a, t.And(b, t.Constant(31, 32))))).IsEqualTo("P_0 << P_1");
			await Assert.That(PrintInt32((t, a, b) => t.And(a, t.Constant(0xFF, 32)))).IsEqualTo("(byte)P_0");
			await Assert.That(PrintInt32((t, a, b) => t.Divide(true, a, t.Constant(7, 32)))).IsEqualTo("P_0 / 7");
			await Assert.That(PrintInt32((t, a, b) => t.Remainder(false, a, t.Constant(7, 32)))).IsEqualTo("(int)((uint)P_0 % 7u)");
		}
	}

	[Test]
	public async Task ValuesAreWidenedAndCutWithCasts()
	{
		ManagedType int64 = Game.Int64;

		using (Assert.Multiple())
		{
			await Assert.That(Print(int64, [Game.Int32], t => t.SignExtend(t.Argument(1, Game.Int32), 64))).IsEqualTo("P_0");
			await Assert.That(Print(int64, [Game.Int32], t => t.ZeroExtend(t.Argument(1, Game.Int32), 64))).IsEqualTo("(uint)P_0");
			await Assert.That(Print(Game.Int32, [int64], t => t.Truncate(t.Argument(1, int64), 32))).IsEqualTo("(int)P_0");
			await Assert.That(Print(Game.Int32, [int64], t => t.Extract(t.Argument(1, int64), 32, 32))).IsEqualTo("(int)(P_0 >> 32)");
			await Assert.That(Print(Game.Byte, [Game.Int32], t => t.Truncate(t.Argument(1, Game.Int32), 8))).IsEqualTo("(byte)P_0");
			await Assert.That(Print(Game.Int32, [Game.Byte], t => t.ZeroExtend(t.Argument(1, Game.Byte), 32))).IsEqualTo("P_0");
			await Assert.That(Print(Game.Int32, [Game.Byte], t => t.SignExtend(t.Argument(1, Game.Byte), 32))).IsEqualTo("(sbyte)P_0");
			await Assert.That(Print(Game.Int32, [int16], t => t.SignExtend(t.Argument(1, int16), 32))).IsEqualTo("P_0");
			await Assert.That(Print(Game.Byte, [], t => t.Constant(255, 8))).IsEqualTo("255");
			await Assert.That(Print(int16, [], t => t.SignedConstant(-2, 16))).IsEqualTo("-2");
			await Assert.That(Print(int64, [], t => t.Constant(5, 64))).IsEqualTo("5L");
			await Assert.That(Print(int64, [], t => t.Constant(0x100000000, 64))).IsEqualTo("4294967296L");
		}
	}

	/// <summary>
	/// A comparison of narrow values compares all of the slot, so both sides need the right bits above the value.
	/// </summary>
	[Test]
	public async Task ComparisonsUseTheWholeValue()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PrintCondition((t, a, b) => t.Less(true, a, b))).IsEqualTo("P_0 < P_1");
			await Assert.That(PrintCondition((t, a, b) => t.Less(false, a, b))).IsEqualTo("(uint)P_0 < (uint)P_1");
			await Assert.That(PrintCondition((t, a, b) => t.Not(t.Less(true, a, b)))).IsEqualTo("P_0 >= P_1");
			await Assert.That(PrintCondition((t, a, b) => t.Equal(a, t.Constant(5, 32)))).IsEqualTo("P_0 == 5");
			await Assert.That(PrintCondition((t, a, b) => t.Not(t.Equal(a, b)))).IsEqualTo("P_0 != P_1");
			await Assert.That(PrintCondition((t, a, b) => t.Less(true, t.Constant(0, 32), a))).IsEqualTo("P_0 > 0");
			await Assert.That(PrintCondition((t, a, b) => t.Less(true, a, t.Constant(0, 32)))).IsEqualTo("P_0 < 0");
			await Assert.That(PrintCondition((t, a, b) => t.Equal(t.And(a, t.Constant(4, 32)), t.Constant(4, 32)))).IsEqualTo("(P_0 & 4) != 0");
			await Assert.That(PrintCondition((t, a, b) => t.And(t.Equal(a, t.Constant(1, 32)), t.Less(true, a, b)))).IsEqualTo("(P_0 == 1) & (P_0 < P_1)");
			await Assert.That(PrintCondition((t, a, b) => t.Less(true, t.Truncate(a, 8), t.Truncate(b, 8)))).IsEqualTo("(sbyte)P_0 < (sbyte)P_1");
			await Assert.That(PrintCondition((t, a, b) => t.Less(false, t.Truncate(a, 16), t.Truncate(b, 16)))).IsEqualTo("(ushort)P_0 < (ushort)P_1");
		}
	}

	[Test]
	public async Task BooleansAreConditions()
	{
		ManagedField alive = Game.FindField("Unit", "alive");

		using (Assert.Multiple())
		{
			await Assert.That(Print(Game.Boolean, [], t => t.Constant(1, 8))).IsEqualTo("true");
			await Assert.That(Print(Game.Boolean, [Game.Boolean], t => t.ZeroExtend(t.Not(t.Truncate(t.Argument(1, Game.Boolean), 1)), 8))).IsEqualTo("!P_0");
			await Assert.That(Print(Game.Int32, [Game.Boolean], t => t.ZeroExtend(t.Argument(1, Game.Boolean), 32))).IsEqualTo("P_0 ? 1 : 0");
			await Assert.That(Print(Game.Boolean, [Game.Unit], t => t.ZeroExtend(t.IsZero(t.Argument(1, Game.Unit)), 8))).IsEqualTo("P_0 == null");
			await Assert.That(Print(Game.Boolean, [Game.Unit], t => t.ZeroExtend(t.Not(t.IsZero(t.Argument(1, Game.Unit))), 8))).IsEqualTo("P_0 != null");
			await Assert.That(Print(Game.Boolean, [Game.Unit], t => t.ZeroExtend(t.Equal(t.Argument(0, Game.Unit), t.Argument(1, Game.Unit)), 8))).IsEqualTo("this == P_0");
			await Assert.That(fixture.FindReason(AddMethod(Game.Boolean, Game.Int32), (t, r) => t.Truncate(t.Argument(1, Game.Int32), 8))).IsEqualTo(StubReason.NotExpressible).Because("2 is not a Boolean");
			await Assert.That(fixture.FindReason(AddMethod(null), (t, r) => Store(r, t, alive, t.Constant(2, 8)))).IsEqualTo(StubReason.NotExpressible);
		}
	}

	/// <summary>
	/// IL2CPP gives the same bits to every constant that is not a number, and C# has only one of them. Other bits come from code such as
	/// a mask with all bits set, and <c>float.NaN</c> would be something else.
	/// </summary>
	[Test]
	public async Task OnlyOneConstantIsNotANumber()
	{
		ManagedType real = Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.Double);

		using (Assert.Multiple())
		{
			// The sample has no Single.NaN. All of these are constants for a compiler too.
			await Assert.That(PrintSingle((t, a, b) => t.Constant(0x7FC00000, 32))).IsEqualTo("0f / 0f");
			await Assert.That(Print(real, [], t => t.Constant(0x7FF8000000000000, 64))).IsEqualTo("0.0 / 0.0");
			await Assert.That(PrintSingle((t, a, b) => t.Constant(0xFF800000, 32))).IsEqualTo("-1f / 0f");
			await Assert.That(PrintSingle((t, a, b) => t.Constant(0x80000000, 32))).IsEqualTo("-0f");
			foreach (uint bits in new uint[] { 0xFFFFFFFF, 0x7FFFFFFF, 0xFFC00000, 0x7F800001 })
			{
				await Assert.That(fixture.FindReason(AddMethod(Game.Single), (t, r) => t.Constant(bits, 32))).IsEqualTo(StubReason.NotExpressible).Because($"{bits:x}");
			}
			foreach (ulong bits in new ulong[] { 0xFFFFFFFFFFFFFFFF, 0xFFF8000000000000, 0x7FF8000000000001 })
			{
				await Assert.That(fixture.FindReason(AddMethod(real), (t, r) => t.Constant(bits, 64))).IsEqualTo(StubReason.NotExpressible).Because($"{bits:x}");
			}
		}
	}

	[Test]
	public async Task RealNumbersKeepTheirBits()
	{
		ManagedType real = Game.Single;
		ManagedType unsigned = Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.UInt64);

		using (Assert.Multiple())
		{
			await Assert.That(PrintSingle((t, a, b) => t.Constant(0x3F000000, 32))).IsEqualTo("0.5f");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatAdd, a, t.Constant(0x3F800000, 32)))).IsEqualTo("P_0 + 1f");
			await Assert.That(PrintSingle((t, a, b) => t.FloatOperation(TermKind.FloatSubtract, b, a))).IsEqualTo("P_1 - P_0");
			await Assert.That(Print(real, [Game.Int32], t => t.ConvertIntegerToFloat(true, t.Argument(1, Game.Int32), 32))).IsEqualTo("P_0");
			await Assert.That(Print(Game.Int32, [real], t => t.ConvertFloatToSigned(t.Argument(1, real), 32))).IsEqualTo("(int)P_0");
			await Assert.That(Print(real, [unsigned], t => t.ConvertFloat(t.ConvertIntegerToFloat(false, t.Argument(1, unsigned), 64), 32))).IsEqualTo("(float)(double)P_0");
			await Assert.That(fixture.FindReason(AddMethod(real, unsigned), (t, r) => t.ConvertIntegerToFloat(false, t.Argument(1, unsigned), 32))).IsEqualTo(StubReason.NotExpressible).Because("IL rounds an unsigned 64-bit number twice");
			await Assert.That(Print(Game.Boolean, [real, real], t => t.ZeroExtend(t.FloatCompare(TermKind.FloatGreaterOrEqual, t.Argument(1, real), t.Argument(2, real)), 8))).IsEqualTo("P_0 >= P_1");
			await Assert.That(Print(Game.Boolean, [real, real], t => t.ZeroExtend(t.Not(t.FloatCompare(TermKind.FloatGreater, t.Argument(1, real), t.Argument(2, real))), 8))).IsEqualTo("!(P_0 > P_1)").Because("that is not the same for a value that is not a number");
			await Assert.That(fixture.FindReason(AddMethod(real, real), (t, r) => t.Xor(t.Argument(1, real), t.Constant(0x80000000, 32)))).IsEqualTo(StubReason.NotExpressible).Because("the decompiler would print another number for zero");
			await Assert.That(fixture.FindReason(AddMethod(Game.Int32, real), (t, r) => t.Argument(1, real))).IsEqualTo(StubReason.NotExpressible).Because("the bits of a number are not a conversion");
			await Assert.That(fixture.FindReason(AddMethod(real, Game.Int32), (t, r) => t.Argument(1, Game.Int32))).IsEqualTo(StubReason.NotExpressible);
		}
	}

	[Test]
	public async Task InstructionsThatCouldDoMoreAreNotUsed()
	{
		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(AddMethod(Game.Int32, Game.Int32, Game.Int32), (t, r) => t.ShiftLeft(t.Argument(1, Game.Int32), t.Argument(2, Game.Int32)))).IsEqualTo(StubReason.NotExpressible).Because("IL leaves a count of 32 open");
			await Assert.That(fixture.FindReason(AddMethod(Game.Int32, Game.Int32, Game.Int32), (t, r) => t.Divide(true, t.Argument(1, Game.Int32), t.Argument(2, Game.Int32)))).IsEqualTo(StubReason.NotExpressible).Because("the division would throw for zero");
			await Assert.That(fixture.FindReason(AddMethod(Game.Int32, Game.Int32), (t, r) => t.Divide(true, t.Argument(1, Game.Int32), t.SignedConstant(-1, 32)))).IsEqualTo(StubReason.NotExpressible).Because("the smallest number divided by -1 throws");
			await Assert.That(fixture.FindReason(AddMethod(Game.Int32, Game.Int32), (t, r) => t.Divide(false, t.Argument(1, Game.Int32), t.Constant(3, 32)))).IsNull();
		}
	}

	[Test]
	public async Task NumbersAreNotNativeIntegers()
	{
		ManagedType pointer = Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.IntPtr);

		using (Assert.Multiple())
		{
			await Assert.That(Print(pointer, [], t => t.Constant(5, 64))).IsEqualTo("(IntPtr)5");
			await Assert.That(Print(pointer, [pointer], t => t.Argument(1, pointer))).IsEqualTo("P_0");
			await Assert.That(fixture.FindReason(AddMethod(pointer, Game.Int64), (t, r) => t.Argument(1, Game.Int64))).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(fixture.FindReason(AddMethod(Game.Int64, pointer), (t, r) => t.Argument(1, pointer))).IsEqualTo(StubReason.NotExpressible);
		}
	}

	private static Term? Store(EffectRecorder recorder, TermFactory terms, ManagedField field, Term value)
	{
		recorder.Store(0, terms.FieldAddress(terms.Argument(0, field.Owner), field), field.Type, value);
		return null;
	}

	private string PrintInt32(Func<TermFactory, Term, Term, Term> compute)
	{
		return Print(Game.Int32, [Game.Int32, Game.Int32], t => compute(t, t.Argument(1, Game.Int32), t.Argument(2, Game.Int32)));
	}

	private string PrintSingle(Func<TermFactory, Term, Term, Term> compute)
	{
		return Print(Game.Single, [Game.Single, Game.Single], t => compute(t, t.Argument(1, Game.Single), t.Argument(2, Game.Single)));
	}

	private string PrintCondition(Func<TermFactory, Term, Term, Term> compute)
	{
		return Print(Game.Boolean, [Game.Int32, Game.Int32], t => t.ZeroExtend(compute(t, t.Argument(1, Game.Int32), t.Argument(2, Game.Int32)), 8));
	}

	/// <summary>
	/// The expression behind <c>return</c> in a method that returns a value.
	/// </summary>
	private string Print(ManagedType returnType, ManagedType[] parameters, Func<TermFactory, Term> compute)
	{
		string source = fixture.Print(AddMethod(returnType, parameters), (terms, recorder) => compute(terms));
		return source.StartsWith("return ", StringComparison.Ordinal) && source.EndsWith(';') ? source[7..^1] : source;
	}

	private ManagedMethod AddMethod(ManagedType? returnType, params ManagedType[] parameters)
	{
		return fixture.AddMethod($"Run{count++}", returnType, parameters);
	}
}
