using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Writes ARM64 instructions like LLVM's disassembler does with <c>-M no-aliases</c>, except that all numbers are decimal.
/// </summary>
/// <remarks>
/// The text only uses what the decoder says, so comparing it with that of LLVM checks the decoder and every field.
/// </remarks>
internal static class Arm64Text
{
	private static readonly string[] Conditions = ["eq", "ne", "hs", "lo", "mi", "pl", "vs", "vc", "hi", "ls", "ge", "lt", "gt", "le", "al", "nv"];
	private static readonly string[] Shifts = ["lsl", "lsr", "asr", "ror"];
	private static readonly string[] Extensions = ["uxtb", "uxth", "uxtw", "uxtx", "sxtb", "sxth", "sxtw", "sxtx"];

	/// <summary>
	/// The text, or null if this class does not know how to write the instruction.
	/// </summary>
	public static string? Write(in Arm64Code code)
	{
		int width = code.Width;
		string d = General(code.Rd, width);
		string n = General(code.Rn, width);
		string m = General(code.Rm, width);
		string flags = code.Has(29) ? "s" : "";
		switch (code.Operation)
		{
			case Arm64Operation.Address:
				return $"adr {General(code.Rd, 64)}, {Place(code)}";
			case Arm64Operation.PageAddress:
				return $"adrp {General(code.Rd, 64)}, {Place(code)}";
			case Arm64Operation.AddImmediate:
				return $"{(code.Has(30) ? "sub" : "add")}{flags} {(code.Has(29) ? d : GeneralOrStack(code.Rd, width))}, {GeneralOrStack(code.Rn, width)}, #{code.Get(10, 12)}{(code.Has(22) ? ", lsl #12" : "")}";
			case Arm64Operation.AddShifted:
				return $"{(code.Has(30) ? "sub" : "add")}{flags} {d}, {n}, {m}{Shift(code)}";
			case Arm64Operation.AddExtended:
				return WriteExtended(code, flags);
			case Arm64Operation.AddWithCarry:
				return $"{(code.Has(30) ? "sbc" : "adc")}{flags} {d}, {n}, {m}";
			case Arm64Operation.AndImmediate:
				return $"and {GeneralOrStack(code.Rd, width)}, {n}, #{Mask(code)}";
			case Arm64Operation.OrImmediate:
				// LLVM has another name for a number that the instructions with 16 bits cannot write.
				return code.Rn == 31 && !IsSimpleNumber(code.Mask, width)
					? $"mov {GeneralOrStack(code.Rd, width)}, #{(width == 32 ? unchecked((int)(uint)(code.Mask & uint.MaxValue)) : unchecked((long)code.Mask))}"
					: $"orr {GeneralOrStack(code.Rd, width)}, {n}, #{Mask(code)}";
			case Arm64Operation.XorImmediate:
				return $"eor {GeneralOrStack(code.Rd, width)}, {n}, #{Mask(code)}";
			case Arm64Operation.AndFlagsImmediate:
				return $"ands {d}, {n}, #{Mask(code)}";
			case Arm64Operation.And:
				return $"{(code.Has(21) ? "bic" : "and")}{flags} {d}, {n}, {m}{Shift(code)}";
			case Arm64Operation.Or:
				return $"{(code.Has(21) ? "orn" : "orr")} {d}, {n}, {m}{Shift(code)}";
			case Arm64Operation.Xor:
				return $"{(code.Has(21) ? "eon" : "eor")} {d}, {n}, {m}{Shift(code)}";
			case Arm64Operation.MoveZero or Arm64Operation.MoveInverted or Arm64Operation.MoveKeep:
				return WriteMove(code);
			case Arm64Operation.SignedBitfield or Arm64Operation.UnsignedBitfield or Arm64Operation.InsertBitfield:
				return WriteBitfield(code);
			case Arm64Operation.Extract:
				return $"extr {d}, {n}, {m}, #{code.Get(10, 6)}";
			case Arm64Operation.Jump:
				return $"b {Place(code)}";
			case Arm64Operation.Call:
				return $"bl {Place(code)}";
			case Arm64Operation.JumpIf:
				return $"b.{Conditions[(int)code.Condition]} {Place(code)}";
			case Arm64Operation.JumpIfZero:
				return $"{(code.Has(24) ? "cbnz" : "cbz")} {d}, {Place(code)}";
			case Arm64Operation.JumpIfBit:
				return $"{(code.Has(24) ? "tbnz" : "tbz")} {d}, #{(code.Has(31) ? 32 : 0) + code.Get(19, 5)}, {Place(code)}";
			case Arm64Operation.JumpToRegister:
				return $"br {General(code.Rn, 64)}";
			case Arm64Operation.CallRegister:
				return $"blr {General(code.Rn, 64)}";
			case Arm64Operation.Return:
				return $"ret {General(code.Rn, 64)}";
			case Arm64Operation.Trap:
				return code.Word >> 16 == 0 ? $"udf #{code.Word}" : $"brk #{code.Get(5, 16)}";
			case Arm64Operation.SystemCall:
				return $"svc #{code.Get(5, 16)}";
			case Arm64Operation.Hint:
				return $"hint #{code.HintNumber}";
			case Arm64Operation.Barrier:
				return $"{(code.Get(5, 3) == 4 ? "dsb" : "dmb")} {code.Get(8, 4) switch { 11 => "ish", 9 => "ishld", 10 => "ishst", 15 => "sy", int other => $"#{other}" }}";
			case Arm64Operation.CompareIf:
				return $"{(code.Has(30) ? "ccmp" : "ccmn")} {n}, {(code.Has(11) ? $"#{code.Rm}" : m)}, #{code.Get(0, 4)}, {Conditions[(int)code.Condition]}";
			case Arm64Operation.Select:
				return $"csel {d}, {n}, {m}, {Conditions[(int)code.Condition]}";
			case Arm64Operation.SelectIncrement:
				return $"csinc {d}, {n}, {m}, {Conditions[(int)code.Condition]}";
			case Arm64Operation.SelectInvert:
				return $"csinv {d}, {n}, {m}, {Conditions[(int)code.Condition]}";
			case Arm64Operation.SelectNegate:
				return $"csneg {d}, {n}, {m}, {Conditions[(int)code.Condition]}";
			case Arm64Operation.MultiplyAdd:
				return $"madd {d}, {n}, {m}, {General(code.Ra, width)}";
			case Arm64Operation.MultiplySubtract:
				return $"msub {d}, {n}, {m}, {General(code.Ra, width)}";
			case Arm64Operation.MultiplyAddLongSigned or Arm64Operation.MultiplySubtractLongSigned or Arm64Operation.MultiplyAddLongUnsigned or Arm64Operation.MultiplySubtractLongUnsigned:
				return $"{(code.Has(23) ? "u" : "s")}m{(code.Has(15) ? "sub" : "add")}l {d}, {General(code.Rn, 32)}, {General(code.Rm, 32)}, {General(code.Ra, 64)}";
			case Arm64Operation.MultiplyHighSigned:
				return $"smulh {d}, {n}, {m}";
			case Arm64Operation.MultiplyHighUnsigned:
				return $"umulh {d}, {n}, {m}";
			case Arm64Operation.DivideSigned:
				return $"sdiv {d}, {n}, {m}";
			case Arm64Operation.DivideUnsigned:
				return $"udiv {d}, {n}, {m}";
			case Arm64Operation.ShiftLeft:
				return $"lsl {d}, {n}, {m}";
			case Arm64Operation.ShiftRight:
				return $"lsr {d}, {n}, {m}";
			case Arm64Operation.ShiftRightSigned:
				return $"asr {d}, {n}, {m}";
			case Arm64Operation.RotateRight:
				return $"ror {d}, {n}, {m}";
			case Arm64Operation.ReverseBits:
				return $"rbit {d}, {n}";
			case Arm64Operation.ReverseBytes16:
				return $"rev16 {d}, {n}";
			case Arm64Operation.ReverseBytes32:
				return $"{(code.Is64Bit ? "rev32" : "rev")} {d}, {n}";
			case Arm64Operation.ReverseBytes64:
				return $"rev {d}, {n}";
			case Arm64Operation.CountLeadingZeros:
				return $"clz {d}, {n}";
			case Arm64Operation.CountLeadingSigns:
				return $"cls {d}, {n}";
			case >= Arm64Operation.Load and <= Arm64Operation.Atomic:
				return WriteMemory(code);
			case >= Arm64Operation.FloatMove and <= Arm64Operation.FloatFromFixed:
				return WriteFloat(code);
			case >= Arm64Operation.VectorImmediate:
				return Arm64VectorText.Write(code);
			default:
				return null;
		}
	}

