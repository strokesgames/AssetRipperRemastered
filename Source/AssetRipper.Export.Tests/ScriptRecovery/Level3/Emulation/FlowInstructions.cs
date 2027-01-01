using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The instructions that decide what runs next, those that depend on a condition, and those that move the stack.
/// </summary>
internal static class FlowInstructions
{
	/// <summary>
	/// What every program starts with: round to the next number, keep the smallest numbers, and never stop because of a result.
	/// </summary>
	private const uint UsualRounding = 0x1F80;

	/// <summary>
	/// The marks that calculations leave behind. They change nothing.
	/// </summary>
	private const uint CalculationMarks = 0x3F;

	/// <summary>
	/// Finds the code for an instruction, or null if this class does not know it.
	/// </summary>
	public static Action<EmulatedProcessor, MachineInstruction>? Find(Mnemonic mnemonic)
	{
		switch (mnemonic)
		{
			case Mnemonic.Jmp:
				return (p, i) => p.Position = p.Get(i.First);
			case Mnemonic.Call:
				return Call;
			case Mnemonic.Ret:
				return Return;
			case Mnemonic.Push:
				return (p, i) => p.Push(unchecked((ulong)p.GetSigned(i.First)));
			case Mnemonic.Pop:
				return (p, i) => p.Set(i.First, p.Pop());
			case Mnemonic.Leave:
				return Leave;
			case Mnemonic.Nop or Mnemonic.Pause or Mnemonic.Endbr64 or Mnemonic.Prefetcht0 or Mnemonic.Prefetcht1 or Mnemonic.Prefetcht2 or Mnemonic.Prefetchnta or Mnemonic.Mfence or Mnemonic.Lfence or Mnemonic.Sfence or Mnemonic.Cld:
				return (_, _) => { };
			case Mnemonic.Stmxcsr:
				return (p, i) => p.Set(i.First, UsualRounding);
			case Mnemonic.Ldmxcsr:
				return SetRounding;
			case Mnemonic.Int3 or Mnemonic.Ud2:
				return (_, i) => throw new NotPossibleException("code that nobody wants to reach", $"{i.Address:X}");
		}
		string name = mnemonic.ToString();
		if (name.StartsWith("Set", StringComparison.Ordinal))
		{
			return (p, i) => p.Set(i.First, p.Is(i.Condition) ? 1UL : 0);
		}
		if (name.StartsWith("Cmov", StringComparison.Ordinal))
		{
			// A move of 4 bytes always clears the upper half, whether the condition is true or not.
			return (p, i) => p.Set(i.First, p.Is(i.Condition) ? p.Get(i.Second) : p.Get(i.First));
		}
		if (mnemonic is Mnemonic.Jcxz or Mnemonic.Jecxz or Mnemonic.Jrcxz)
		{
			return null;
		}
		if (name[0] == 'J')
		{
			return Jump;
		}
		return null;
	}

	private static void SetRounding(EmulatedProcessor p, MachineInstruction i)
	{
		if ((p.Get(i.First) & ~(ulong)CalculationMarks) != UsualRounding)
		{
			throw new NotPossibleException("other rules for rounding");
		}
	}

	private static void Jump(EmulatedProcessor p, MachineInstruction i)
	{
		if (p.Is(i.Condition))
		{
			p.Position = p.Get(i.First);
		}
	}

	private static void Call(EmulatedProcessor p, MachineInstruction i)
	{
		ulong target = p.Get(i.First);
		p.Push(i.Next);
		p.Position = target;
	}

	private static void Return(EmulatedProcessor p, MachineInstruction i)
	{
		p.Position = p.Pop();
		if (i.First.Place is OperandPlace.Constant)
		{
			p.Registers[EmulatedProcessor.Rsp] += i.First.Value;
		}
	}

	private static void Leave(EmulatedProcessor p, MachineInstruction i)
	{
		const int Rbp = 5;
		p.Registers[EmulatedProcessor.Rsp] = p.Registers[Rbp];
		p.Registers[Rbp] = p.Pop();
	}
}
