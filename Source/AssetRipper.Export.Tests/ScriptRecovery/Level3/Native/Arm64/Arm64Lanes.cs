using System.Numerics;
using static AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64.Arm64Processor;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The part of <see cref="Arm64Processor"/> for the lanes of vector registers.
/// </summary>
internal sealed class Arm64Lanes(Arm64Processor processor)
{
	private readonly UInt128[] v = processor.V;

	/// <summary>
	/// Executes an instruction, or returns false if this class does not know it.
	/// </summary>
	public bool Execute(uint word)
	{
		int d = Bits(word, 4, 0);
		int n = Bits(word, 9, 5);
		int m = Bits(word, 20, 16);
		bool isScalar = Bit(word, 28);
		int width = Bit(word, 30) ? 128 : 64;
		bool u = Bit(word, 29);
		int size = Bits(word, 23, 22);
		if (Bit(word, 24))
		{
			if (Bit(word, 10))
			{
				return Bits(word, 22, 19) != 0 ? Shift(word, d, n, u, isScalar, width) : !isScalar && Fill(word, d, width);
			}
			return Scale(word, d, n, u, size, isScalar, width);
		}
		if (!Bit(word, 21))
		{
			return !Bit(word, 15) && (Bit(word, 10) ? Copy(word, d, n, m, u, isScalar, width) : !isScalar && (u ? Join(word, d, n, m, width) : Permute(word, d, n, m, size, width)));
		}
		if (Bit(word, 10))
		{
			return Combine(d, n, m, Bits(word, 15, 11), u, size, isScalar, width);
		}
		if (Bits(word, 11, 10) == 0)
		{
			return Bits(word, 15, 12) == 12 && Widen(d, n, m, u, 8 << size, width);
		}
		int kind = Bits(word, 16, 12);
		return Bits(word, 21, 17) == 0b10000 ? Change(d, n, kind, u, size, isScalar, width) : Collect(d, n, kind, u, size, isScalar, width);
	}

	private static ulong Get(UInt128 value, int index, int lane)
	{
		return (ulong)((value >> (index * lane)) & Mask(lane));
	}

	private void Set(int register, int count, int lane, Func<int, UInt128> compute)
	{
		UInt128 result = 0;
		for (int i = 0; i < count; i++)
		{
			result |= (compute(i) & Mask(lane)) << (i * lane);
		}
		v[register] = result;
	}

	private bool Fill(uint word, int d, int width)
	{
		int cmode = Bits(word, 15, 12);
		bool op = Bit(word, 29);
		ulong imm = (ulong)((Bits(word, 18, 16) << 5) | Bits(word, 9, 5));
		// As AdvSIMDExpandImm of the manual.
		ulong pattern = (cmode >> 1) switch
		{
			0 or 1 or 2 or 3 => Repeat(imm << (8 * (cmode >> 1)), 32),
			4 or 5 => Repeat(imm << (8 * ((cmode >> 1) & 1)), 16),
			6 => Repeat((cmode & 1) == 0 ? (imm << 8) | 0xFF : (imm << 16) | 0xFFFF, 32),
			_ => (cmode & 1) == 0
				? op ? Enumerable.Range(0, 8).Aggregate(0UL, (a, i) => a | (Bit(imm, i) ? 0xFFUL << (8 * i) : 0)) : Repeat(imm, 8)
				: op ? (ulong)FromFloat(Expand((int)imm), 64) : Repeat((ulong)FromFloat(Expand((int)imm), 32), 32),
		};
		UInt128 all = (((UInt128)pattern << 64) | pattern) & (width == 128 ? UInt128.MaxValue : ulong.MaxValue);
		UInt128 mask = width == 128 ? UInt128.MaxValue : ulong.MaxValue;
		bool isCombined = cmode < 12 && (cmode & 1) != 0;
		v[d] = isCombined ? op ? v[d] & ~all & mask : (v[d] | all) & mask : op && cmode < 14 ? ~all & mask : all;
		return true;
	}

	private static double Expand(int imm)
	{
		return ((imm & 0x80) != 0 ? -1 : 1) * Math.Pow(2, (((imm >> 4) & 7) ^ 4) - 3) * (16 + (imm & 15)) / 16;
	}

	private static ulong Repeat(ulong value, int lane)
	{
		ulong result = 0;
		for (int i = 0; i < 64; i += lane)
		{
			result |= value << i;
		}
		return result;
	}