	private static string WriteExtended(in Arm64Code code, string flags)
	{
		int kind = code.Extension;
		int shift = code.Get(10, 3);
		int width = code.Width;
		bool usesStackPointer = code.Rn == 31 || (code.Rd == 31 && !code.Has(29));
		string extension = usesStackPointer && kind == (code.Is64Bit ? 3 : 2)
			? shift == 0 ? "" : $", lsl #{shift}"
			: $", {Extensions[kind]}{(shift == 0 ? "" : $" #{shift}")}";
		return $"{(code.Has(30) ? "sub" : "add")}{flags} {(code.Has(29) ? General(code.Rd, width) : GeneralOrStack(code.Rd, width))}, {GeneralOrStack(code.Rn, width)}, {General(code.Rm, (kind & 3) == 3 ? 64 : 32)}{extension}";
	}

	private static string WriteMove(in Arm64Code code)
	{
		int width = code.Width;
		int shift = code.Get(21, 2) * 16;
		ulong bits = (ulong)code.Get(5, 16);
		string d = General(code.Rd, width);
		ulong value = bits << shift;
		if (code.Operation is Arm64Operation.MoveInverted)
		{
			value = ~value;
		}
		// Zeros that are shifted keep their real name, and so does what the other instruction could write too.
		bool isSimple = code.Operation is not Arm64Operation.MoveKeep && (bits != 0 || shift == 0)
			&& !(code.Operation is Arm64Operation.MoveInverted && HasSingleHalf(value, width));
		if (isSimple)
		{
			return $"mov {d}, #{(width == 32 ? unchecked((int)(uint)(value & uint.MaxValue)) : unchecked((long)value))}";
		}
		string name = code.Operation switch
		{
			Arm64Operation.MoveKeep => "movk",
			Arm64Operation.MoveZero => "movz",
			_ => "movn",
		};
		return $"{name} {d}, #{bits}{(shift == 0 ? "" : $", lsl #{shift}")}";
	}

