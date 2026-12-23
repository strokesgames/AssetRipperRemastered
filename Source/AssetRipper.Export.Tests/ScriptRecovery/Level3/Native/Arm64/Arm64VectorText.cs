using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using System.Numerics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The part of <see cref="Arm64Text"/> for instructions on the lanes of vector registers.
/// </summary>
internal static class Arm64VectorText
{
	/// <summary>
	/// The text, or null if this class does not know how to write the instruction.
	/// </summary>
	public static string? Write(in Arm64Code code)
	{
		return code.Operation switch
		{
			Arm64Operation.VectorImmediate => WriteImmediate(code),
			Arm64Operation.VectorCopy or Arm64Operation.ScalarCopy => WriteCopy(code),
			Arm64Operation.VectorExtract => $"ext {Bytes(code, code.Rd)}, {Bytes(code, code.Rn)}, {Bytes(code, code.Rm)}, #{code.Get(11, 4)}",
			Arm64Operation.VectorPermute => $"{new[] { "", "uzp", "trn", "zip" }[code.Get(12, 2)]}{(code.Has(14) ? 2 : 1)} {Lanes(code, code.Rd, 8 << code.Get(22, 2))}, {Lanes(code, code.Rn, 8 << code.Get(22, 2))}, {Lanes(code, code.Rm, 8 << code.Get(22, 2))}",
			Arm64Operation.VectorThreeSame or Arm64Operation.ScalarThreeSame => WriteThreeSame(code),
			Arm64Operation.VectorTwoMisc or Arm64Operation.ScalarTwoMisc => WriteTwoMisc(code),
			Arm64Operation.VectorAcrossLanes => code.Get(12, 5) == 0b11011 && !code.Has(29) ? $"addv {Arm64Text.Vector(code.Rd, 8 << code.Get(22, 2))}, {Lanes(code, code.Rn, 8 << code.Get(22, 2))}" : null,
			Arm64Operation.ScalarPairwise => WritePair(code),
			Arm64Operation.VectorShift or Arm64Operation.ScalarShift => WriteShift(code),
			Arm64Operation.VectorByElement or Arm64Operation.ScalarByElement => WriteByElement(code),
			Arm64Operation.VectorThreeDifferent => WriteWide(code),
			_ => null,
		};
	}

	private static string? WriteImmediate(in Arm64Code code)
	{
		int kind = code.Get(12, 4);
		int bits = (code.Get(16, 3) << 5) | code.Get(5, 5);
		bool isInverted = code.Has(29);
		switch (kind)
		{
			case <= 0b0111:
				string shift = kind / 2 == 0 ? "" : $", lsl #{kind / 2 * 8}";
				return $"{((kind & 1) != 0 ? isInverted ? "bic" : "orr" : isInverted ? "mvni" : "movi")} {Lanes(code, code.Rd, 32)}, #{bits}{shift}";
			case <= 0b1011:
				string half = (kind & 2) == 0 ? "" : ", lsl #8";
				return $"{((kind & 1) != 0 ? isInverted ? "bic" : "orr" : isInverted ? "mvni" : "movi")} {Lanes(code, code.Rd, 16)}, #{bits}{half}";
			case <= 0b1101:
				return $"{(isInverted ? "mvni" : "movi")} {Lanes(code, code.Rd, 32)}, #{bits}, msl #{(kind == 0b1100 ? 8 : 16)}";
			case 0b1110 when isInverted:
				ulong mask = 0;
				for (int i = 0; i < 8; i++)
				{
					mask |= (ulong)((bits >> i) & 1) * (0xFFUL << (i * 8));
				}
				return $"movi {(code.Has(30) ? $"v{code.Rd}.2d" : $"d{code.Rd}")}, #{mask}";
			case 0b1110:
				return $"movi {Lanes(code, code.Rd, 8)}, #{bits}";
			default:
				return $"fmov {Lanes(code, code.Rd, isInverted ? 64 : 32)}, #{Arm64Text.Number(Arm64FloatSemantics.ExpandImmediate(bits, 64))}";
		}
	}

	private static string? WriteCopy(in Arm64Code code)
	{
		int place = code.Rm;
		if ((place & 15) == 0)
		{
			return null;
		}
		int scale = BitOperations.TrailingZeroCount(place);
		int lane = 8 << scale;
		int index = place >> (scale + 1);
		string letter = "bhsd"[scale].ToString();
		if (code.Operation is Arm64Operation.ScalarCopy)
		{
			return $"mov {letter}{code.Rd}, v{code.Rn}.{letter}[{index}]";
		}
		string general = $"{(lane == 64 ? "x" : "w")}{(code.Rn == 31 ? "zr" : code.Rn)}";
		string target = $"{(code.Has(30) ? "x" : "w")}{(code.Rd == 31 ? "zr" : code.Rd)}";
		if (code.Has(29))
		{
			return $"ins v{code.Rd}.{letter}[{index}], v{code.Rn}.{letter}[{code.Get(11, 4) >> scale}]";
		}
		return code.Get(11, 4) switch
		{
			0b0000 => $"dup {Lanes(code, code.Rd, lane)}, v{code.Rn}.{letter}[{index}]",
			0b0001 => $"dup {Lanes(code, code.Rd, lane)}, {general}",
			0b0011 => $"ins v{code.Rd}.{letter}[{index}], {general}",
			0b0101 => $"smov {target}, v{code.Rn}.{letter}[{index}]",
			0b0111 => $"umov {target}, v{code.Rn}.{letter}[{index}]",
			_ => null,
		};
	}