	private bool Copy(uint word, int d, int n, int imm5, bool op, bool isScalar, int width)
	{
		int scale = BitOperations.TrailingZeroCount(imm5);
		int lane = 8 << scale;
		int index = imm5 >> (scale + 1);
		int imm4 = Bits(word, 14, 11);
		ulong general = n == 31 ? 0 : processor.X[n];
		ulong element = Get(v[n], index, lane);
		if (isScalar)
		{
			v[d] = element;
			return true;
		}
		if (op || imm4 == 3)
		{
			ulong inserted = op ? Get(v[n], imm4 >> scale, lane) : general;
			UInt128 old = v[d];
			Set(d, 128 / lane, lane, i => i == index ? inserted : Get(old, i, lane));
			return true;
		}
		switch (imm4)
		{
			case 0:
				Set(d, width / lane, lane, _ => element);
				return true;
			case 1:
				Set(d, width / lane, lane, _ => general);
				return true;
			case 5 or 7:
				if (d != 31)
				{
					processor.X[d] = (imm4 == 5 ? unchecked((ulong)Signed(element, lane)) : element) & Mask(width / 2);
				}
				return true;
			default:
				return false;
		}
	}

	private bool Join(uint word, int d, int n, int m, int width)
	{
		int start = Bits(word, 14, 11);
		byte[] bytes = [.. Enumerable.Range(0, width / 8).Select(i => (byte)Get(v[n], i, 8)), .. Enumerable.Range(0, width / 8).Select(i => (byte)Get(v[m], i, 8))];
		Set(d, width / 8, 8, i => bytes[start + i]);
		return true;
	}

	private bool Permute(uint word, int d, int n, int m, int size, int width)
	{
		int lane = 8 << size;
		int count = width / lane;
		UInt128 a = v[n];
		UInt128 b = v[m];
		int part = Bit(word, 14) ? 1 : 0;
		switch (Bits(word, 13, 12))
		{
			case 1:
				Set(d, count, lane, i => (2 * i) + part < count ? Get(a, (2 * i) + part, lane) : Get(b, (2 * i) + part - count, lane));
				return true;
			case 2:
				Set(d, count, lane, i => Get(i % 2 == 0 ? a : b, (i / 2 * 2) + part, lane));
				return true;
			case 3:
				Set(d, count, lane, i => Get(i % 2 == 0 ? a : b, (part * count / 2) + (i / 2), lane));
				return true;
			default:
				return false;
		}
	}

	private bool Combine(int d, int n, int m, int kind, bool u, int size, bool isScalar, int width)
	{
		UInt128 a = v[n];
		UInt128 b = v[m];
		UInt128 old = v[d];
		if (kind == 3)
		{
			UInt128 result = (u, size) switch
			{
				(false, 0) => a & b,
				(false, 1) => a & ~b,
				(false, 2) => a | b,
				(false, _) => a | ~b,
				(true, 0) => a ^ b,
				(true, 1) => (old & a) | (~old & b),
				(true, 2) => (b & a) | (~b & old),
				(true, _) => (~b & a) | (b & old),
			};
			v[d] = width == 128 ? result : result & ulong.MaxValue;
			return true;
		}
		bool isFloat = kind >= 24;
		int lane = isFloat ? (size & 1) == 0 ? 32 : 64 : 8 << size;
		int count = isScalar ? 1 : width / lane;
		bool isSecond = isFloat && size >= 2;
		if ((kind == 23 && !u) || (kind == 26 && u && !isSecond))
		{
			UInt128[] sources = [a, b];
			Set(d, count, lane, i =>
			{
				UInt128 source = sources[i / (count / 2)];
				ulong first = Get(source, i % (count / 2) * 2, lane);
				ulong second = Get(source, (i % (count / 2) * 2) + 1, lane);
				return isFloat ? FromFloat(Arm64Processor.Compute(2, ToFloat(first, lane), ToFloat(second, lane), lane), lane) : unchecked(first + second);
			});
			return true;
		}
		Func<ulong, ulong, UInt128>? operation = (kind, u, isSecond) switch
		{
			(16, false, _) => (x, y) => unchecked(x + y),
			(16, true, _) => (x, y) => unchecked(x - y),
			(19, false, _) => (x, y) => unchecked(x * y),
			(6, false, _) => (x, y) => Fill(Signed(x, lane) > Signed(y, lane)),
			(6, true, _) => (x, y) => Fill(x > y),
			(7, false, _) => (x, y) => Fill(Signed(x, lane) >= Signed(y, lane)),
			(7, true, _) => (x, y) => Fill(x >= y),
			(17, false, _) => (x, y) => Fill((x & y) != 0),
			(17, true, _) => (x, y) => Fill(x == y),
			(12, false, _) => (x, y) => Signed(x, lane) > Signed(y, lane) ? x : y,
			(12, true, _) => (x, y) => ulong.Max(x, y),
			(13, false, _) => (x, y) => Signed(x, lane) < Signed(y, lane) ? x : y,
			(13, true, _) => (x, y) => ulong.Min(x, y),
			(26, false, false) => (x, y) => Compute(2, x, y),
			(26, false, true) => (x, y) => Compute(3, x, y),
			(26, true, true) => (x, y) => Compute(3, x, y) & ~(UInt128.One << (lane - 1)),
			(27, true, false) => (x, y) => Compute(0, x, y),
			(31, true, false) => (x, y) => Compute(1, x, y),
			(28, false, false) => (x, y) => Fill(ToFloat(x, lane) == ToFloat(y, lane)),
			(28, true, false) => (x, y) => Fill(ToFloat(x, lane) >= ToFloat(y, lane)),
			(28, true, true) => (x, y) => Fill(ToFloat(x, lane) > ToFloat(y, lane)),
			_ => null,
		};
		if (operation is null)
		{
			return false;
		}
		Set(d, count, lane, i => operation(Get(a, i, lane), Get(b, i, lane)));
		return true;

		UInt128 Compute(int operation, ulong x, ulong y)
		{
			return FromFloat(Arm64Processor.Compute(operation, ToFloat(x, lane), ToFloat(y, lane), lane), lane);
		}
	}

