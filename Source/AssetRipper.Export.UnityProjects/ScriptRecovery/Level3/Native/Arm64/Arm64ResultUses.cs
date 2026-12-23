using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// What ARM64 instructions do with the registers in which functions return something, which are the first ones of both kinds.
/// </summary>
internal static class Arm64ResultUses
{
	/// <summary>
	/// How an instruction uses the result of a call, or null if it does not read it, only copies it, or is not one of the usual ones.
	/// </summary>
	public static ResultUse? Find(in Arm64Code code)
	{
		switch (code.Operation)
		{
			case Arm64Operation.JumpIfZero when code.Rd == 0:
				return CreateNumber(code.Width);
			case Arm64Operation.JumpIfBit when code.Rd == 0 && !code.Has(31) && code.Get(19, 5) == 0:
				// Only the lowest bit of a boolean is certain.
				return CreateNumber(8);
			case Arm64Operation.SignedBitfield or Arm64Operation.UnsignedBitfield when code.Rn == 0 && code.Get(16, 6) == 0 && code.Get(10, 6) is 7 or 15 or 31:
				bool isSigned = code.Operation is Arm64Operation.SignedBitfield;
				return new ResultUse(code.Get(10, 6) + 1, false, isSigned);
			case Arm64Operation.AndImmediate or Arm64Operation.AndFlagsImmediate when code.Rn == 0:
				return code.Mask switch
				{
					0x0000000100000001 when !code.Is64Bit => CreateNumber(8),
					0x000000FF000000FF when !code.Is64Bit => new ResultUse(8, false, false),
					0x0000FFFF0000FFFF when !code.Is64Bit => new ResultUse(16, false, false),
					_ => CreateNumber(code.Width),
				};
			case Arm64Operation.Store or Arm64Operation.StorePair when IsStored(code):
				return code.IsVectorAccess ? new ResultUse(code.AccessSize * 8, true, null) : CreateNumber(code.AccessSize * 8);
			case Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.LoadPair or Arm64Operation.LoadSignedPair or Arm64Operation.Store or Arm64Operation.StorePair when code.Rn == 0:
				return CreateNumber(64);
			case Arm64Operation.Or when code.Rn == Arm64Code.StackPointerOrZero && code.Rm == 0:
				// This is a copy. One of 32 bits can also be meant for fewer.
				return code.Is64Bit ? CreateNumber(64) : null;
			case (>= Arm64Operation.And and <= Arm64Operation.RotateRight) or Arm64Operation.AddImmediate or Arm64Operation.OrImmediate or Arm64Operation.XorImmediate when code.Rn == 0:
				return CreateNumber(code.Width);
			case (>= Arm64Operation.And and <= Arm64Operation.AddShifted) or (>= Arm64Operation.Select and <= Arm64Operation.RotateRight) when code.Rm == 0:
				return CreateNumber(code.Width);
			case Arm64Operation.FloatMove when code.Rn == 0:
				return new ResultUse(code.FloatWidth, true, null);
			case Arm64Operation.FloatCompare or Arm64Operation.FloatSelect or (>= Arm64Operation.FloatAdd and <= Arm64Operation.FloatMinimumNumber) when code.Rn == 0 || code.Rm == 0:
			case Arm64Operation.FloatAbsolute or Arm64Operation.FloatNegate or Arm64Operation.FloatSquareRoot or Arm64Operation.FloatConvert or Arm64Operation.FloatToInteger when code.Rn == 0:
				return new ResultUse(code.FloatWidth, true, null);
			default:
				return null;
		}
	}

	private static bool IsStored(in Arm64Code code)
	{
		return code.Rd == 0 || (code.Operation is Arm64Operation.StorePair && code.Ra == 0);
	}

	private static ResultUse CreateNumber(int width)
	{
		return new ResultUse(width, false, null);
	}
}
