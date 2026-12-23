namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Finds out which operation a word of ARM64 code is.
/// </summary>
/// <remarks>
/// This follows the encoding tables of the Arm Architecture Reference Manual from the top. A word is only classified if all of its bits have
/// the values that the tables ask for. Extensions that compilers do not use without being told, such as scalable vectors or 16-bit
/// floating-point arithmetic, are unknown. The vector classes say nothing about the operation in them, which whoever executes the
/// instruction looks up.
/// </remarks>
internal static class Arm64Decoder
{
	/// <summary>
	/// The operation of a word, or <see cref="Arm64Operation.Unknown"/>.
	/// </summary>
	public static Arm64Operation Classify(uint word)
	{
		return Get(word, 25, 4) switch
		{
			0b0000 => word >> 16 == 0 ? Arm64Operation.Trap : Arm64Operation.Unknown,
			0b1000 or 0b1001 => ClassifyImmediate(word),
			0b1010 or 0b1011 => ClassifyJump(word),
			0b0100 or 0b0110 or 0b1100 or 0b1110 => ClassifyMemory(word),
			0b0101 or 0b1101 => ClassifyRegister(word),
			0b0111 or 0b1111 => ClassifyVector(word),
			_ => Arm64Operation.Unknown,
		};
	}

	/// <summary>
	/// Some bits of a word.
	/// </summary>
	private static uint Get(uint word, int low, int count)
	{
		return (word >> low) & ((1u << count) - 1);
	}

	private static bool Has(uint word, int bit)
	{
		return ((word >> bit) & 1) != 0;
	}

	private static Arm64Operation ClassifyImmediate(uint word)
	{
		bool isWide = Has(word, 31);
		uint kind = Get(word, 29, 2);
		switch (Get(word, 23, 3))
		{
			case 0b000 or 0b001:
				return isWide ? Arm64Operation.PageAddress : Arm64Operation.Address;
			case 0b010:
				return Arm64Operation.AddImmediate;
			case 0b100 when Arm64Code.TryDecodeMask(word, out _):
				return kind switch
				{
					0 => Arm64Operation.AndImmediate,
					1 => Arm64Operation.OrImmediate,
					2 => Arm64Operation.XorImmediate,
					_ => Arm64Operation.AndFlagsImmediate,
				};
			case 0b101 when isWide || !Has(word, 22):
				return kind switch
				{
					0 => Arm64Operation.MoveInverted,
					2 => Arm64Operation.MoveZero,
					3 => Arm64Operation.MoveKeep,
					_ => Arm64Operation.Unknown,
				};
			case 0b110 when Has(word, 22) == isWide && (isWide || (!Has(word, 21) && !Has(word, 15))):
				return kind switch
				{
					0 => Arm64Operation.SignedBitfield,
					1 => Arm64Operation.InsertBitfield,
					2 => Arm64Operation.UnsignedBitfield,
					_ => Arm64Operation.Unknown,
				};
			case 0b111 when kind == 0 && Has(word, 22) == isWide && !Has(word, 21) && (isWide || !Has(word, 15)):
				return Arm64Operation.Extract;
			default:
				return Arm64Operation.Unknown;
		}
	}