	/// <summary>
	/// Whether <c>movz</c> or <c>movn</c> can write a number.
	/// </summary>
	private static bool IsSimpleNumber(ulong value, int width)
	{
		return HasSingleHalf(value, width) || HasSingleHalf(~value, width);
	}

	private static bool HasSingleHalf(ulong value, int width)
	{
		ulong used = width == 32 ? value & uint.MaxValue : value;
		return Enumerable.Range(0, width / 16).Any(i => (used & ~(0xFFFFUL << (i * 16))) == 0);
	}

	private static string WriteBitfield(in Arm64Code code)
	{
		int width = code.Width;
		int rotation = code.Get(16, 6);
		int last = code.Get(10, 6);
		string d = General(code.Rd, width);
		string n = General(code.Rn, width);
		if (code.Operation is Arm64Operation.InsertBitfield)
		{
			if (code.Rn == 31 && (rotation == 0 || last < rotation))
			{
				return $"bfc {d}, #{(width - rotation) % width}, #{last + 1}";
			}
			return last < rotation ? $"bfi {d}, {n}, #{width - rotation}, #{last + 1}" : $"bfxil {d}, {n}, #{rotation}, #{last - rotation + 1}";
		}
		bool isSigned = code.Operation is Arm64Operation.SignedBitfield;
		if (rotation == 0 && last is 7 or 15 or 31 && (last == 31 ? isSigned && width == 64 : isSigned || width == 32))
		{
			return $"{(isSigned ? "s" : "u")}xt{(last == 7 ? "b" : last == 15 ? "h" : "w")} {d}, {General(code.Rn, 32)}";
		}
		if (!isSigned && last != width - 1 && last + 1 == rotation)
		{
			return $"lsl {d}, {n}, #{width - 1 - last}";
		}
		if (last == width - 1)
		{
			return $"{(isSigned ? "asr" : "lsr")} {d}, {n}, #{rotation}";
		}
		string sign = isSigned ? "s" : "u";
		return rotation > last ? $"{sign}bfiz {d}, {n}, #{width - rotation}, #{last + 1}" : $"{sign}bfx {d}, {n}, #{rotation}, #{last - rotation + 1}";
	}

