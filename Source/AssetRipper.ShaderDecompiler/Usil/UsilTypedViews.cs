namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Declares the typed unordered access views of a program with the component count their uses show.
/// </summary>
/// <remarks>
/// Typed views are textures and typed buffers, such as <c>RWTexture2D&lt;float&gt;</c> or <c>RWBuffer&lt;uint&gt;</c>; raw and
/// structured views have no component count.
/// </remarks>
internal static class UsilTypedViews
{
	/// <summary>
	/// Whether <paramref name="view"/> is a typed view.
	/// </summary>
	public static bool IsTyped(UsilResource view)
	{
		return view.Type is not (UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer);
	}

	/// <summary>
	/// The number of components a typed store writes: the lanes up to the last one that differs from the first.
	/// </summary>
	/// <remarks>
	/// A typed store always writes four lanes, and the compiler pads a value with fewer components by repeating its first one:
	/// <c>r0.xxxx</c> for one component, <c>r0.xyxx</c> for two and <c>r0.xyzx</c> for three.
	/// </remarks>
	/// <param name="lanes">The source lane of each of the four stored lanes, or the bits of the four constant components.</param>
	public static int GetStoredComponentCount(IReadOnlyList<int> lanes)
	{
		int count = lanes.Count;
		while (count > 1 && lanes[count - 1] == lanes[0])
		{
			count--;
		}
		return count;
	}

	/// <summary>
	/// Declares the typed view of register <paramref name="register"/> with <paramref name="count"/> components and makes its
	/// stores write only those lanes.
	/// </summary>
	/// <remarks>
	/// The stores keep their value, because the compiler pads it into four lanes the way the original was padded.
	/// </remarks>
	public static void SetComponentCount(UShaderProgram program, int register, int count)
	{
		if (count is < 1 or >= 4 || !program.Uavs.TryGetValue(register, out UsilResource? view) || !IsTyped(view) || !view.ElementType.EndsWith('4'))
		{
			return;
		}
		string baseType = view.ElementType[..^1];
		program.Uavs[register] = view with { ElementType = count == 1 ? baseType : $"{baseType}{count}" };
		foreach (UsilInstruction instruction in program.Instructions)
		{
			if (instruction.InstructionType != UsilInstructionType.StoreUavTyped
				|| instruction.SrcOperands[0].OperandType != UsilOperandType.UavRegister
				|| instruction.SrcOperands[0].RegisterIndex != register)
			{
				continue;
			}
			UsilOperand value = instruction.SrcOperands[2];
			if (value.IsImmediate)
			{
				if (value.OperandType == UsilOperandType.ImmediateInt)
				{
					value.ImmInt = value.ImmInt[..Math.Min(count, value.ImmInt.Length)];
				}
				else
				{
					value.ImmFloat = value.ImmFloat[..Math.Min(count, value.ImmFloat.Length)];
				}
			}
			value.Mask = value.Mask[..Math.Min(count, value.Mask.Length)];
		}
	}
}
