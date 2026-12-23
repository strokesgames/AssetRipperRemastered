using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The instructions that move registers to and from memory.
/// </summary>
internal static class Arm64MemorySemantics
{
	private const int AddressWidth = 64;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(Arm64Machine machine, in Arm64Code code)
	{
		switch (code.Operation)
		{
			case Arm64Operation.Hint or Arm64Operation.Prefetch:
				return true;
			case Arm64Operation.LoadLiteral or Arm64Operation.LoadSignedLiteral:
				Write(machine, code, code.Rd, machine.Load(machine.CreateImageAddress(code.Target), code.AccessSize * 8));
				return true;
			case Arm64Operation.Load or Arm64Operation.LoadSigned:
				Term value = machine.Load(FindAddress(machine, code, out Term? changed), code.AccessSize * 8);
				ChangeAddress(machine, code, changed);
				Write(machine, code, code.Rd, value);
				return true;
			case Arm64Operation.Store:
				machine.Store(FindAddress(machine, code, out Term? moved), Read(machine, code, code.Rd));
				ChangeAddress(machine, code, moved);
				return true;
			case Arm64Operation.LoadPair or Arm64Operation.LoadSignedPair:
				LoadPair(machine, code);
				return true;
			case Arm64Operation.StorePair:
				StorePair(machine, code);
				return true;
			default:
				return false;
		}
	}

	private static void LoadPair(Arm64Machine machine, in Arm64Code code)
	{
		Term address = FindAddress(machine, code, out Term? changed);
		// The first register can be the one with the address, so both values are read first.
		Term first = machine.Load(address, code.AccessSize * 8);
		Term second = machine.Load(GetNext(machine.Terms, address, code.AccessSize), code.AccessSize * 8);
		ChangeAddress(machine, code, changed);
		Write(machine, code, code.Rd, first);
		Write(machine, code, code.Ra, second);
	}

	private static void StorePair(Arm64Machine machine, in Arm64Code code)
	{
		Term address = FindAddress(machine, code, out Term? changed);
		Term first = Read(machine, code, code.Rd);
		Term second = Read(machine, code, code.Ra);
		machine.Store(address, first);
		machine.Store(GetNext(machine.Terms, address, code.AccessSize), second);
		ChangeAddress(machine, code, changed);
	}

	/// <summary>
	/// The address that a load or a store uses.
	/// </summary>
	/// <param name="machine">The registers.</param>
	/// <param name="code">The instruction.</param>
	/// <param name="changed">What the register with the address holds afterwards, or null if it does not change.</param>
	private static Term FindAddress(Arm64Machine machine, in Arm64Code code, out Term? changed)
	{
		TermFactory terms = machine.Terms;
		Term start = machine.ReadGeneralOrStack(code.Rn, AddressWidth);
		changed = null;
		switch (code.Addressing)
		{
			case Arm64Addressing.Register:
				Term index = Arm64IntegerSemantics.Extend(machine, code.Rm, code.Extension, AddressWidth);
				return terms.Add(start, terms.Scale(index, (UInt128)(1u << code.IndexShift)));
			case Arm64Addressing.PreIndexed:
				changed = terms.Add(start, terms.SignedConstant(code.Offset, AddressWidth));
				return changed;
			case Arm64Addressing.PostIndexed:
				changed = terms.Add(start, terms.SignedConstant(code.Offset, AddressWidth));
				return start;
			default:
				return terms.Add(start, terms.SignedConstant(code.Offset, AddressWidth));
		}
	}

	private static void ChangeAddress(Arm64Machine machine, in Arm64Code code, Term? changed)
	{
		if (changed is not null)
		{
			machine.WriteGeneralOrStack(code.Rn, changed);
		}
	}

	private static Term GetNext(TermFactory terms, Term address, int size)
	{
		return terms.Add(address, terms.Constant((UInt128)size, AddressWidth));
	}

	private static Term Read(Arm64Machine machine, in Arm64Code code, int register)
	{
		int width = code.AccessSize * 8;
		return code.IsVectorAccess ? machine.ReadVector(register, width) : machine.ReadGeneral(register, width);
	}

	private static void Write(Arm64Machine machine, in Arm64Code code, int register, Term value)
	{
		if (code.IsVectorAccess)
		{
			machine.WriteVector(register, value);
			return;
		}
		bool isSigned = code.Operation is Arm64Operation.LoadSigned or Arm64Operation.LoadSignedPair or Arm64Operation.LoadSignedLiteral;
		machine.WriteGeneral(register, isSigned ? machine.Terms.SignExtend(value, code.SignedLoadWidth) : value);
	}
}