	private static string? WriteMemory(in Arm64Code code)
	{
		int size = code.AccessSize;
		string start = GeneralOrStack(code.Rn, 64);
		bool isSigned = code.Operation is Arm64Operation.LoadSigned or Arm64Operation.LoadSignedPair or Arm64Operation.LoadSignedLiteral;
		int width = isSigned ? code.SignedLoadWidth : size == 8 ? 64 : 32;
		string first = Moved(code, code.Rd, size, width);
		string suffix = code.IsVectorAccess ? "" : (isSigned ? "s" : "") + size switch { 1 => "b", 2 => "h", 4 when isSigned => "w", _ => "" };
		string order = code.Has(15) ? "a" : "";
		switch (code.Operation)
		{
			case Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral:
				return $"ldr{(isSigned ? "sw" : "")} {first}, {Place(code)}";
			case Arm64Operation.LoadPair or Arm64Operation.StorePair or Arm64Operation.LoadSignedPair:
				bool isLoad = code.Has(22);
				string name = (isLoad ? "ld" : "st") + (code.Get(23, 2) == 0 ? "np" : "p") + (isSigned ? "sw" : "");
				return $"{name} {first}, {Moved(code, code.Ra, size, width)}, {Indexed(code, start)}";
			case Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.Store:
				string verb = code.Operation is Arm64Operation.Store ? "st" : "ld";
				if (code.Addressing is Arm64Addressing.Register)
				{
					bool isLong = (code.Extension & 1) != 0;
					string kind = code.Extension == 3 ? $"lsl #{code.IndexShift}" : Extensions[code.Extension] + (code.Has(12) ? $" #{code.IndexShift}" : "");
					return $"{verb}r{suffix} {first}, [{start}, {General(code.Rm, isLong ? 64 : 32)}, {kind}]";
				}
				bool isUnscaled = !code.Has(24) && code.Addressing is Arm64Addressing.Offset;
				return $"{verb}{(isUnscaled ? "ur" : "r")}{suffix} {first}, {Indexed(code, start)}";
			case Arm64Operation.LoadAcquire:
				return $"{(code.Get(27, 3) == 7 ? "ldapr" : "ldar")}{suffix} {first}, [{start}]";
			case Arm64Operation.StoreRelease:
				return $"stlr{suffix} {first}, [{start}]";
			case Arm64Operation.LoadExclusive:
				return $"ld{order}xr{suffix} {first}, [{start}]";
			case Arm64Operation.StoreExclusive:
				return $"st{(code.Has(15) ? "l" : "")}xr{suffix} {General(code.Rm, 32)}, {first}, [{start}]";
			default:
				return null;
		}
	}

	private static string Moved(in Arm64Code code, int register, int size, int width)
	{
		return code.IsVectorAccess ? Vector(register, size * 8) : General(register, width);
	}

	private static string Indexed(in Arm64Code code, string start)
	{
		return code.Addressing switch
		{
			Arm64Addressing.PostIndexed => $"[{start}], #{code.Offset}",
			Arm64Addressing.PreIndexed => $"[{start}, #{code.Offset}]!",
			_ => $"[{start}, #{code.Offset}]",
		};
	}

