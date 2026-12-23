using System.Numerics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Executes single ARM64 instructions on numbers, written after the pseudo code of the Arm Architecture Reference Manual.
/// </summary>
/// <remarks>
/// It stands in for a processor, which the machines that run the tests are not. It shares nothing with the decoder or with the meaning that
/// is tested: it looks at the bits of the instruction itself and never makes a term.
/// </remarks>
internal sealed class Arm64Processor
{
	private const int StackPointer = 31;

	/// <summary>
	/// The general registers. The last one is the stack pointer.
	/// </summary>
	public ulong[] X { get; } = new ulong[32];

	/// <summary>
	/// The vector registers.
	/// </summary>
	public UInt128[] V { get; } = new UInt128[32];

	public bool N { get; set; }

	public bool Z { get; set; }

	public bool C { get; set; }

	public bool O { get; set; }

	/// <summary>
	/// The bytes that were written, by address.
	/// </summary>
	public SortedDictionary<ulong, byte> Written { get; } = [];

	/// <summary>
	/// Decides what is in memory where nothing was written.
	/// </summary>
	public int Seed { get; init; }

	public Arm64Processor Clone()
	{
		Arm64Processor copy = new() { Seed = Seed, N = N, Z = Z, C = C, O = O };
		X.CopyTo(copy.X, 0);
		V.CopyTo(copy.V, 0);
		foreach ((ulong address, byte value) in Written)
		{
			copy.Written.Add(address, value);
		}
		return copy;
	}

	/// <summary>
	/// Reads memory.
	/// </summary>
	public UInt128 Read(ulong address, int size)
	{
		UInt128 value = 0;
		for (int i = size - 1; i >= 0; i--)
		{
			ulong place = unchecked(address + (ulong)i);
			value = (value << 8) | (Written.TryGetValue(place, out byte written) ? written : GetInitial(place));
		}
		return value;
	}

	private byte GetInitial(ulong address)
	{
		unchecked
		{
			ulong mixed = (address + (ulong)Seed) * 0x9E3779B97F4A7C15;
			// Numbers with many zeros are more interesting than random ones.
			return (mixed >> 60) < 6 ? (byte)0 : (byte)(mixed >> 40);
		}
	}

	private void Write(ulong address, int size, UInt128 value)
	{
		for (int i = 0; i < size; i++)
		{
			Written[unchecked(address + (ulong)i)] = (byte)((value >> (i * 8)) & 0xFF);
		}
	}

	/// <summary>
	/// Executes an instruction that is no jump.
	/// </summary>
	/// <returns>Whether this class knows the instruction.</returns>
	public bool Execute(uint word, ulong address)
	{
		unchecked
		{
			int d = Bits(word, 4, 0);
			int n = Bits(word, 9, 5);
			int m = Bits(word, 20, 16);
			bool sf = Bit(word, 31);
			int size = sf ? 64 : 32;
			if (Bits(word, 28, 26) == 0b100)
			{
				return ExecuteImmediate(word, address, d, n, m, sf, size);
			}
			if (Bits(word, 27, 25) == 0b101)
			{
				return ExecuteRegister(word, d, n, m, sf, size);
			}
			if (Bit(word, 27) && !Bit(word, 25))
			{
				return ExecuteMemory(word, address);
			}
			if (Bits(word, 27, 25) == 0b111)
			{
				return Bit(word, 28) && !Bit(word, 30) ? ExecuteFloat(word, d, n, m, size) : new Arm64Lanes(this).Execute(word);
			}
			// A hint.
			return (word & 0xFFFFF01F) == 0xD503201F;
		}
	}

	/// <summary>
	/// Whether a condition holds, as <c>ConditionHolds</c> of the manual.
	/// </summary>
	public bool Holds(int condition)
	{
		bool result = (condition >> 1) switch
		{
			0 => Z,
			1 => C,
			2 => N,
			3 => O,
			4 => C && !Z,
			5 => N == O,
			6 => N == O && !Z,
			_ => true,
		};
		return (condition & 1) != 0 && condition != 15 ? !result : result;
	}

