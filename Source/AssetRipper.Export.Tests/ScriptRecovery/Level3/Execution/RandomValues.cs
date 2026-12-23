namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Random numbers and strings. They are small, special or near a constant of the method most of the time, so that comparisons are true
/// now and then.
/// </summary>
/// <param name="random">Decides about all values.</param>
/// <param name="hints">The constants of the method.</param>
internal sealed class RandomValues(Random random, ValueHints hints)
{
	private static readonly long[] Numbers = [0, 1, -1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 31, 32, 33, 60, 63, 64, 65, 97, 100, 122, 127, 128, 200, 255, 256, -2, -3, -5, -7, -128, 32767, -32768, 65535, 65536, int.MaxValue, int.MinValue, uint.MaxValue, long.MaxValue, long.MinValue];
	private static readonly double[] Reals = [0, -0.0, 1, -1, 0.5, 2, 3, 4, 1.5, -2.5, 0.1, 100, 180, 360, -200, 1e-7, 1e10, 3e38, 1e-40, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
	private static readonly string[] Texts = ["", "a", "b", "red", "green", "blue", "alpha", "theta", "zeta", "door", "find", "42", "-7", "text", "abc def"];

	/// <summary>
	/// A string, or null now and then.
	/// </summary>
	public string? CreateText()
	{
		int choice = random.Next(8);
		if (choice == 0)
		{
			return null;
		}
		return choice < 4 && hints.Texts.Count > 0 ? hints.Texts[random.Next(hints.Texts.Count)] : Texts[random.Next(Texts.Length)];
	}

	/// <summary>
	/// A number, character or truth value.
	/// </summary>
	public object CreatePrimitive(Type type)
	{
		if (type == typeof(bool))
		{
			return random.Next(2) == 0;
		}
		if (type == typeof(float))
		{
			return (float)CreateReal();
		}
		if (type == typeof(double))
		{
			return CreateReal();
		}
		long number = CreateInteger();
		return unchecked(Type.GetTypeCode(type) switch
		{
			TypeCode.Byte => (object)(byte)number,
			TypeCode.SByte => (sbyte)number,
			TypeCode.Int16 => (short)number,
			TypeCode.UInt16 => (ushort)number,
			TypeCode.Char => (char)(number & 0x7F),
			TypeCode.Int32 => (int)number,
			TypeCode.UInt32 => (uint)number,
			TypeCode.Int64 => number,
			_ => (ulong)number,
		});
	}

	private long CreateInteger()
	{
		return random.Next(7) switch
		{
			0 => random.NextInt64(long.MinValue, long.MaxValue),
			1 or 2 => random.Next(-4, 14),
			3 or 4 when hints.Integers.Count > 0 => unchecked(hints.Integers[random.Next(hints.Integers.Count)] + random.Next(-1, 2)),
			5 when hints.Integers.Count > 0 => unchecked(hints.Integers[random.Next(hints.Integers.Count)] * random.Next(-3, 20)),
			_ => Numbers[random.Next(Numbers.Length)],
		};
	}

	private double CreateReal()
	{
		return random.Next(4) switch
		{
			0 => Reals[random.Next(Reals.Length)],
			1 when hints.Reals.Count > 0 => hints.Reals[random.Next(hints.Reals.Count)],
			2 => random.Next(-4, 14),
			_ => random.Next(-4000, 4000) / 16.0,
		};
	}
}
