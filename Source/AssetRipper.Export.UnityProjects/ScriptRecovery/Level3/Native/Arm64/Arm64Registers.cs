using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Which registers an ARM64 instruction changes.
/// </summary>
internal static class Arm64Registers
{
	/// <summary>
	/// The registers that an instruction changes. Nothing is known about an <see cref="Arm64Operation.Unknown"/> one, and what a called
	/// function does is not said.
	/// </summary>
	public static IEnumerable<NativeRegister> GetWritten(Arm64Code code)
	{
		switch (code.Operation)
		{
			case Arm64Operation.Unknown or Arm64Operation.Jump or Arm64Operation.JumpIf or Arm64Operation.JumpIfZero or Arm64Operation.JumpIfBit
				or Arm64Operation.JumpToRegister or Arm64Operation.Return or Arm64Operation.Trap or Arm64Operation.SystemCall
				or Arm64Operation.Hint or Arm64Operation.Prefetch or Arm64Operation.Barrier
				or Arm64Operation.CompareIf or Arm64Operation.FloatCompare or Arm64Operation.FloatCompareIf or Arm64Operation.StoreRelease:
				yield break;
			case Arm64Operation.Call or Arm64Operation.CallRegister:
				yield return RegisterFile.Arm64.ReturnAddress!.Value;
				yield break;
			case Arm64Operation.Store or Arm64Operation.StorePair or Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.LoadPair or Arm64Operation.LoadSignedPair:
				if (code.Addressing is Arm64Addressing.PreIndexed or Arm64Addressing.PostIndexed)
				{
					yield return NativeRegister.General(code.Rn);
				}
				if (code.Operation is Arm64Operation.Store or Arm64Operation.StorePair)
				{
					yield break;
				}
				if (Get(code.IsVectorAccess, code.Rd) is { } first)
				{
					yield return first;
				}
				if (code.Operation is Arm64Operation.LoadPair or Arm64Operation.LoadSignedPair && Get(code.IsVectorAccess, code.Ra) is { } second)
				{
					yield return second;
				}
				yield break;
			case Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral:
				if (Get(code.IsVectorAccess, code.Rd) is { } literal)
				{
					yield return literal;
				}
				yield break;
			case Arm64Operation.StoreExclusive or Arm64Operation.Atomic:
				// One of the two gets the old value or whether the store took place.
				if (Get(false, code.Rm) is { } status)
				{
					yield return status;
				}
				if (code.Operation is Arm64Operation.Atomic && Get(false, code.Rd) is { } old)
				{
					yield return old;
				}
				yield break;
			case Arm64Operation.AddImmediate or Arm64Operation.AddExtended or Arm64Operation.AndImmediate or Arm64Operation.OrImmediate or Arm64Operation.XorImmediate:
				// Those with flags never change the stack pointer.
				bool hasFlags = code.Operation is Arm64Operation.AddImmediate or Arm64Operation.AddExtended && code.Has(29);
				if (!hasFlags || code.Rd != Arm64Code.StackPointerOrZero)
				{
					yield return NativeRegister.General(code.Rd);
				}
				yield break;
			case Arm64Operation.VectorCopy when !code.Has(29) && code.Get(11, 4) is 0b0101 or 0b0111:
			case Arm64Operation.FloatToBits or Arm64Operation.FloatToBitsHigh or Arm64Operation.FloatToInteger or Arm64Operation.FloatToFixed:
				if (Get(false, code.Rd) is { } general)
				{
					yield return general;
				}
				yield break;
			default:
				if (Get(code.Operation >= Arm64Operation.FloatMove, code.Rd) is { } target)
				{
					yield return target;
				}
				yield break;
		}
	}

	/// <summary>
	/// The numbers of the general registers that an instruction reads, or null if that has not been written down for it.
	/// </summary>
	public static IEnumerable<int>? FindRead(Arm64Code code)
	{
		IEnumerable<int>? read = code.Operation switch
		{
			Arm64Operation.Address or Arm64Operation.PageAddress or Arm64Operation.MoveZero or Arm64Operation.MoveInverted
				or Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral
				or Arm64Operation.Jump or Arm64Operation.JumpIf or Arm64Operation.Call
				or Arm64Operation.Hint or Arm64Operation.Barrier or Arm64Operation.ReadSystemRegister or Arm64Operation.Trap => [],
			Arm64Operation.JumpIfZero or Arm64Operation.JumpIfBit => [code.Rd],
			Arm64Operation.JumpToRegister or Arm64Operation.CallRegister or Arm64Operation.Return => [code.Rn],
			Arm64Operation.Load or Arm64Operation.LoadSigned => code.Addressing is Arm64Addressing.Register ? [code.Rn, code.Rm] : [code.Rn],
			Arm64Operation.LoadPair or Arm64Operation.LoadSignedPair => [code.Rn],
			Arm64Operation.Store => [code.Rn, .. code.IsVectorAccess ? (int[])[] : [code.Rd], .. code.Addressing is Arm64Addressing.Register ? (int[])[code.Rm] : []],
			Arm64Operation.StorePair => code.IsVectorAccess ? [code.Rn] : [code.Rn, code.Rd, code.Ra],
			Arm64Operation.AddImmediate or Arm64Operation.AndImmediate or Arm64Operation.OrImmediate or Arm64Operation.XorImmediate or Arm64Operation.AndFlagsImmediate
				or Arm64Operation.SignedBitfield or Arm64Operation.UnsignedBitfield => [code.Rn],
			Arm64Operation.And or Arm64Operation.Or or Arm64Operation.Xor or Arm64Operation.AddShifted or Arm64Operation.AddExtended
				or Arm64Operation.Select or Arm64Operation.SelectIncrement or Arm64Operation.SelectInvert or Arm64Operation.SelectNegate => [code.Rn, code.Rm],
			Arm64Operation.FloatFromBits or Arm64Operation.FloatFromBitsHigh or Arm64Operation.FloatFromInteger or Arm64Operation.FloatFromFixed or Arm64Operation.VectorCopy => [code.Rn],
			>= Arm64Operation.FloatMove => [],
			_ => null,
		};
		return read?.Where(r => r != Arm64Code.StackPointerOrZero);
	}

	/// <summary>
	/// All numbers in an instruction that can be those of general registers which it reads.
	/// </summary>
	public static IEnumerable<int> GetNamed(Arm64Code code)
	{
		return new[] { code.Rd, code.Rn, code.Ra, code.Rm }.Where(r => r != Arm64Code.StackPointerOrZero);
	}

	private static NativeRegister? Get(bool isVector, int number)
	{
		return isVector ? NativeRegister.Vector(number) : number == Arm64Code.StackPointerOrZero ? null : NativeRegister.General(number);
	}
}