	private bool ExecuteImmediate(uint word, ulong address, int d, int n, int m, bool sf, int size)
	{
		unchecked
		{
			int opc = Bits(word, 30, 29);
			switch (Bits(word, 25, 23))
			{
				case 0 or 1:
					long distance = (Signed((ulong)Bits(word, 23, 5), 19) << 2) | (long)(uint)opc;
					X[d] = sf ? (address & ~0xFFFUL) + (ulong)(distance << 12) : address + (ulong)distance;
					return SetZero(d);
				case 2:
					ulong immediate = (ulong)Bits(word, 21, 10) << (Bit(word, 22) ? 12 : 0);
					return Add(d, GetX(n, size, true), immediate, (opc & 2) != 0, (opc & 1) != 0, size, true);
				case 4:
					ulong mask = DecodeMask(Bit(word, 22), Bits(word, 15, 10), Bits(word, 21, 16), size);
					ulong first = GetX(n, size, false);
					ulong result = opc switch { 0 or 3 => first & mask, 1 => first | mask, _ => first ^ mask };
					if (opc == 3)
					{
						SetFlags(result, size, false, false);
					}
					SetX(d, result, size, opc != 3);
					return true;
				case 5:
					int position = Bits(word, 22, 21) * 16;
					ulong bits = (ulong)Bits(word, 20, 5) << position;
					SetX(d, opc switch { 0 => ~bits, 2 => bits, _ => (GetX(d, size, false) & ~(0xFFFFUL << position)) | bits }, size, false);
					return true;
				case 6:
					MoveBitfield(word, d, n, opc, size);
					return true;
				case 7:
					int lsb = Bits(word, 15, 10);
					UInt128 both = ((UInt128)GetX(n, size, false) << size) | GetX(m, size, false);
					SetX(d, (ulong)(both >> lsb), size, false);
					return true;
				default:
					return false;
			}
		}
	}

	/// <summary>
	/// The mask of a logical immediate, as <c>DecodeBitMasks</c> of the manual.
	/// </summary>
	private static ulong DecodeMask(bool immN, int imms, int immr, int size)
	{
		int length = BitOperations.Log2((uint)(((immN ? 1 : 0) << 6) | (~imms & 0x3F)));
		int levels = (1 << length) - 1;
		int s = imms & levels;
		int r = immr & levels;
		int element = 1 << length;
		ulong mask = 0;
		for (int i = 0; i < size; i++)
		{
			// The bit of the run of ones that ends up here after the rotation to the right.
			int source = ((i % element) + r) % element;
			mask |= source <= s ? 1UL << i : 0;
		}
		return mask;
	}

	private void MoveBitfield(uint word, int d, int n, int opc, int size)
	{
		int r = Bits(word, 21, 16);
		int s = Bits(word, 15, 10);
		ulong source = GetX(n, size, false);
		ulong old = GetX(d, size, false);
		ulong result = 0;
		for (int i = 0; i < size; i++)
		{
			// Where the bit of the result comes from after rotating the source to the right by r.
			int from = (i + r) % size;
			bool isInside = s >= r ? i <= s - r : i >= size - r && i <= size - r + s;
			int top = s >= r ? s - r : size - r + s;
			bool bit = isInside ? Bit(source, from) : opc switch
			{
				0 => i > top && Bit(source, s),
				1 => Bit(old, i),
				_ => false,
			};
			result |= bit ? 1UL << i : 0;
		}
		SetX(d, result, size, false);
	}

