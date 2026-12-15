namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Pattern matching helpers for USIL passes.
/// </summary>
internal static class UsilOptimizerUtil
{
	/// <summary>
	/// Whether the instructions from <paramref name="startIndex"/> have exactly the types <paramref name="instTypes"/>.
	/// </summary>
	public static bool DoOpcodesMatch(List<UsilInstruction> insts, int startIndex, UsilInstructionType[] instTypes)
	{
		if (startIndex + instTypes.Length > insts.Count)
		{
			return false;
		}

		for (int i = 0; i < instTypes.Length; i++)
		{
			if (insts[startIndex + i].InstructionType != instTypes[i])
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether the operand's mask equals <paramref name="mask"/>.
	/// </summary>
	public static bool DoMasksMatch(UsilOperand operand, int[] mask)
	{
		return operand.Mask.AsSpan().SequenceEqual(mask);
	}
}