	private static string? WriteThreeSame(in Arm64Code code)
	{
		int size = code.Get(22, 2);
		bool isUpper = code.Has(29);
		int kind = code.Get(11, 5);
		int lane = 8 << size;
		bool isFloat = kind >= 0b11000;
		string? name = kind == 0b00011
			? (isUpper ? ["eor", "bsl", "bit", "bif"] : new[] { "and", "bic", "orr", "orn" })[size]
			: (kind, isUpper, isFloat && size >= 2) switch
			{
				(0b11010, false, false) => "fadd",
				(0b11010, false, true) => "fsub",
				(0b11010, true, false) => "faddp",
				(0b11010, true, true) => "fabd",
				(0b11011, true, false) => "fmul",
				(0b11111, true, false) => "fdiv",
				(0b11100, false, false) => "fcmeq",
				(0b11100, true, false) => "fcmge",
				(0b11100, true, true) => "fcmgt",
				(0b10000, false, _) => "add",
				(0b10000, true, _) => "sub",
				(0b10011, false, _) => "mul",
				(0b10111, false, _) => "addp",
				(0b00110, false, _) => "cmgt",
				(0b00110, true, _) => "cmhi",
				(0b00111, false, _) => "cmge",
				(0b00111, true, _) => "cmhs",
				(0b10001, false, _) => "cmtst",
				(0b10001, true, _) => "cmeq",
				(0b01100, false, _) => "smax",
				(0b01100, true, _) => "umax",
				(0b01101, false, _) => "smin",
				(0b01101, true, _) => "umin",
				_ => null,
			};
		if (name is null)
		{
			return null;
		}
		if (code.Operation is Arm64Operation.ScalarThreeSame)
		{
			int width = isFloat ? (size & 1) == 0 ? 32 : 64 : lane;
			return $"{name} {Arm64Text.Vector(code.Rd, width)}, {Arm64Text.Vector(code.Rn, width)}, {Arm64Text.Vector(code.Rm, width)}";
		}
		int used = kind == 0b00011 ? 8 : isFloat ? (size & 1) == 0 ? 32 : 64 : lane;
		return $"{name} {Lanes(code, code.Rd, used)}, {Lanes(code, code.Rn, used)}, {Lanes(code, code.Rm, used)}";
	}

	private static string? WriteTwoMisc(in Arm64Code code)
	{
		int size = code.Get(22, 2);
		bool isUpper = code.Has(29);
		int kind = code.Get(12, 5);
		int lane = 8 << size;
		int floatLane = (size & 1) == 0 ? 32 : 64;
		(string? name, string end, int used) = (kind, isUpper, size >= 2) switch
		{
			(0b11101, false, false) => ("scvtf", "", floatLane),
			(0b11101, true, false) => ("ucvtf", "", floatLane),
			(0b11011, false, true) => ("fcvtzs", "", floatLane),
			(0b01100, false, true) => ("fcmgt", ", #0.0", floatLane),
			(0b01100, true, true) => ("fcmge", ", #0.0", floatLane),
			(0b01101, false, true) => ("fcmeq", ", #0.0", floatLane),
			(0b01101, true, true) => ("fcmle", ", #0.0", floatLane),
			(0b01110, false, true) => ("fcmlt", ", #0.0", floatLane),
			(0b01111, false, true) => ("fabs", "", floatLane),
			(0b01111, true, true) => ("fneg", "", floatLane),
			(0b11111, true, true) => ("fsqrt", "", floatLane),
			(0b11000, false, false) => ("frintn", "", floatLane),
			(0b11000, false, true) => ("frintp", "", floatLane),
			(0b11001, false, false) => ("frintm", "", floatLane),
			(0b11001, false, true) => ("frintz", "", floatLane),
			(0b00000, false, _) => ("rev64", "", lane),
			(0b00000, true, _) => ("rev32", "", lane),
			(0b00101, true, false) when size == 0 => ("not", "", 8),
			(0b01000, false, _) => ("cmgt", ", #0", lane),
			(0b01000, true, _) => ("cmge", ", #0", lane),
			(0b01001, false, _) => ("cmeq", ", #0", lane),
			(0b01001, true, _) => ("cmle", ", #0", lane),
			(0b01010, false, _) => ("cmlt", ", #0", lane),
			(0b01011, false, _) => ("abs", "", lane),
			(0b01011, true, _) => ("neg", "", lane),
			_ => (null, "", 0),
		};
		if (name is not null)
		{
			return code.Operation is Arm64Operation.ScalarTwoMisc
				? $"{name} {Arm64Text.Vector(code.Rd, used)}, {Arm64Text.Vector(code.Rn, used)}{end}"
				: $"{name} {Lanes(code, code.Rd, used)}, {Lanes(code, code.Rn, used)}{end}";
		}
		string upper = code.Has(30) ? "2" : "";
		return (kind, isUpper) switch
		{
			_ when code.Operation is Arm64Operation.ScalarTwoMisc => null,
			(0b10010, false) => $"xtn{upper} {Lanes(code, code.Rd, lane)}, {AllLanes(code.Rn, 2 * lane)}",
			(0b10111, false) when size == 1 => $"fcvtl{upper} {AllLanes(code.Rd, 64)}, {Lanes(code, code.Rn, 32)}",
			(0b10110, false) when size == 1 => $"fcvtn{upper} {Lanes(code, code.Rd, 32)}, {AllLanes(code.Rn, 64)}",
			_ => null,
		};
	}