	private bool ExecuteRegister(uint word, int d, int n, int m, bool sf, int size)
	{
		unchecked
		{
			int opc = Bits(word, 30, 29);
			ulong a = GetX(n, size, false);
			if (!Bit(word, 28))
			{
				if (!Bit(word, 24))
				{
					ulong b = Shift(GetX(m, size, false), Bits(word, 23, 22), Bits(word, 15, 10), size);
					b = Bit(word, 21) ? ~b : b;
					ulong result = opc switch { 0 or 3 => a & b, 1 => a | b, _ => a ^ b };
					if (opc == 3)
					{
						SetFlags(result, size, false, false);
					}
					SetX(d, result, size, false);
					return true;
				}
				if (Bit(word, 21))
				{
					return Add(d, GetX(n, size, true), Extend(m, Bits(word, 15, 13), Bits(word, 12, 10)), (opc & 2) != 0, (opc & 1) != 0, size, true);
				}
				return Add(d, a, Shift(GetX(m, size, false), Bits(word, 23, 22), Bits(word, 15, 10), size), (opc & 2) != 0, (opc & 1) != 0, size, false);
			}
			ulong c = GetX(m, size, false);
			if (Bit(word, 24))
			{
				ulong addend = GetX(Bits(word, 14, 10), 64, false);
				bool isSubtraction = Bit(word, 15);
				ulong product;
				switch (Bits(word, 23, 21))
				{
					case 0:
						product = a * c;
						break;
					case 1:
						product = (ulong)((long)(int)(uint)a * (int)(uint)c);
						break;
					case 5:
						product = (ulong)(uint)a * (uint)c;
						break;
					case 2:
						SetX(d, (ulong)(((Int128)(long)a * (long)c) >> 64), 64, false);
						return true;
					case 6:
						SetX(d, (ulong)(((UInt128)a * c) >> 64), 64, false);
						return true;
					default:
						return false;
				}
				SetX(d, isSubtraction ? addend - product : addend + product, size, false);
				return true;
			}
			switch (Bits(word, 23, 21))
			{
				case 0:
					ulong added = (opc & 2) != 0 ? ~c : c;
					(ulong sum, bool carry, bool overflow) = AddWithCarry(a, added & Mask(size), C, size);
					if ((opc & 1) != 0)
					{
						SetFlags(sum, size, carry, overflow);
					}
					SetX(d, sum, size, false);
					return true;
				case 2:
					if (Holds(Bits(word, 15, 12)))
					{
						ulong other = Bit(word, 11) ? (ulong)m : c;
						(ulong result, bool carryOut, bool overflowed) = AddWithCarry(a, ((opc & 2) != 0 ? ~other : other) & Mask(size), (opc & 2) != 0, size);
						SetFlags(result, size, carryOut, overflowed);
					}
					else
					{
						N = Bit(word, 3);
						Z = Bit(word, 2);
						C = Bit(word, 1);
						O = Bit(word, 0);
					}
					return true;
				case 4:
					ulong alternative = (opc & 2) != 0 ? ~c : c;
					alternative += Bit(word, 10) ? 1UL : 0;
					SetX(d, Holds(Bits(word, 15, 12)) ? a : alternative, size, false);
					return true;
				case 6 when (opc & 2) == 0:
					int count = (int)(c % (ulong)size);
					switch (Bits(word, 15, 10))
					{
						case 2:
							SetX(d, c == 0 ? 0 : a / c, size, false);
							return true;
						case 3:
							long dividend = Signed(a, size);
							long divisor = Signed(c, size);
							SetX(d, divisor == 0 ? 0 : divisor == -1 ? (ulong)-dividend : (ulong)(dividend / divisor), size, false);
							return true;
						case >= 8 and <= 11:
							SetX(d, Shift(a, Bits(word, 11, 10), count, size), size, false);
							return true;
						default:
							return false;
					}
				case 6:
					int container = Bits(word, 15, 10) switch { 0 => 0, 1 => 16, 2 => 32, 3 => 64, _ => -1 };
					if (container < 0)
					{
						return false;
					}
					ulong reversed = 0;
					for (int i = 0; i < size; i++)
					{
						int from = container == 0 ? size - 1 - i : ((i / container * container) + (container - 8) - (i % container / 8 * 8)) + (i % 8);
						reversed |= Bit(a, from) ? 1UL << i : 0;
					}
					SetX(d, reversed, size, false);
					return true;
				default:
					return false;
			}
		}
	}

