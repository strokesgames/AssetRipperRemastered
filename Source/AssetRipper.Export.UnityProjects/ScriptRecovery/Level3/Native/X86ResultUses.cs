using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using Iced.Intel;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What instructions of x86-64 do with the registers in which functions return something.
/// </summary>
internal static class X86ResultUses
{
	/// <summary>
	/// The widths that were found from the names of instructions, because making a name takes longer than everything else.
	/// </summary>
	private static readonly ConcurrentDictionary<Mnemonic, int> FloatWidths = new();

	/// <summary>
	/// How an instruction uses the result of a call, or null if it does not read it or only copies it.
	/// </summary>
	/// <param name="informationFactory">Knows the registers of the instruction.</param>
	/// <param name="instruction">The instruction.</param>
	public static ResultUse? Find(InstructionInfoFactory informationFactory, in Instruction instruction)
	{
		foreach (UsedRegister used in informationFactory.GetInfo(instruction).GetUsedRegisters())
		{
			if (used.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.ReadWrite or OpAccess.ReadCondWrite))
			{
				continue;
			}
			if (used.Register is Register.XMM0)
			{
				return new ResultUse(GetFloatWidth(instruction.Mnemonic), true, null);
			}
			if (used.Register is Register.AL or Register.AX or Register.EAX or Register.RAX)
			{
				// Clang copies 32 bits even if only some of them have a meaning.
				bool isCopy = instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Register && used.Register is Register.EAX;
				return isCopy ? null : new ResultUse(used.Register.GetSize() * 8, false, instruction.Mnemonic switch
				{
					Mnemonic.Movsx or Mnemonic.Movsxd or Mnemonic.Cdqe or Mnemonic.Cwde => true,
					Mnemonic.Movzx => false,
					_ => null,
				});
			}
		}
		return null;
	}

	/// <summary>
	/// The size of the number that an instruction reads, or zero if it could be any.
	/// </summary>
	private static int GetFloatWidth(Mnemonic mnemonic)
	{
		return FloatWidths.TryGetValue(mnemonic, out int width) ? width : FloatWidths.GetOrAdd(mnemonic, FindFloatWidth(mnemonic.ToString()));
	}

	private static int FindFloatWidth(string name)
	{
		if (name.StartsWith("Cvt", StringComparison.Ordinal))
		{
			// The type that a conversion reads comes first.
			return name.StartsWith("Cvtss", StringComparison.Ordinal) || name.StartsWith("Cvttss", StringComparison.Ordinal) ? 32
				: name.StartsWith("Cvtsd", StringComparison.Ordinal) || name.StartsWith("Cvttsd", StringComparison.Ordinal) ? 64
				: 0;
		}
		return name.EndsWith("ss", StringComparison.OrdinalIgnoreCase) ? 32 : name.EndsWith("sd", StringComparison.OrdinalIgnoreCase) ? 64 : 0;
	}
}
