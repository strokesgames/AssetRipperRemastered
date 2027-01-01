using Iced.Intel;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The instructions for numbers with a fraction, and those that move registers with 16 bytes.
/// </summary>
/// <remarks>
/// The processor of this computer does each calculation with the same instruction. So rounding, zeros with a sign and numbers that are none
/// are right by themselves.
/// </remarks>
internal static class VectorInstructions
{
	/// <summary>
	/// Whether this computer has the instructions.
	/// </summary>
	public static bool IsSupported => Sse2.X64.IsSupported;

	/// <summary>
	/// Finds the code for an instruction, or null if this class does not know it.
	/// </summary>
	public static Action<EmulatedProcessor, MachineInstruction>? Find(Mnemonic mnemonic)
	{
		return FindMove(mnemonic) ?? FindCalculation(mnemonic) ?? FindConversion(mnemonic) ?? FindSelection(mnemonic);
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindMove(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Movaps or Mnemonic.Movups or Mnemonic.Movapd or Mnemonic.Movupd or Mnemonic.Movdqa or Mnemonic.Movdqu or Mnemonic.Lddqu => (p, i) => p.SetVector(i.First, p.GetVector(i.Second)),
			Mnemonic.Movss => (p, i) => MoveScalar(p, i, sizeof(float)),
			Mnemonic.Movsd => MoveDouble,
			Mnemonic.Movd or Mnemonic.Movq => MoveNumber,
			Mnemonic.Movlps or Mnemonic.Movlpd => (p, i) => MoveHalf(p, i, 0),
			Mnemonic.Movhps or Mnemonic.Movhpd => (p, i) => MoveHalf(p, i, 1),
			Mnemonic.Movlhps => (p, i) => p.SetVector(i.First, p.GetVector(i.First).AsUInt64().WithElement(1, p.GetVector(i.Second).AsUInt64().GetElement(0)).AsByte()),
			Mnemonic.Movhlps => (p, i) => p.SetVector(i.First, p.GetVector(i.First).AsUInt64().WithElement(0, p.GetVector(i.Second).AsUInt64().GetElement(1)).AsByte()),
			Mnemonic.Movntps or Mnemonic.Movntpd or Mnemonic.Movntdq => (p, i) => p.SetVector(i.First, p.GetVector(i.Second)),
			Mnemonic.Movnti => (p, i) => p.Set(i.First, p.Get(i.Second)),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindCalculation(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Addss => Single(Sse.AddScalar),
			Mnemonic.Subss => Single(Sse.SubtractScalar),
			Mnemonic.Mulss => Single(Sse.MultiplyScalar),
			Mnemonic.Divss => Single(Sse.DivideScalar),
			Mnemonic.Minss => Single(Sse.MinScalar),
			Mnemonic.Maxss => Single(Sse.MaxScalar),
			Mnemonic.Sqrtss => Single(Sse.SqrtScalar),
			Mnemonic.Addps => Single(Sse.Add),
			Mnemonic.Subps => Single(Sse.Subtract),
			Mnemonic.Mulps => Single(Sse.Multiply),
			Mnemonic.Divps => Single(Sse.Divide),
			Mnemonic.Minps => Single(Sse.Min),
			Mnemonic.Maxps => Single(Sse.Max),
			Mnemonic.Sqrtps => Single((_, b) => Sse.Sqrt(b)),
			Mnemonic.Addsd => Double(Sse2.AddScalar),
			Mnemonic.Subsd => Double(Sse2.SubtractScalar),
			Mnemonic.Mulsd => Double(Sse2.MultiplyScalar),
			Mnemonic.Divsd => Double(Sse2.DivideScalar),
			Mnemonic.Minsd => Double(Sse2.MinScalar),
			Mnemonic.Maxsd => Double(Sse2.MaxScalar),
			Mnemonic.Sqrtsd => Double(Sse2.SqrtScalar),
			Mnemonic.Addpd => Double(Sse2.Add),
			Mnemonic.Subpd => Double(Sse2.Subtract),
			Mnemonic.Mulpd => Double(Sse2.Multiply),
			Mnemonic.Divpd => Double(Sse2.Divide),
			Mnemonic.Minpd => Double(Sse2.Min),
			Mnemonic.Maxpd => Double(Sse2.Max),
			Mnemonic.Sqrtpd => Double((_, b) => Sse2.Sqrt(b)),
			Mnemonic.Andps or Mnemonic.Andpd => VectorIntegerInstructions.Bytes(Sse2.And),
			Mnemonic.Andnps or Mnemonic.Andnpd => VectorIntegerInstructions.Bytes(Sse2.AndNot),
			Mnemonic.Orps or Mnemonic.Orpd => VectorIntegerInstructions.Bytes(Sse2.Or),
			Mnemonic.Xorps or Mnemonic.Xorpd => VectorIntegerInstructions.Bytes(Sse2.Xor),
			Mnemonic.Comiss or Mnemonic.Ucomiss => CompareSingles,
			Mnemonic.Comisd or Mnemonic.Ucomisd => CompareDoubles,
			Mnemonic.Cmpss => (p, i) => p.SetVector(i.First, p.GetVector(i.First).AsUInt32().WithElement(0, CompareSingle(p, i).AsUInt32().GetElement(0)).AsByte()),
			Mnemonic.Cmpps => (p, i) => p.SetVector(i.First, CompareSingle(p, i).AsByte()),
			Mnemonic.Cmpsd => CompareDoubleScalar,
			Mnemonic.Cmppd => (p, i) => p.SetVector(i.First, CompareDouble(p, i).AsByte()),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindConversion(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Cvtsi2ss => (p, i) => p.SetVector(i.First, (i.Second.Size == sizeof(long)
				? Sse.X64.ConvertScalarToVector128Single(p.GetVector(i.First).AsSingle(), p.GetSigned(i.Second))
				: Sse.ConvertScalarToVector128Single(p.GetVector(i.First).AsSingle(), (int)p.GetSigned(i.Second))).AsByte()),
			Mnemonic.Cvtsi2sd => (p, i) => p.SetVector(i.First, (i.Second.Size == sizeof(long)
				? Sse2.X64.ConvertScalarToVector128Double(p.GetVector(i.First).AsDouble(), p.GetSigned(i.Second))
				: Sse2.ConvertScalarToVector128Double(p.GetVector(i.First).AsDouble(), (int)p.GetSigned(i.Second))).AsByte()),
			Mnemonic.Cvttss2si => (p, i) => SetInteger(p, i, i.First.Size == sizeof(long) ? Sse.X64.ConvertToInt64WithTruncation(p.GetVector(i.Second).AsSingle()) : Sse.ConvertToInt32WithTruncation(p.GetVector(i.Second).AsSingle())),
			Mnemonic.Cvtss2si => (p, i) => SetInteger(p, i, i.First.Size == sizeof(long) ? Sse.X64.ConvertToInt64(p.GetVector(i.Second).AsSingle()) : Sse.ConvertToInt32(p.GetVector(i.Second).AsSingle())),
			Mnemonic.Cvttsd2si => (p, i) => SetInteger(p, i, i.First.Size == sizeof(long) ? Sse2.X64.ConvertToInt64WithTruncation(p.GetVector(i.Second).AsDouble()) : Sse2.ConvertToInt32WithTruncation(p.GetVector(i.Second).AsDouble())),
			Mnemonic.Cvtsd2si => (p, i) => SetInteger(p, i, i.First.Size == sizeof(long) ? Sse2.X64.ConvertToInt64(p.GetVector(i.Second).AsDouble()) : Sse2.ConvertToInt32(p.GetVector(i.Second).AsDouble())),
			Mnemonic.Cvtss2sd => (p, i) => p.SetVector(i.First, Sse2.ConvertScalarToVector128Double(p.GetVector(i.First).AsDouble(), p.GetVector(i.Second).AsSingle()).AsByte()),
			Mnemonic.Cvtsd2ss => (p, i) => p.SetVector(i.First, Sse2.ConvertScalarToVector128Single(p.GetVector(i.First).AsSingle(), p.GetVector(i.Second).AsDouble()).AsByte()),
			Mnemonic.Cvtps2pd => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Double(p.GetVector(i.Second).AsSingle()).AsByte()),
			Mnemonic.Cvtpd2ps => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Single(p.GetVector(i.Second).AsDouble()).AsByte()),
			Mnemonic.Cvtdq2ps => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Single(p.GetVector(i.Second).AsInt32()).AsByte()),
			Mnemonic.Cvtdq2pd => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Double(p.GetVector(i.Second).AsInt32()).AsByte()),
			Mnemonic.Cvttps2dq => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Int32WithTruncation(p.GetVector(i.Second).AsSingle()).AsByte()),
			Mnemonic.Cvtps2dq => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Int32(p.GetVector(i.Second).AsSingle()).AsByte()),
			Mnemonic.Cvttpd2dq => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Int32WithTruncation(p.GetVector(i.Second).AsDouble()).AsByte()),
			Mnemonic.Cvtpd2dq => (p, i) => p.SetVector(i.First, Sse2.ConvertToVector128Int32(p.GetVector(i.Second).AsDouble()).AsByte()),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction>? FindSelection(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Unpcklps => Single(Sse.UnpackLow),
			Mnemonic.Unpckhps => Single(Sse.UnpackHigh),
			Mnemonic.Unpcklpd => Double(Sse2.UnpackLow),
			Mnemonic.Unpckhpd => Double(Sse2.UnpackHigh),
			Mnemonic.Shufps => ShuffleSingles,
			Mnemonic.Shufpd => ShuffleDoubles,
			Mnemonic.Movmskps => (p, i) => p.Set(i.First, (ulong)Sse.MoveMask(p.GetVector(i.Second).AsSingle())),
			Mnemonic.Movmskpd => (p, i) => p.Set(i.First, (ulong)Sse2.MoveMask(p.GetVector(i.Second).AsDouble())),
			_ => null,
		};
	}

	private static Action<EmulatedProcessor, MachineInstruction> Single(Func<Vector128<float>, Vector128<float>, Vector128<float>> calculate)
	{
		return (p, i) => p.SetVector(i.First, calculate.Invoke(p.GetVector(i.First).AsSingle(), p.GetVector(i.Second).AsSingle()).AsByte());
	}

	private static Action<EmulatedProcessor, MachineInstruction> Double(Func<Vector128<double>, Vector128<double>, Vector128<double>> calculate)
	{
		return (p, i) => p.SetVector(i.First, calculate.Invoke(p.GetVector(i.First).AsDouble(), p.GetVector(i.Second).AsDouble()).AsByte());
	}

	/// <summary>
	/// Moves the lowest part. Between two registers the rest of the target stays, and from the memory it becomes zero.
	/// </summary>
	private static void MoveScalar(EmulatedProcessor p, MachineInstruction i, int size)
	{
		if (i.First.Place is OperandPlace.Vector && i.Second.Place is OperandPlace.Vector)
		{
			Vector128<byte> old = p.GetVector(i.First);
			Vector128<byte> source = p.GetVector(i.Second);
			p.SetVector(i.First, size == sizeof(float)
				? old.AsUInt32().WithElement(0, source.AsUInt32().GetElement(0)).AsByte()
				: old.AsUInt64().WithElement(0, source.AsUInt64().GetElement(0)).AsByte());
			return;
		}
		p.SetVector(i.First, p.GetVector(i.Second));
	}

	/// <summary>
	/// Two instructions have the same name: one moves a number with a fraction, and one copies memory.
	/// </summary>
	private static void MoveDouble(EmulatedProcessor p, MachineInstruction i)
	{
		if (i.First.Place is OperandPlace.None)
		{
			IntegerInstructions.CopyWords(p, i);
			return;
		}
		MoveScalar(p, i, sizeof(double));
	}

	/// <summary>
	/// Moves 4 or 8 bytes between the two kinds of registers or the memory. The rest of the target becomes zero.
	/// </summary>
	private static void MoveNumber(EmulatedProcessor p, MachineInstruction i)
	{
		int size = i.Mnemonic is Mnemonic.Movd ? sizeof(uint) : sizeof(ulong);
		if (i.Second.Place is OperandPlace.Vector)
		{
			ulong value = p.GetVector(i.Second).AsUInt64().GetElement(0) & EmulatedProcessor.GetMask(size);
			if (i.First.Place is OperandPlace.Vector)
			{
				p.SetVector(i.First, Vector128.CreateScalar(value).AsByte());
			}
			else
			{
				p.Set(i.First, value);
			}
			return;
		}
		p.SetVector(i.First, Vector128.CreateScalar(p.Get(i.Second)).AsByte());
	}

	private static void MoveHalf(EmulatedProcessor p, MachineInstruction i, int half)
	{
		if (i.First.Place is OperandPlace.Vector)
		{
			p.SetVector(i.First, p.GetVector(i.First).AsUInt64().WithElement(half, p.Get(i.Second)).AsByte());
			return;
		}
		p.Set(i.First, p.GetVector(i.Second).AsUInt64().GetElement(half));
	}

	private static void SetInteger(EmulatedProcessor p, MachineInstruction i, long value)
	{
		p.Set(i.First, unchecked((ulong)value));
	}

	private static void CompareSingles(EmulatedProcessor p, MachineInstruction i)
	{
		float a = p.GetVector(i.First).AsSingle().GetElement(0);
		float b = p.GetVector(i.Second).AsSingle().GetElement(0);
		p.ComparisonListener?.Invoke(BitConverter.SingleToUInt32Bits(a), BitConverter.SingleToUInt32Bits(b), sizeof(float), true);
		SetOrder(p, a, b);
	}

	private static void CompareDoubles(EmulatedProcessor p, MachineInstruction i)
	{
		double a = p.GetVector(i.First).AsDouble().GetElement(0);
		double b = p.GetVector(i.Second).AsDouble().GetElement(0);
		p.ComparisonListener?.Invoke(BitConverter.DoubleToUInt64Bits(a), BitConverter.DoubleToUInt64Bits(b), sizeof(double), true);
		SetOrder(p, a, b);
	}

	/// <summary>
	/// Two numbers without an order set all three flags.
	/// </summary>
	private static void SetOrder(EmulatedProcessor p, double a, double b)
	{
		ProcessorFlags values = double.IsNaN(a) || double.IsNaN(b) ? ProcessorFlags.Zero | ProcessorFlags.Parity | ProcessorFlags.Carry
			: a < b ? ProcessorFlags.Carry
			: a == b ? ProcessorFlags.Zero
			: ProcessorFlags.None;
		p.SetFlags(ProcessorFlags.All, values);
	}

	private static Vector128<float> CompareSingle(EmulatedProcessor p, MachineInstruction i)
	{
		Vector128<float> a = p.GetVector(i.First).AsSingle();
		Vector128<float> b = p.GetVector(i.Second).AsSingle();
		return p.Get(i.Third) switch
		{
			0 => Sse.CompareEqual(a, b),
			1 => Sse.CompareLessThan(a, b),
			2 => Sse.CompareLessThanOrEqual(a, b),
			3 => Sse.CompareUnordered(a, b),
			4 => Sse.CompareNotEqual(a, b),
			5 => Sse.CompareNotLessThan(a, b),
			6 => Sse.CompareNotLessThanOrEqual(a, b),
			7 => Sse.CompareOrdered(a, b),
			_ => throw new NotPossibleException("a comparison of another kind", $"{i.Address:X}"),
		};
	}

	private static Vector128<double> CompareDouble(EmulatedProcessor p, MachineInstruction i)
	{
		Vector128<double> a = p.GetVector(i.First).AsDouble();
		Vector128<double> b = p.GetVector(i.Second).AsDouble();
		return p.Get(i.Third) switch
		{
			0 => Sse2.CompareEqual(a, b),
			1 => Sse2.CompareLessThan(a, b),
			2 => Sse2.CompareLessThanOrEqual(a, b),
			3 => Sse2.CompareUnordered(a, b),
			4 => Sse2.CompareNotEqual(a, b),
			5 => Sse2.CompareNotLessThan(a, b),
			6 => Sse2.CompareNotLessThanOrEqual(a, b),
			7 => Sse2.CompareOrdered(a, b),
			_ => throw new NotPossibleException("a comparison of another kind", $"{i.Address:X}"),
		};
	}

	private static void CompareDoubleScalar(EmulatedProcessor p, MachineInstruction i)
	{
		if (i.First.Place is not OperandPlace.Vector)
		{
			throw new NotPossibleException("a comparison of memory", $"{i.Address:X}");
		}
		p.SetVector(i.First, p.GetVector(i.First).AsUInt64().WithElement(0, CompareDouble(p, i).AsUInt64().GetElement(0)).AsByte());
	}

	private static void ShuffleSingles(EmulatedProcessor p, MachineInstruction i)
	{
		Vector128<uint> a = p.GetVector(i.First).AsUInt32();
		Vector128<uint> b = p.GetVector(i.Second).AsUInt32();
		int order = (int)p.Get(i.Third) & 0xFF;
		p.SetVector(i.First, Vector128.Create(a.GetElement(order & 3), a.GetElement(order >> 2 & 3), b.GetElement(order >> 4 & 3), b.GetElement(order >> 6)).AsByte());
	}

	private static void ShuffleDoubles(EmulatedProcessor p, MachineInstruction i)
	{
		int order = (int)p.Get(i.Third);
		p.SetVector(i.First, Vector128.Create(p.GetVector(i.First).AsUInt64().GetElement(order & 1), p.GetVector(i.Second).AsUInt64().GetElement(order >> 1 & 1)).AsByte());
	}
}