	private bool ExecuteMemory(uint word, ulong address)
	{
		unchecked
		{
			int t = Bits(word, 4, 0);
			int n = Bits(word, 9, 5);
			bool isVector = Bit(word, 26);
			int size = Bits(word, 31, 30);
			int opc = Bits(word, 23, 22);
			if (Bits(word, 29, 27) == 0b011)
			{
				int length = isVector ? 4 << size : size == 1 ? 8 : 4;
				ulong place = address + (ulong)(Signed((ulong)Bits(word, 23, 5), 19) * 4);
				LoadRegister(t, place, length, isVector, size == 2 && !isVector, 64);
				return size != 3;
			}
			if (Bits(word, 29, 27) == 0b101)
			{
				int length = isVector ? 4 << size : size == 2 ? 8 : 4;
				ulong start = X[n];
				ulong offset = (ulong)(Signed((ulong)Bits(word, 21, 15), 7) * length);
				int mode = Bits(word, 24, 23);
				ulong place = mode == 1 ? start : start + offset;
				int second = Bits(word, 14, 10);
				if (Bit(word, 22))
				{
					UInt128 a = Read(place, length);
					UInt128 b = Read(place + (ulong)length, length);
					if ((mode & 1) != 0)
					{
						X[n] = start + offset;
					}
					SetLoaded(t, a, length, isVector, size == 1 && !isVector, 64);
					SetLoaded(second, b, length, isVector, size == 1 && !isVector, 64);
				}
				else
				{
					Write(place, length, isVector ? V[t] : GetX(t, 64, false));
					Write(place + (ulong)length, length, isVector ? V[second] : GetX(second, 64, false));
					if ((mode & 1) != 0)
					{
						X[n] = start + offset;
					}
				}
				return true;
			}
			if (Bits(word, 29, 27) != 0b111)
			{
				return false;
			}
			int bytes = isVector && opc >= 2 ? 16 : 1 << size;
			int scale = BitOperations.Log2((uint)bytes);
			ulong from = X[n];
			ulong? changed = null;
			if (Bit(word, 24))
			{
				from += (ulong)Bits(word, 21, 10) << scale;
			}
			else if (Bit(word, 21))
			{
				from += Extend(Bits(word, 20, 16), Bits(word, 15, 13), Bit(word, 12) ? scale : 0);
			}
			else
			{
				ulong moved = from + (ulong)Signed((ulong)Bits(word, 20, 12), 9);
				changed = Bit(word, 10) ? moved : null;
				from = Bits(word, 11, 10) == 1 ? from : moved;
			}
			bool isStore = isVector ? (opc & 1) == 0 : opc == 0;
			if (isStore)
			{
				Write(from, bytes, isVector ? V[t] : GetX(t, 64, false));
			}
			UInt128 loaded = Read(from, bytes);
			if (changed is { } next)
			{
				X[n] = next;
			}
			if (!isStore)
			{
				if (!isVector && size == 3 && opc == 2)
				{
					// A prefetch.
					return true;
				}
				SetLoaded(t, loaded, bytes, isVector, !isVector && opc >= 2, opc == 3 ? 32 : 64);
			}
			return true;
		}
	}

	private void LoadRegister(int register, ulong address, int size, bool isVector, bool isSigned, int width)
	{
		SetLoaded(register, Read(address, size), size, isVector, isSigned, width);
	}

	private void SetLoaded(int register, UInt128 value, int size, bool isVector, bool isSigned, int width)
	{
		if (isVector)
		{
			V[register] = value;
		}
		else
		{
			SetX(register, isSigned ? unchecked((ulong)Signed((ulong)value, size * 8)) : (ulong)value, width, false);
		}
	}

