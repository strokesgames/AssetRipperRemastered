using Iced.Intel;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The instructions for several whole numbers in one register with 16 bytes.
/// </summary>
internal static class VectorIntegerInstructions
{
	/// <summary>
	/// Finds the code for an instruction, or null if this class does not know it.
	/// </summary>
	public static Action<EmulatedProcessor, MachineInstruction>? Find(Mnemonic mnemonic)
	{
		return FindCalculation(mnemonic) ?? FindComparison(mnemonic) ?? FindSelection(mnemonic) ?? FindShift(mnemonic);
	}

	/// <summary>
	/// The code for an instruction that makes a register of two operands.
	/// </summary>
	public static Action<EmulatedProcessor, MachineInstruction> Bytes(Func<Vector128<byte>, Vector128<byte>, Vector128<byte>> calculate)
	{
		return (p, i) => p.SetVector(i.First, calculate.Invoke(p.GetVector(i.First), p.GetVector(i.Second)));
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindCalculation(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Pand => Bytes(Sse2.And),
			Mnemonic.Pandn => Bytes(Sse2.AndNot),
			Mnemonic.Por => Bytes(Sse2.Or),
			Mnemonic.Pxor => Bytes(Sse2.Xor),
			Mnemonic.Paddb => Bytes(Sse2.Add),
			Mnemonic.Paddw => Bytes((a, b) => Sse2.Add(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Paddd => Bytes((a, b) => Sse2.Add(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Paddq => Bytes((a, b) => Sse2.Add(a.AsInt64(), b.AsInt64()).AsByte()),
			Mnemonic.Psubb => Bytes(Sse2.Subtract),
			Mnemonic.Psubw => Bytes((a, b) => Sse2.Subtract(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Psubd => Bytes((a, b) => Sse2.Subtract(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Psubq => Bytes((a, b) => Sse2.Subtract(a.AsInt64(), b.AsInt64()).AsByte()),
			Mnemonic.Pmullw => Bytes((a, b) => Sse2.MultiplyLow(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Pmulhw => Bytes((a, b) => Sse2.MultiplyHigh(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Pmulhuw => Bytes((a, b) => Sse2.MultiplyHigh(a.AsUInt16(), b.AsUInt16()).AsByte()),
			Mnemonic.Pmuludq => Bytes((a, b) => Sse2.Multiply(a.AsUInt32(), b.AsUInt32()).AsByte()),
			Mnemonic.Pmaddwd => Bytes((a, b) => Sse2.MultiplyAddAdjacent(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Psadbw => Bytes((a, b) => Sse2.SumAbsoluteDifferences(a, b).AsByte()),
			Mnemonic.Pavgb => Bytes(Sse2.Average),
			Mnemonic.Pminub => Bytes(Sse2.Min),
			Mnemonic.Pmaxub => Bytes(Sse2.Max),
			Mnemonic.Pminsw => Bytes((a, b) => Sse2.Min(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Pmaxsw => Bytes((a, b) => Sse2.Max(a.AsInt16(), b.AsInt16()).AsByte()),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindComparison(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Pcmpeqb => Bytes(Sse2.CompareEqual),
			Mnemonic.Pcmpeqw => Bytes((a, b) => Sse2.CompareEqual(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Pcmpeqd => Bytes((a, b) => Sse2.CompareEqual(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Pcmpgtb => Bytes((a, b) => Sse2.CompareGreaterThan(a.AsSByte(), b.AsSByte()).AsByte()),
			Mnemonic.Pcmpgtw => Bytes((a, b) => Sse2.CompareGreaterThan(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Pcmpgtd => Bytes((a, b) => Sse2.CompareGreaterThan(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Pmovmskb => (p, i) => p.Set(i.First, (ulong)Sse2.MoveMask(p.GetVector(i.Second))),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindSelection(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Punpcklbw => Bytes(Sse2.UnpackLow),
			Mnemonic.Punpcklwd => Bytes((a, b) => Sse2.UnpackLow(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Punpckldq => Bytes((a, b) => Sse2.UnpackLow(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Punpcklqdq => Bytes((a, b) => Sse2.UnpackLow(a.AsInt64(), b.AsInt64()).AsByte()),
			Mnemonic.Punpckhbw => Bytes(Sse2.UnpackHigh),
			Mnemonic.Punpckhwd => Bytes((a, b) => Sse2.UnpackHigh(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Punpckhdq => Bytes((a, b) => Sse2.UnpackHigh(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Punpckhqdq => Bytes((a, b) => Sse2.UnpackHigh(a.AsInt64(), b.AsInt64()).AsByte()),
			Mnemonic.Packuswb => Bytes((a, b) => Sse2.PackUnsignedSaturate(a.AsInt16(), b.AsInt16())),
			Mnemonic.Packsswb => Bytes((a, b) => Sse2.PackSignedSaturate(a.AsInt16(), b.AsInt16()).AsByte()),
			Mnemonic.Packssdw => Bytes((a, b) => Sse2.PackSignedSaturate(a.AsInt32(), b.AsInt32()).AsByte()),
			Mnemonic.Pshufd => ShuffleNumbers,
			Mnemonic.Pshuflw => (p, i) => ShuffleShorts(p, i, 0),
			Mnemonic.Pshufhw => (p, i) => ShuffleShorts(p, i, 4),
			Mnemonic.Pextrw => (p, i) => p.Set(i.First, p.GetVector(i.Second).AsUInt16().GetElement((int)p.Get(i.Third) & 7)),
			Mnemonic.Pinsrw => (p, i) => p.SetVector(i.First, p.GetVector(i.First).AsUInt16().WithElement((int)p.Get(i.Third) & 7, unchecked((ushort)p.Get(i.Second))).AsByte()),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindShift(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Psllw => Shift((a, n) => Sse2.ShiftLeftLogical(a.AsInt16(), n.AsInt16()).AsByte()),
			Mnemonic.Pslld => Shift((a, n) => Sse2.ShiftLeftLogical(a.AsInt32(), n.AsInt32()).AsByte()),
			Mnemonic.Psllq => Shift((a, n) => Sse2.ShiftLeftLogical(a.AsInt64(), n.AsInt64()).AsByte()),
			Mnemonic.Psrlw => Shift((a, n) => Sse2.ShiftRightLogical(a.AsInt16(), n.AsInt16()).AsByte()),
			Mnemonic.Psrld => Shift((a, n) => Sse2.ShiftRightLogical(a.AsInt32(), n.AsInt32()).AsByte()),
			Mnemonic.Psrlq => Shift((a, n) => Sse2.ShiftRightLogical(a.AsInt64(), n.AsInt64()).AsByte()),
			Mnemonic.Psraw => Shift((a, n) => Sse2.ShiftRightArithmetic(a.AsInt16(), n.AsInt16()).AsByte()),
			Mnemonic.Psrad => Shift((a, n) => Sse2.ShiftRightArithmetic(a.AsInt32(), n.AsInt32()).AsByte()),
			Mnemonic.Pslldq => (p, i) => MoveBytes(p, i, true),
			Mnemonic.Psrldq => (p, i) => MoveBytes(p, i, false),
			_ => null,
		};
	}

	/// <summary>
	/// Shifts all numbers by the same count, which is in the instruction or in the lowest 8 bytes of a register.
	/// </summary>
	private static Action<EmulatedProcessor, MachineInstruction> Shift(Func<Vector128<byte>, Vector128<byte>, Vector128<byte>> calculate)
	{
		return (p, i) => p.SetVector(i.First, calculate.Invoke(p.GetVector(i.First), i.Second.Place is OperandPlace.Constant ? Vector128.CreateScalar(p.Get(i.Second) & 0xFF).AsByte() : p.GetVector(i.Second)));
	}

	private static void MoveBytes(EmulatedProcessor p, MachineInstruction i, bool isLeft)
	{
		int count = (int)(p.Get(i.Second) & 0xFF) * 8;
		Vector128<ulong> parts = p.GetVector(i.First).AsUInt64();
		UInt128 value = new(parts.GetElement(1), parts.GetElement(0));
		UInt128 result = count >= 128 ? 0 : isLeft ? value << count : value >> count;
		p.SetVector(i.First, Vector128.Create(unchecked((ulong)result), unchecked((ulong)(result >> 64))).AsByte());
	}

	private static void ShuffleNumbers(EmulatedProcessor p, MachineInstruction i)
	{
		Vector128<uint> source = p.GetVector(i.Second).AsUInt32();
		int order = (int)p.Get(i.Third) & 0xFF;
		p.SetVector(i.First, Vector128.Create(source.GetElement(order & 3), source.GetElement(order >> 2 & 3), source.GetElement(order >> 4 & 3), source.GetElement(order >> 6)).AsByte());
	}

	private static void ShuffleShorts(EmulatedProcessor p, MachineInstruction i, int start)
	{
		Vector128<ushort> source = p.GetVector(i.Second).AsUInt16();
		Vector128<ushort> result = source;
		int order = (int)p.Get(i.Third);
		for (int n = 0; n < 4; n++)
		{
			result = result.WithElement(start + n, source.GetElement(start + (order >> (n * 2) & 3)));
		}
		p.SetVector(i.First, result.AsByte());
	}
}