	private static Arm64Operation ClassifyJump(uint word)
	{
		if (Get(word, 26, 5) == 0b00101)
		{
			return Has(word, 31) ? Arm64Operation.Call : Arm64Operation.Jump;
		}
		if (Get(word, 25, 6) == 0b011010)
		{
			return Arm64Operation.JumpIfZero;
		}
		if (Get(word, 25, 6) == 0b011011)
		{
			return Arm64Operation.JumpIfBit;
		}
		if (Get(word, 24, 8) == 0b01010100)
		{
			return Has(word, 4) ? Arm64Operation.Unknown : Arm64Operation.JumpIf;
		}
		// The register is the only thing that can differ.
		switch (word & 0xFFFFFC1F)
		{
			case 0xD61F0000:
				return Arm64Operation.JumpToRegister;
			case 0xD63F0000:
				return Arm64Operation.CallRegister;
			case 0xD65F0000:
				return Arm64Operation.Return;
		}
		switch (word & 0xFFE0001F)
		{
			case 0xD4000001:
				return Arm64Operation.SystemCall;
			case 0xD4200000:
				return Arm64Operation.Trap;
		}
		if ((word & 0xFFFFF01F) == 0xD503201F)
		{
			return IsIgnoredHint(Get(word, 5, 7)) ? Arm64Operation.Hint : Arm64Operation.Unknown;
		}
		if ((word & 0xFFFFF01F) == 0xD503301F)
		{
			return Get(word, 5, 3) is 0b100 or 0b101 ? Arm64Operation.Barrier : Arm64Operation.Unknown;
		}
		return (word & 0xFFF00000) == 0xD5300000 ? Arm64Operation.ReadSystemRegister : Arm64Operation.Unknown;
	}

	/// <summary>
	/// Whether a hint has no effect that a program could notice: <c>nop</c>, <c>yield</c>, <c>csdb</c>, <c>bti</c>, and the marks that a
	/// function puts on its own return address and removes again.
	/// </summary>
	private static bool IsIgnoredHint(uint number)
	{
		return number is 0 or 1 or 20 or 25 or 27 or 29 or 31 or 32 or 34 or 36 or 38;
	}

	private static Arm64Operation ClassifyMemory(uint word)
	{
		bool isVector = Has(word, 26);
		uint size = Get(word, 30, 2);
		switch (Get(word, 27, 3))
		{
			case 0b001 when !isVector && !Has(word, 24):
				return ClassifyExclusive(word);
			case 0b011 when !Has(word, 24):
				return size == 3
					? isVector ? Arm64Operation.Unknown : Arm64Operation.Prefetch
					: size == 2 && !isVector ? Arm64Operation.LoadSignedLiteral : Arm64Operation.LoadLiteral;
			case 0b101 when size != 3:
				bool isLoad = Has(word, 22);
				if (size == 1 && !isVector)
				{
					// The store with these bits is about memory tags, and there is no load that skips the cache.
					return isLoad && Get(word, 23, 2) != 0 ? Arm64Operation.LoadSignedPair : Arm64Operation.Unknown;
				}
				return isLoad ? Arm64Operation.LoadPair : Arm64Operation.StorePair;
			case 0b111:
				return ClassifySingle(word, isVector, size);
			default:
				return Arm64Operation.Unknown;
		}
	}

	private static Arm64Operation ClassifySingle(uint word, bool isVector, uint size)
	{
		if (!Has(word, 24))
		{
			uint form = Get(word, 10, 2);
			if (Has(word, 21))
			{
				if (form == 0)
				{
					return ClassifyAtomic(word, isVector);
				}
				// The register can only be extended from 32 or 64 bits.
				if (form != 2 || !Has(word, 14))
				{
					return Arm64Operation.Unknown;
				}
			}
			else if (form == 2)
			{
				return Arm64Operation.Unknown;
			}
		}
		uint kind = Get(word, 22, 2);
		if (isVector)
		{
			return kind >= 2 && size != 0 ? Arm64Operation.Unknown : (kind & 1) != 0 ? Arm64Operation.Load : Arm64Operation.Store;
		}
		return kind switch
		{
			0 => Arm64Operation.Store,
			1 => Arm64Operation.Load,
			2 when size == 3 => IsIndexed(word) ? Arm64Operation.Unknown : Arm64Operation.Prefetch,
			3 when size >= 2 => Arm64Operation.Unknown,
			_ => Arm64Operation.LoadSigned,
		};
	}

	/// <summary>
	/// Whether a load or store of one register also changes the register with the address.
	/// </summary>
	private static bool IsIndexed(uint word)
	{
		return !Has(word, 24) && !Has(word, 21) && Has(word, 10);
	}