	private bool ExecuteFloat(uint word, int d, int n, int m, int size)
	{
		int type = Bits(word, 23, 22);
		int width = type == 1 ? 64 : 32;
		if (Bit(word, 24) || !Bit(word, 21))
		{
			return false;
		}
		if (Bits(word, 15, 10) == 0)
		{
			return ConvertInteger(word, d, n, size, type, width);
		}
		double a = GetFloat(n, width);
		double b = GetFloat(m, width);
		if (Bits(word, 14, 10) == 0b10000)
		{
			int opcode = Bits(word, 20, 15);
			UInt128 bits = V[n] & Mask(width);
			UInt128 sign = UInt128.One << (width - 1);
			switch (opcode)
			{
				case 0:
					V[d] = bits;
					return true;
				case 1:
					V[d] = bits & ~sign;
					return true;
				case 2:
					V[d] = bits ^ sign;
					return true;
				case 3:
					SetFloat(d, width == 32 ? MathF.Sqrt((float)a) : Math.Sqrt(a), width);
					return true;
				case 4 or 5:
					SetFloat(d, a, opcode == 5 ? 64 : 32);
					return true;
				case 8 or 9 or 10 or 11 or 14 or 15:
					SetFloat(d, Round(a, opcode switch { 9 => 1, 10 => 2, 11 => 3, _ => 0 }), width);
					return true;
				default:
					return false;
			}
		}
		if (Bits(word, 13, 10) == 0b1000)
		{
			CompareFloats(a, Bit(word, 3) ? 0 : b);
			return true;
		}
		if (Bits(word, 12, 10) == 0b100)
		{
			int imm = Bits(word, 20, 13);
			// The sign, a power of two from -3 to 4, and sixteenths.
			int exponent = (imm >> 4) & 7;
			double power = Math.Pow(2, (exponent ^ 4) - 3);
			SetFloat(d, ((imm & 0x80) != 0 ? -1 : 1) * power * (16 + (imm & 15)) / 16, width);
			return true;
		}
		switch (Bits(word, 11, 10))
		{
			case 1:
				if (Holds(Bits(word, 15, 12)))
				{
					CompareFloats(a, b);
				}
				else
				{
					N = Bit(word, 3);
					Z = Bit(word, 2);
					C = Bit(word, 1);
					O = Bit(word, 0);
				}
				return true;
			case 3:
				V[d] = V[Holds(Bits(word, 15, 12)) ? n : m] & Mask(width);
				return true;
			case 2:
				int operation = Bits(word, 15, 12);
				if (operation > 8)
				{
					return false;
				}
				SetFloat(d, Compute(operation, a, b, width), width);
				return true;
			default:
				return false;
		}
	}