	private static UInt128 Fill(bool condition)
	{
		return condition ? UInt128.MaxValue : 0;
	}

	private bool Change(int d, int n, int kind, bool u, int size, bool isScalar, int width)
	{
		UInt128 a = v[n];
		bool isUpperHalf = width == 128;
		int lane = 8 << size;
		int floatLane = (size & 1) == 0 ? 32 : 64;
		switch (kind)
		{
			case 5 when u && size == 0:
				v[d] = isUpperHalf ? ~a : ~a & ulong.MaxValue;
				return true;
			case 0:
				int group = (u ? 32 : 64) / lane;
				Set(d, width / lane, lane, i => Get(a, (i / group * group) + (group - 1 - (i % group)), lane));
				return true;
			case 18:
				UInt128 old = v[d] & ulong.MaxValue;
				Set(d, 64 / lane, lane, i => Get(a, i, 2 * lane));
				v[d] = isUpperHalf ? (v[d] << 64) | old : v[d];
				return true;
			case 22 when size == 1:
				UInt128 lower = v[d] & ulong.MaxValue;
				Set(d, 2, 32, i => FromFloat(ToFloat(Get(a, i, 64), 64), 32));
				v[d] = isUpperHalf ? (v[d] << 64) | lower : v[d];
				return true;
			case 23 when size == 1:
				Set(d, 2, 64, i => FromFloat(ToFloat(Get(a, i + (isUpperHalf ? 2 : 0), 32), 32), 64));
				return true;
		}
		Func<ulong, UInt128>? change = (kind, u, size >= 2) switch
		{
			(29, false, false) => x => floatLane == 32 ? BitConverter.SingleToUInt32Bits(Signed(x, 32)) : BitConverter.DoubleToUInt64Bits(Signed(x, 64)),
			(29, true, false) => x => floatLane == 32 ? BitConverter.SingleToUInt32Bits(x) : BitConverter.DoubleToUInt64Bits(x),
			(27, false, true) => x => unchecked((ulong)ToInteger(Round(ToFloat(x, floatLane), 3), floatLane)),
			(12, false, true) => x => Fill(ToFloat(x, floatLane) > 0),
			(12, true, true) => x => Fill(ToFloat(x, floatLane) >= 0),
			(13, false, true) => x => Fill(ToFloat(x, floatLane) == 0),
			(13, true, true) => x => Fill(ToFloat(x, floatLane) <= 0),
			(14, false, true) => x => Fill(ToFloat(x, floatLane) < 0),
			(15, false, true) => x => x & (Mask(floatLane) >> 1),
			(15, true, true) => x => x ^ (1UL << (floatLane - 1)),
			(31, true, true) => x => FromFloat(floatLane == 32 ? MathF.Sqrt((float)ToFloat(x, 32)) : Math.Sqrt(ToFloat(x, 64)), floatLane),
			(24, false, _) => x => FromFloat(Round(ToFloat(x, floatLane), size >= 2 ? 1 : 0), floatLane),
			(25, false, _) => x => FromFloat(Round(ToFloat(x, floatLane), size >= 2 ? 3 : 2), floatLane),
			_ => null,
		};
		int used = change is null ? lane : floatLane;
		change ??= (kind, u) switch
		{
			(8, false) => x => Fill(Signed(x, lane) > 0),
			(8, true) => x => Fill(Signed(x, lane) >= 0),
			(9, false) => x => Fill(x == 0),
			(9, true) => x => Fill(Signed(x, lane) <= 0),
			(10, false) => x => Fill(Signed(x, lane) < 0),
			(11, true) => x => unchecked(0 - x),
			(11, false) => x => Signed(x, lane) < 0 ? unchecked(0 - x) : x,
			_ => null,
		};
		if (change is null)
		{
			return false;
		}
		Set(d, isScalar ? 1 : width / used, used, i => change(Get(a, i, used)));
		return true;
	}