	private static string? WriteFloat(in Arm64Code code)
	{
		int width = code.FloatWidth;
		string d = Vector(code.Rd, width);
		string n = Vector(code.Rn, width);
		string m = Vector(code.Rm, width);
		string condition = Conditions[(int)code.Condition];
		switch (code.Operation)
		{
			case Arm64Operation.FloatMove:
				return $"fmov {d}, {n}";
			case Arm64Operation.FloatMoveImmediate:
				return $"fmov {d}, #{Number(Arm64FloatSemantics.ExpandImmediate(code.Get(13, 8), 64))}";
			case Arm64Operation.FloatFromBits:
				return $"fmov {d}, {General(code.Rn, code.Width)}";
			case Arm64Operation.FloatToBits:
				return $"fmov {General(code.Rd, code.Width)}, {n}";
			case Arm64Operation.FloatFromBitsHigh:
				return $"fmov v{code.Rd}.d[1], {General(code.Rn, 64)}";
			case Arm64Operation.FloatToBitsHigh:
				return $"fmov {General(code.Rd, 64)}, v{code.Rn}.d[1]";
			case Arm64Operation.FloatAbsolute:
				return $"fabs {d}, {n}";
			case Arm64Operation.FloatNegate:
				return $"fneg {d}, {n}";
			case Arm64Operation.FloatSquareRoot:
				return $"fsqrt {d}, {n}";
			case Arm64Operation.FloatConvert:
				return $"fcvt {Vector(code.Rd, code.Get(15, 2) == 1 ? 64 : 32)}, {n}";
			case Arm64Operation.FloatRound:
				return $"frint{"npmza_xi"[code.Get(15, 3)]} {d}, {n}";
			case Arm64Operation.FloatCompare:
				return $"fcmp{(code.Has(4) ? "e" : "")} {n}, {(code.Has(3) ? "#0.0" : m)}";
			case Arm64Operation.FloatCompareIf:
				return $"fccmp{(code.Has(4) ? "e" : "")} {n}, {m}, #{code.Get(0, 4)}, {condition}";
			case Arm64Operation.FloatSelect:
				return $"fcsel {d}, {n}, {m}, {condition}";
			case Arm64Operation.FloatAdd:
				return $"fadd {d}, {n}, {m}";
			case Arm64Operation.FloatSubtract:
				return $"fsub {d}, {n}, {m}";
			case Arm64Operation.FloatMultiply:
				return $"fmul {d}, {n}, {m}";
			case Arm64Operation.FloatMultiplyNegate:
				return $"fnmul {d}, {n}, {m}";
			case Arm64Operation.FloatDivide:
				return $"fdiv {d}, {n}, {m}";
			case Arm64Operation.FloatMaximum:
				return $"fmax {d}, {n}, {m}";
			case Arm64Operation.FloatMinimum:
				return $"fmin {d}, {n}, {m}";
			case Arm64Operation.FloatMaximumNumber:
				return $"fmaxnm {d}, {n}, {m}";
			case Arm64Operation.FloatMinimumNumber:
				return $"fminnm {d}, {n}, {m}";
			case Arm64Operation.FloatMultiplyAdd:
				return $"{(code.Has(21) ? "fnm" : "fm")}{(code.Has(15) ? "sub" : "add")} {d}, {n}, {m}, {Vector(code.Ra, width)}";
			case Arm64Operation.FloatToInteger:
				string rounding = code.Has(18) ? "a" : code.Get(19, 2) switch { 0 => "n", 1 => "p", 2 => "m", _ => "z" };
				return $"fcvt{rounding}{(code.Has(16) ? "u" : "s")} {General(code.Rd, code.Width)}, {n}";
			case Arm64Operation.FloatFromInteger:
				return $"{(code.Has(16) ? "u" : "s")}cvtf {d}, {General(code.Rn, code.Width)}";
			case Arm64Operation.FloatToFixed:
				return $"fcvtz{(code.Has(16) ? "u" : "s")} {General(code.Rd, code.Width)}, {n}, #{64 - code.Get(10, 6)}";
			case Arm64Operation.FloatFromFixed:
				return $"{(code.Has(16) ? "u" : "s")}cvtf {d}, {General(code.Rn, code.Width)}, #{64 - code.Get(10, 6)}";
			default:
				return null;
		}
	}

	/// <summary>
	/// A floating-point number in the way of LLVM.
	/// </summary>
	public static string Number(UInt128 bits)
	{
		return Unsafe.BitCast<ulong, double>((ulong)bits).ToString("F8", CultureInfo.InvariantCulture);
	}

	private static string Mask(in Arm64Code code)
	{
		return (code.Is64Bit ? code.Mask : code.Mask & uint.MaxValue).ToString(CultureInfo.InvariantCulture);
	}

	private static string Place(in Arm64Code code)
	{
		return code.Target.ToString(CultureInfo.InvariantCulture);
	}

	private static string Shift(in Arm64Code code)
	{
		int kind = code.Get(22, 2);
		int count = code.Get(10, 6);
		return kind == 0 && count == 0 ? "" : $", {Shifts[kind]} #{count}";
	}

	private static string General(int number, int width)
	{
		return number == 31 ? width == 64 ? "xzr" : "wzr" : (width == 64 ? "x" : "w") + number;
	}

	private static string GeneralOrStack(int number, int width)
	{
		return number == 31 ? width == 64 ? "sp" : "wsp" : General(number, width);
	}

	/// <summary>
	/// The name of the lowest bits of a vector register.
	/// </summary>
	public static string Vector(int number, int width)
	{
		return "bhsdq"[BitOperations.Log2((uint)width) - 3].ToString() + number;
	}
}