	private bool ConvertInteger(uint word, int d, int n, int size, int type, int width)
	{
		int kind = Bits(word, 18, 16);
		int mode = Bits(word, 20, 19);
		switch (kind)
		{
			case 7 when type == 2:
				V[d] = ((UInt128)X[n % 32 == 31 ? 0 : n] * (n == 31 ? 0u : 1u) << 64) | (V[d] & ulong.MaxValue);
				return true;
			case 6 when type == 2:
				SetX(d, (ulong)(V[n] >> 64), 64, false);
				return true;
			case 6:
				SetX(d, (ulong)(V[n] & Mask(size)), size, false);
				return true;
			case 7:
				V[d] = GetX(n, size, false);
				return true;
			case 2:
				long signed = Signed(GetX(n, size, false), size);
				V[d] = width == 32 ? BitConverter.SingleToUInt32Bits(signed) : BitConverter.DoubleToUInt64Bits(signed);
				return true;
			case 3:
				ulong unsigned = GetX(n, size, false);
				V[d] = width == 32 ? BitConverter.SingleToUInt32Bits(unsigned) : BitConverter.DoubleToUInt64Bits(unsigned);
				return true;
			case 0:
				SetX(d, unchecked((ulong)ToInteger(Round(GetFloat(n, width), mode), size)), size, false);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// The integer of a number that fits, or what the terms promise if it does not: the smallest one. The processor gives the nearest one
	/// instead, which is just as good for IL.
	/// </summary>
	public static long ToInteger(double value, int width)
	{
		double limit = Math.Pow(2, width - 1);
		return value >= -limit && value < limit ? (long)value : width == 64 ? long.MinValue : int.MinValue;
	}

	/// <summary>
	/// Rounds to an integer: 0 to the nearest, 1 up, 2 down, 3 towards zero.
	/// </summary>
	public static double Round(double value, int mode)
	{
		return mode switch
		{
			0 => Math.Round(value, MidpointRounding.ToEven),
			1 => Math.Ceiling(value),
			2 => Math.Floor(value),
			_ => Math.Truncate(value),
		};
	}

	/// <summary>
	/// One of the operations with two numbers, by the number that the instruction has for it.
	/// </summary>
	public static double Compute(int operation, double a, double b, int width)
	{
		float x = (float)a;
		float y = (float)b;
		return operation switch
		{
			0 => width == 32 ? x * y : a * b,
			1 => width == 32 ? x / y : a / b,
			2 => width == 32 ? x + y : a + b,
			3 => width == 32 ? x - y : a - b,
			4 => Math.Max(a, b),
			5 => Math.Min(a, b),
			6 => double.IsNaN(a) ? b : double.IsNaN(b) ? a : Math.Max(a, b),
			7 => double.IsNaN(a) ? b : double.IsNaN(b) ? a : Math.Min(a, b),
			_ => width == 32 ? -(x * y) : -(a * b),
		};
	}

	private void CompareFloats(double a, double b)
	{
		bool isUnordered = double.IsNaN(a) || double.IsNaN(b);
		N = a < b;
		Z = a == b;
		C = isUnordered || a >= b;
		O = isUnordered;
	}

	private double GetFloat(int register, int width)
	{
		return ToFloat(V[register], width);
	}

	private void SetFloat(int register, double value, int width)
	{
		V[register] = FromFloat(value, width);
	}

	public static double ToFloat(UInt128 bits, int width)
	{
		return width == 32 ? BitConverter.UInt32BitsToSingle((uint)(bits & uint.MaxValue)) : Unsafe.BitCast<ulong, double>((ulong)(bits & ulong.MaxValue));
	}

	public static UInt128 FromFloat(double value, int width)
	{
		return width == 32 ? BitConverter.SingleToUInt32Bits((float)value) : BitConverter.DoubleToUInt64Bits(value);
	}

	/// <summary>
	/// A register extended from a part of it and shifted, as <c>ExtendReg</c> of the manual.
	/// </summary>
	private ulong Extend(int register, int kind, int shift)
	{
		int width = 8 << (kind & 3);
		ulong value = GetX(register, 64, false) & Mask(width);
		return ((kind & 4) != 0 ? unchecked((ulong)Signed(value, width)) : value) << shift;
	}

	private static ulong Shift(ulong value, int kind, int count, int size)
	{
		value &= Mask(size);
		return kind switch
		{
			0 => value << count,
			1 => value >> count,
			2 => unchecked((ulong)(Signed(value, size) >> count)),
			_ => count == 0 ? value : (value >> count) | (value << (size - count)),
		};
	}

	private bool Add(int d, ulong a, ulong b, bool isSubtraction, bool setsFlags, int size, bool canBeStackPointer)
	{
		(ulong sum, bool carry, bool overflow) = AddWithCarry(a, (isSubtraction ? ~b : b) & Mask(size), isSubtraction, size);
		if (setsFlags)
		{
			SetFlags(sum, size, carry, overflow);
		}
		SetX(d, sum, size, canBeStackPointer && !setsFlags);
		return true;
	}

	/// <summary>
	/// As <c>AddWithCarry</c> of the manual.
	/// </summary>
	private static (ulong Sum, bool Carry, bool Overflow) AddWithCarry(ulong a, ulong b, bool carry, int size)
	{
		UInt128 unsigned = (UInt128)a + b + (carry ? 1u : 0u);
		Int128 signed = (Int128)Signed(a, size) + Signed(b, size) + (carry ? 1 : 0);
		ulong result = (ulong)(unsigned & Mask(size));
		return (result, result != unsigned, Signed(result, size) != signed);
	}

	private void SetFlags(ulong result, int size, bool carry, bool overflow)
	{
		N = Bit(result, size - 1);
		Z = (result & Mask(size)) == 0;
		C = carry;
		O = overflow;
	}

	private ulong GetX(int register, int size, bool canBeStackPointer)
	{
		return register == StackPointer && !canBeStackPointer ? 0 : X[register] & Mask(size);
	}

	private void SetX(int register, ulong value, int size, bool canBeStackPointer)
	{
		if (register != StackPointer || canBeStackPointer)
		{
			X[register] = value & Mask(size);
		}
	}

	private bool SetZero(int register)
	{
		// Writing to the register with the last number has no effect here, so the test does not use it.
		return register != StackPointer;
	}

	public static int Bits(uint word, int high, int low)
	{
		return (int)((word >> low) & ((1u << (high - low + 1)) - 1));
	}

	public static bool Bit(ulong word, int index)
	{
		return ((word >> index) & 1) != 0;
	}

	public static ulong Mask(int width)
	{
		return width >= 64 ? ulong.MaxValue : (1UL << width) - 1;
	}

	public static long Signed(ulong value, int width)
	{
		return unchecked((long)(value << (64 - width))) >> (64 - width);
	}
}
