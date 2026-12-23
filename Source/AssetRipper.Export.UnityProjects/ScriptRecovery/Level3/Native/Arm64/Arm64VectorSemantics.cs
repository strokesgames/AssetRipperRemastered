using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Numerics;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The instructions that move the lanes of vector registers around, or fill them. <see cref="Arm64LaneSemantics"/> has those that compute.
/// </summary>
internal static class Arm64VectorSemantics
{
	private const int VectorWidth = 128;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(Arm64Machine machine, in Arm64Code code)
	{
		return code.Operation switch
		{
			Arm64Operation.VectorImmediate => TryFill(machine, code),
			Arm64Operation.VectorCopy or Arm64Operation.ScalarCopy => TryCopy(machine, code),
			Arm64Operation.VectorExtract => TryExtract(machine, code),
			Arm64Operation.VectorPermute => TryPermute(machine, code),
			_ => Arm64LaneSemantics.TryExecute(machine, code),
		};
	}

	/// <summary>
	/// Sets every lane to a number that is a part of the instruction, or combines them with it.
	/// </summary>
	private static bool TryFill(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.VectorWidth;
		int kind = code.Get(12, 4);
		bool isInverted = code.Has(29);
		ulong bits = (ulong)((code.Get(16, 3) << 5) | code.Get(5, 5));
		ulong pattern;
		switch (kind)
		{
			case <= 0b0111:
				pattern = Repeat(bits << (kind / 2 * 8), 32);
				break;
			case <= 0b1011:
				pattern = Repeat(bits << (kind / 2 % 2 * 8), 16);
				break;
			case 0b1100:
				pattern = Repeat((bits << 8) | 0xFF, 32);
				break;
			case 0b1101:
				pattern = Repeat((bits << 16) | 0xFFFF, 32);
				break;
			case 0b1110 when isInverted:
				pattern = 0;
				for (int i = 0; i < 8; i++)
				{
					// Every bit stands for a whole byte.
					pattern |= ((bits >> i) & 1) * (0xFFUL << (i * 8));
				}
				isInverted = false;
				break;
			case 0b1110:
				pattern = Repeat(bits, 8);
				break;
			case 0b1111 when isInverted && width != VectorWidth:
				return false;
			default:
				pattern = isInverted ? (ulong)Arm64FloatSemantics.ExpandImmediate((int)bits, 64) : Repeat((ulong)Arm64FloatSemantics.ExpandImmediate((int)bits, 32), 32);
				isInverted = false;
				break;
		}
		Term lanes = terms.Truncate(terms.Constant(((UInt128)pattern << 64) | pattern, VectorWidth), width);
		// The lowest bit of the smaller kinds asks for a combination with the register.
		bool isCombined = kind < 0b1100 && (kind & 1) != 0;
		Term result = isInverted ? terms.Complement(lanes) : lanes;
		if (isCombined)
		{
			Term old = machine.ReadVector(code.Rd, width);
			result = isInverted ? terms.And(old, result) : terms.Or(old, result);
		}
		machine.WriteVector(code.Rd, result);
		return true;
	}

	/// <summary>
	/// Fills 64 bits with copies of a lane.
	/// </summary>
	private static ulong Repeat(ulong bits, int lane)
	{
		ulong result = 0;
		for (int low = 0; low < 64; low += lane)
		{
			result |= bits << low;
		}
		return result;
	}