	private static string? WritePair(in Arm64Code code)
	{
		int size = code.Get(22, 2);
		return (code.Get(12, 5), code.Has(29)) switch
		{
			(0b01101, true) when size < 2 => size == 0 ? $"faddp s{code.Rd}, v{code.Rn}.2s" : $"faddp d{code.Rd}, v{code.Rn}.2d",
			(0b11011, false) when size == 3 => $"addp d{code.Rd}, v{code.Rn}.2d",
			_ => null,
		};
	}

	private static string? WriteShift(in Arm64Code code)
	{
		int position = code.Get(16, 7);
		int lane = 8 << BitOperations.Log2((uint)position >> 3);
		string sign = code.Has(29) ? "u" : "s";
		int right = (2 * lane) - position;
		int left = position - lane;
		int kind = code.Get(11, 5);
		if (code.Operation is Arm64Operation.ScalarShift)
		{
			return (kind, code.Has(29)) switch
			{
				(0b00000, _) => $"{sign}shr d{code.Rd}, d{code.Rn}, #{right}",
				(0b01010, false) => $"shl d{code.Rd}, d{code.Rn}, #{left}",
				_ => null,
			};
		}
		return (kind, code.Has(29)) switch
		{
			(0b00000, _) => $"{sign}shr {Lanes(code, code.Rd, lane)}, {Lanes(code, code.Rn, lane)}, #{right}",
			(0b01010, false) => $"shl {Lanes(code, code.Rd, lane)}, {Lanes(code, code.Rn, lane)}, #{left}",
			(0b10100, _) => $"{sign}shll{(code.Has(30) ? "2" : "")} {AllLanes(code.Rd, 2 * lane)}, {Lanes(code, code.Rn, lane)}, #{left}",
			_ => null,
		};
	}

	private static string? WriteByElement(in Arm64Code code)
	{
		int size = code.Get(22, 2);
		if (code.Has(29) || size < 2 || code.Get(12, 4) is not (0b1001 or 0b1000))
		{
			return null;
		}
		bool isFloat = code.Get(12, 4) == 0b1001;
		if (!isFloat && (size == 3 || code.Operation is Arm64Operation.ScalarByElement))
		{
			return null;
		}
		int lane = isFloat && size == 3 ? 64 : 32;
		string letter = lane == 64 ? "d" : "s";
		int index = lane == 64 ? code.Get(11, 1) : (code.Get(11, 1) * 2) + code.Get(21, 1);
		string factor = $"v{code.Rm}.{letter}[{index}]";
		return code.Operation is Arm64Operation.ScalarByElement
			? $"fmul {letter}{code.Rd}, {letter}{code.Rn}, {factor}"
			: $"{(isFloat ? "f" : "")}mul {Lanes(code, code.Rd, lane)}, {Lanes(code, code.Rn, lane)}, {factor}";
	}

	private static string? WriteWide(in Arm64Code code)
	{
		int lane = 8 << code.Get(22, 2);
		return code.Get(12, 4) == 0b1100 && lane < 64
			? $"{(code.Has(29) ? "u" : "s")}mull{(code.Has(30) ? "2" : "")} {AllLanes(code.Rd, 2 * lane)}, {Lanes(code, code.Rn, lane)}, {Lanes(code, code.Rm, lane)}"
			: null;
	}

	private static string Bytes(in Arm64Code code, int register)
	{
		return Lanes(code, register, 8);
	}

	private static string Lanes(in Arm64Code code, int register, int lane)
	{
		return $"v{register}.{code.VectorWidth / lane}{"bhsd"[BitOperations.Log2((uint)lane) - 3]}";
	}

	private static string AllLanes(int register, int lane)
	{
		return $"v{register}.{128 / lane}{"bhsd"[BitOperations.Log2((uint)lane) - 3]}";
	}
}