	private static Arm64Operation ClassifyAtomic(uint word, bool isVector)
	{
		if (isVector)
		{
			return Arm64Operation.Unknown;
		}
		if ((word & 0x3FFFFC00) == 0x38BFC000)
		{
			return Arm64Operation.LoadAcquire;
		}
		uint kind = Get(word, 12, 3);
		return !Has(word, 15) || kind == 0 ? Arm64Operation.Atomic : Arm64Operation.Unknown;
	}

	private static Arm64Operation ClassifyExclusive(uint word)
	{
		bool isLoad = Has(word, 22);
		bool isOrdered = Has(word, 15);
		bool hasNoSecond = Get(word, 10, 5) == 31;
		bool hasNoStatus = Get(word, 16, 5) == 31;
		return (Has(word, 23), Has(word, 21)) switch
		{
			(false, false) when hasNoSecond => isLoad ? hasNoStatus ? Arm64Operation.LoadExclusive : Arm64Operation.Unknown : Arm64Operation.StoreExclusive,
			(true, false) when hasNoSecond && hasNoStatus && isOrdered => isLoad ? Arm64Operation.LoadAcquire : Arm64Operation.StoreRelease,
			(true, true) when hasNoSecond => Arm64Operation.Atomic,
			// Two registers at once.
			(false, true) when Has(word, 31) || hasNoSecond => Arm64Operation.Atomic,
			_ => Arm64Operation.Unknown,
		};
	}

	private static Arm64Operation ClassifyRegister(uint word)
	{
		bool isWide = Has(word, 31);
		if (!Has(word, 28))
		{
			// A shift by more than the width does not exist.
			bool hasValidShift = isWide || !Has(word, 15);
			if (!Has(word, 24))
			{
				return !hasValidShift ? Arm64Operation.Unknown : Get(word, 29, 2) switch
				{
					0 or 3 => Arm64Operation.And,
					1 => Arm64Operation.Or,
					_ => Arm64Operation.Xor,
				};
			}
			if (Has(word, 21))
			{
				return Get(word, 22, 2) == 0 && Get(word, 10, 3) <= 4 ? Arm64Operation.AddExtended : Arm64Operation.Unknown;
			}
			return hasValidShift && Get(word, 22, 2) != 3 ? Arm64Operation.AddShifted : Arm64Operation.Unknown;
		}
		if (Has(word, 24))
		{
			return ClassifyMultiplication(word, isWide);
		}
		switch (Get(word, 21, 3))
		{
			case 0b000 when Get(word, 10, 6) == 0:
				return Arm64Operation.AddWithCarry;
			case 0b010 when Has(word, 29) && !Has(word, 10) && !Has(word, 4):
				return Arm64Operation.CompareIf;
			case 0b100 when !Has(word, 29) && !Has(word, 11):
				return (Has(word, 30), Has(word, 10)) switch
				{
					(false, false) => Arm64Operation.Select,
					(false, true) => Arm64Operation.SelectIncrement,
					(true, false) => Arm64Operation.SelectInvert,
					(true, true) => Arm64Operation.SelectNegate,
				};
			case 0b110 when Get(word, 29, 2) == 0:
				return Get(word, 10, 6) switch
				{
					0b000010 => Arm64Operation.DivideUnsigned,
					0b000011 => Arm64Operation.DivideSigned,
					0b001000 => Arm64Operation.ShiftLeft,
					0b001001 => Arm64Operation.ShiftRight,
					0b001010 => Arm64Operation.ShiftRightSigned,
					0b001011 => Arm64Operation.RotateRight,
					_ => Arm64Operation.Unknown,
				};
			case 0b110 when Get(word, 29, 2) == 2 && Get(word, 16, 5) == 0:
				return Get(word, 10, 6) switch
				{
					0 => Arm64Operation.ReverseBits,
					1 => Arm64Operation.ReverseBytes16,
					2 => Arm64Operation.ReverseBytes32,
					3 when isWide => Arm64Operation.ReverseBytes64,
					4 => Arm64Operation.CountLeadingZeros,
					5 => Arm64Operation.CountLeadingSigns,
					_ => Arm64Operation.Unknown,
				};
			default:
				return Arm64Operation.Unknown;
		}
	}