	private bool Collect(int d, int n, int kind, bool u, int size, bool isScalar, int width)
	{
		UInt128 a = v[n];
		if (isScalar && kind == 13 && u)
		{
			int lane = size == 0 ? 32 : 64;
			v[d] = FromFloat(Compute(2, ToFloat(Get(a, 0, lane), lane), ToFloat(Get(a, 1, lane), lane), lane), lane);
			return true;
		}
		if (kind != 27 || u)
		{
			return false;
		}
		int integers = 8 << size;
		ulong sum = 0;
		for (int i = 0; i < (isScalar ? 2 : width / integers); i++)
		{
			sum = unchecked(sum + Get(a, i, integers));
		}
		v[d] = sum & Mask(integers);
		return true;
	}

	private bool Shift(uint word, int d, int n, bool u, bool isScalar, int width)
	{
		int immediate = Bits(word, 22, 16);
		int lane = 8 << BitOperations.Log2((uint)immediate >> 3);
		int right = (2 * lane) - immediate;
		int left = immediate - lane;
		UInt128 a = v[n];
		int count = isScalar ? 1 : width / lane;
		switch (Bits(word, 15, 11))
		{
			case 0:
				Set(d, count, lane, i =>
				{
					ulong value = Get(a, i, lane);
					return u ? right == 64 ? 0 : value >> right : unchecked((ulong)(Signed(value, lane) >> int.Min(right, 63)));
				});
				return true;
			case 10 when !u:
				Set(d, count, lane, i => Get(a, i, lane) << left);
				return true;
			case 20:
				int start = width == 128 ? 64 / lane : 0;
				Set(d, 64 / lane, 2 * lane, i => (u ? Get(a, start + i, lane) : unchecked((ulong)Signed(Get(a, start + i, lane), lane))) << left);
				return true;
			default:
				return false;
		}
	}

	private bool Scale(uint word, int d, int n, bool u, int size, bool isScalar, int width)
	{
		int kind = Bits(word, 15, 12);
		if (u || kind is not (8 or 9))
		{
			return false;
		}
		int lane = size == 3 ? 64 : 32;
		int index = lane == 64 ? Bits(word, 11, 11) : (Bits(word, 11, 11) * 2) + Bits(word, 21, 21);
		ulong factor = Get(v[Bits(word, 20, 16)], index, lane);
		UInt128 a = v[n];
		Set(d, isScalar ? 1 : width / lane, lane, i => kind == 9
			? FromFloat(Compute(0, ToFloat(Get(a, i, lane), lane), ToFloat(factor, lane), lane), lane)
			: unchecked(Get(a, i, lane) * factor));
		return true;
	}

	private bool Widen(int d, int n, int m, bool u, int lane, int width)
	{
		UInt128 a = v[n];
		UInt128 b = v[m];
		int start = width == 128 ? 64 / lane : 0;
		Set(d, 64 / lane, 2 * lane, i =>
		{
			ulong x = Get(a, start + i, lane);
			ulong y = Get(b, start + i, lane);
			return unchecked(u ? x * y : (ulong)(Signed(x, lane) * Signed(y, lane)));
		});
		return true;
	}
}