	/// <summary>
	/// Copies one lane, or a general register to one or all lanes.
	/// </summary>
	private static bool TryCopy(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int place = code.Rm;
		if ((place & 0xF) == 0)
		{
			return false;
		}
		// The lowest bit that is set says how large the lanes are, and the bits above it which one is meant.
		int scale = BitOperations.TrailingZeroCount(place);
		int lane = 8 << scale;
		int index = place >> (scale + 1);
		if (code.Operation is Arm64Operation.ScalarCopy)
		{
			machine.WriteVector(code.Rd, ReadLane(machine, code.Rn, index, lane));
			return true;
		}
		int kind = code.Get(11, 4);
		bool isWhole = code.Has(30);
		if (code.Has(29))
		{
			if (!isWhole)
			{
				return false;
			}
			SetLane(machine, code.Rd, index, ReadLane(machine, code.Rn, kind >> scale, lane));
			return true;
		}
		switch (kind)
		{
			case 0b0000 when lane < 64 || isWhole:
				Fill(machine, code, ReadLane(machine, code.Rn, index, lane));
				return true;
			case 0b0001 when lane < 64 || isWhole:
				Fill(machine, code, machine.ReadGeneral(code.Rn, lane));
				return true;
			case 0b0011 when isWhole:
				SetLane(machine, code.Rd, index, machine.ReadGeneral(code.Rn, lane));
				return true;
			case 0b0101 when lane < (isWhole ? 64 : 32):
				machine.WriteGeneral(code.Rd, terms.SignExtend(ReadLane(machine, code.Rn, index, lane), isWhole ? 64 : 32));
				return true;
			case 0b0111 when isWhole == (lane == 64):
				machine.WriteGeneral(code.Rd, ReadLane(machine, code.Rn, index, lane));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Sets every lane to the same value.
	/// </summary>
	private static void Fill(Arm64Machine machine, in Arm64Code code, Term value)
	{
		machine.WriteVector(code.Rd, machine.Terms.Concat([.. Enumerable.Repeat(value, code.VectorWidth / value.Width)]));
	}

	/// <summary>
	/// Takes bytes from the end of one register and the start of another.
	/// </summary>
	private static bool TryExtract(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.VectorWidth;
		int distance = code.Get(11, 4) * 8;
		Term low = machine.ReadVector(code.Rn, width);
		machine.WriteVector(code.Rd, distance == 0
			? low
			: terms.Concat(terms.Truncate(machine.ReadVector(code.Rm, width), distance), terms.Extract(low, distance, width - distance)));
		return true;
	}

	/// <summary>
	/// Takes lanes from two registers in one of six orders.
	/// </summary>
	private static bool TryPermute(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.VectorWidth;
		int lane = 8 << code.Get(22, 2);
		if (lane == width)
		{
			return false;
		}
		int count = width / lane;
		int half = code.Has(14) ? 1 : 0;
		int kind = code.Get(12, 2);
		List<Term> lanes = [];
		for (int i = count - 1; i >= 0; i--)
		{
			(bool isSecond, int index) = kind switch
			{
				// Every other lane of both.
				1 => (i >= count / 2, (2 * (i % (count / 2))) + half),
				// The even or odd ones of both in turn.
				2 => (i % 2 == 1, i - (i % 2) + half),
				// One half of each in turn.
				_ => (i % 2 == 1, (i / 2) + (half * count / 2)),
			};
			lanes.Add(ReadLane(machine, isSecond ? code.Rm : code.Rn, index, lane));
		}
		machine.WriteVector(code.Rd, terms.Concat([.. lanes]));
		return true;
	}

	/// <summary>
	/// The value of a lane.
	/// </summary>
	public static Term ReadLane(Arm64Machine machine, int register, int index, int lane)
	{
		return machine.Terms.Extract(machine.ReadVector(register, VectorWidth), index * lane, lane);
	}

	/// <summary>
	/// Changes one lane and keeps the others.
	/// </summary>
	private static void SetLane(Arm64Machine machine, int register, int index, Term value)
	{
		TermFactory terms = machine.Terms;
		Term old = machine.ReadVector(register, VectorWidth);
		List<Term> lanes = [];
		for (int i = (VectorWidth / value.Width) - 1; i >= 0; i--)
		{
			lanes.Add(i == index ? value : terms.Extract(old, i * value.Width, value.Width));
		}
		machine.WriteVector(register, terms.Concat([.. lanes]));
	}
}