	private static Arm64Operation ClassifyMultiplication(uint word, bool isWide)
	{
		if (Get(word, 29, 2) != 0)
		{
			return Arm64Operation.Unknown;
		}
		bool isSubtraction = Has(word, 15);
		// The upper half of a product has nothing to add, and the bits for it are all set.
		bool hasNoAddend = Get(word, 10, 5) == 31 && !isSubtraction;
		return Get(word, 21, 3) switch
		{
			0b000 => isSubtraction ? Arm64Operation.MultiplySubtract : Arm64Operation.MultiplyAdd,
			0b001 when isWide => isSubtraction ? Arm64Operation.MultiplySubtractLongSigned : Arm64Operation.MultiplyAddLongSigned,
			0b010 when isWide && hasNoAddend => Arm64Operation.MultiplyHighSigned,
			0b101 when isWide => isSubtraction ? Arm64Operation.MultiplySubtractLongUnsigned : Arm64Operation.MultiplyAddLongUnsigned,
			0b110 when isWide && hasNoAddend => Arm64Operation.MultiplyHighUnsigned,
			_ => Arm64Operation.Unknown,
		};
	}

	private static Arm64Operation ClassifyVector(uint word)
	{
		if (!Has(word, 28))
		{
			return Has(word, 31) ? Arm64Operation.Unknown : ClassifyLanes(word);
		}
		if (Has(word, 30))
		{
			return Has(word, 31) ? Arm64Operation.Unknown : ClassifyScalarLane(word);
		}
		// Only 32 and 64 bits, except for the upper half of a vector register.
		uint type = Get(word, 22, 2);
		bool isWide = Has(word, 31);
		if (Has(word, 29) || (type >= 2 && !(type == 2 && isWide)))
		{
			return Arm64Operation.Unknown;
		}
		if (Has(word, 24))
		{
			return isWide ? Arm64Operation.Unknown : Arm64Operation.FloatMultiplyAdd;
		}
		if (!Has(word, 21))
		{
			return type >= 2 || (!isWide && !Has(word, 15)) ? Arm64Operation.Unknown : Get(word, 16, 5) switch
			{
				0b00010 or 0b00011 => Arm64Operation.FloatFromFixed,
				0b11000 or 0b11001 => Arm64Operation.FloatToFixed,
				_ => Arm64Operation.Unknown,
			};
		}
		if (Get(word, 10, 6) == 0)
		{
			return ClassifyConversion(word, type, isWide);
		}
		return isWide ? Arm64Operation.Unknown : ClassifyFloat(word);
	}

	private static Arm64Operation ClassifyConversion(uint word, uint type, bool isWide)
	{
		if (type == 2)
		{
			return Get(word, 16, 5) switch
			{
				0b01110 => Arm64Operation.FloatToBitsHigh,
				0b01111 => Arm64Operation.FloatFromBitsHigh,
				_ => Arm64Operation.Unknown,
			};
		}
		return Get(word, 16, 5) switch
		{
			0b00010 or 0b00011 => Arm64Operation.FloatFromInteger,
			0b00110 when isWide == (type == 1) => Arm64Operation.FloatToBits,
			0b00111 when isWide == (type == 1) => Arm64Operation.FloatFromBits,
			0b00100 or 0b00101 => Arm64Operation.FloatToInteger,
			uint kind when (kind & 0b110) == 0 => Arm64Operation.FloatToInteger,
			_ => Arm64Operation.Unknown,
		};
	}

	private static Arm64Operation ClassifyFloat(uint word)
	{
		if (Get(word, 10, 5) == 0b10000)
		{
			uint type = Get(word, 22, 2);
			return Get(word, 15, 6) switch
			{
				0 => Arm64Operation.FloatMove,
				1 => Arm64Operation.FloatAbsolute,
				2 => Arm64Operation.FloatNegate,
				3 => Arm64Operation.FloatSquareRoot,
				4 or 5 => Get(word, 15, 2) == type ? Arm64Operation.Unknown : Arm64Operation.FloatConvert,
				>= 8 and <= 12 or 14 or 15 => Arm64Operation.FloatRound,
				_ => Arm64Operation.Unknown,
			};
		}
		if (Get(word, 10, 4) == 0b1000)
		{
			return Get(word, 14, 2) == 0 && Get(word, 0, 3) == 0 && (!Has(word, 3) || Get(word, 16, 5) == 0) ? Arm64Operation.FloatCompare : Arm64Operation.Unknown;
		}
		if (Get(word, 10, 3) == 0b100)
		{
			return Get(word, 5, 5) == 0 ? Arm64Operation.FloatMoveImmediate : Arm64Operation.Unknown;
		}
		return Get(word, 10, 2) switch
		{
			1 => Arm64Operation.FloatCompareIf,
			3 => Arm64Operation.FloatSelect,
			2 => Get(word, 12, 4) switch
			{
				0 => Arm64Operation.FloatMultiply,
				1 => Arm64Operation.FloatDivide,
				2 => Arm64Operation.FloatAdd,
				3 => Arm64Operation.FloatSubtract,
				4 => Arm64Operation.FloatMaximum,
				5 => Arm64Operation.FloatMinimum,
				6 => Arm64Operation.FloatMaximumNumber,
				7 => Arm64Operation.FloatMinimumNumber,
				8 => Arm64Operation.FloatMultiplyNegate,
				_ => Arm64Operation.Unknown,
			},
			_ => Arm64Operation.Unknown,
		};
	}

	private static Arm64Operation ClassifyLanes(uint word)
	{
		if (Has(word, 24))
		{
			if (!Has(word, 10))
			{
				return Arm64Operation.VectorByElement;
			}
			return Has(word, 23) ? Arm64Operation.Unknown
				: Get(word, 19, 4) != 0 ? Arm64Operation.VectorShift
				: Has(word, 11) ? Arm64Operation.Unknown
				: Arm64Operation.VectorImmediate;
		}
		if (Has(word, 21))
		{
			return Has(word, 10) ? Arm64Operation.VectorThreeSame
				: !Has(word, 11) ? Arm64Operation.VectorThreeDifferent
				: Get(word, 17, 4) switch
				{
					0b0000 => Arm64Operation.VectorTwoMisc,
					0b1000 => Arm64Operation.VectorAcrossLanes,
					_ => Arm64Operation.Unknown,
				};
		}
		if (Has(word, 15))
		{
			return Arm64Operation.Unknown;
		}
		bool hasNoSize = Get(word, 22, 2) == 0;
		if (Has(word, 10))
		{
			return hasNoSize ? Arm64Operation.VectorCopy : Arm64Operation.Unknown;
		}
		if (Has(word, 29))
		{
			// A register of 64 bits has only eight bytes to start from.
			return hasNoSize && (Has(word, 30) || !Has(word, 14)) ? Arm64Operation.VectorExtract : Arm64Operation.Unknown;
		}
		return Has(word, 11) && Get(word, 12, 2) != 0 ? Arm64Operation.VectorPermute : Arm64Operation.Unknown;
	}

	private static Arm64Operation ClassifyScalarLane(uint word)
	{
		if (Has(word, 24))
		{
			return !Has(word, 10) ? Arm64Operation.ScalarByElement
				: !Has(word, 23) && Get(word, 19, 4) != 0 ? Arm64Operation.ScalarShift
				: Arm64Operation.Unknown;
		}
		if (Has(word, 21))
		{
			return Has(word, 10) ? Arm64Operation.ScalarThreeSame
				: !Has(word, 11) ? Arm64Operation.Unknown
				: Get(word, 17, 4) switch
				{
					0b0000 => Arm64Operation.ScalarTwoMisc,
					0b1000 => Arm64Operation.ScalarPairwise,
					_ => Arm64Operation.Unknown,
				};
		}
		return Get(word, 22, 2) == 0 && !Has(word, 29) && Get(word, 10, 6) == 1 ? Arm64Operation.ScalarCopy : Arm64Operation.Unknown;
	}
}
