using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The largest constant that <see cref="SplitIndexOffset"/> moves out of a dynamic index.
	/// </summary>
	private const int MaxFoldedIndexOffset = 4096;

	/// <summary>
	/// The number of additions, bitcasts and copies <see cref="SplitIndexOffset"/> looks through.
	/// </summary>
	private const int MaxFoldedIndexDepth = 8;

	/// <summary>
	/// Splits a dynamic array index of the form <c>i + c</c>, with a constant <c>c</c>, into the dynamic part <c>i</c> and
	/// <c>c</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// HLSLcc stores a matrix array in a uniform block as an array of vec4 and reads row <c>r</c> of matrix <c>i</c> as
	/// <c>m[i * 4 + r]</c>, so glslang adds the row to the dynamic index. FXC keeps the two apart (<c>cb[r0.x + 1]</c>), and
	/// the constant buffer naming relies on that: it divides the dynamic part by the rows of a matrix to get the element and
	/// takes the static part as the row. Left in the dynamic part, the row is lost, and every row of the matrix reads the
	/// first one; this is how cascaded shadow coordinates (<c>_MainLightWorldToShadow[cascadeIndex]</c>) came out wrong.
	/// </para>
	/// <para>
	/// Only a dynamic part that cannot change before the access is used: a value computed once, an input or a constant buffer
	/// read. A load that reads a variable in place could see a later store.
	/// </para>
	/// </remarks>
	/// <param name="index">The id of the dynamic index.</param>
	/// <returns>The id of the dynamic part, and the constant, which is 0 when nothing was split off.</returns>
	private (uint Index, int Constant) SplitIndexOffset(uint index)
	{
		uint current = index;
		int constant = 0;
		for (int depth = 0; depth < MaxFoldedIndexDepth; depth++)
		{
			if (!module.Definitions.TryGetValue(current, out SpirvInstruction? definition) || !IsScalarInteger(definition))
			{
				break;
			}
			uint next;
			int addend;
			if (definition.Op == SpirvOp.IAdd && TryGetIndexConstant(definition[3], out addend))
			{
				next = definition[2];
			}
			else if (definition.Op == SpirvOp.IAdd && TryGetIndexConstant(definition[2], out addend))
			{
				next = definition[3];
			}
			else if (definition.Op is SpirvOp.Bitcast or SpirvOp.CopyObject && module.GetValueType(definition[2]) is { } sourceType
				&& sourceType.Kind == SpirvTypeKind.Int && sourceType.Width == 32)
			{
				next = definition[2];
				addend = 0;
			}
			else
			{
				break;
			}
			if (addend < 0 || constant > MaxFoldedIndexOffset - addend || !IsStableIndex(next))
			{
				break;
			}
			constant += addend;
			current = next;
		}
		return constant == 0 ? (index, 0) : (current, constant);
	}

	/// <summary>
	/// Whether an instruction produces a 32-bit integer scalar.
	/// </summary>
	private bool IsScalarInteger(SpirvInstruction definition)
	{
		if (!SpirvOpInfo.HasResultType(definition.Op) || definition.OperandCount < 2)
		{
			return false;
		}
		SpirvType type = module.GetType(definition[0]);
		return type.Kind == SpirvTypeKind.Int && type.Width == 32;
	}

	/// <summary>
	/// Reads a small non-negative integer constant. Specialization constants are left alone, because their value can change.
	/// </summary>
	private bool TryGetIndexConstant(uint id, out int value)
	{
		if (module.Definitions.TryGetValue(id, out SpirvInstruction? definition) && definition.Op == SpirvOp.Constant
			&& module.TryGetConstantValue(id, out uint bits) && bits <= MaxFoldedIndexOffset)
		{
			value = (int)bits;
			return true;
		}
		value = 0;
		return false;
	}

	/// <summary>
	/// Whether the value of <paramref name="id"/> has been converted and keeps its value until a later instruction reads it.
	/// </summary>
	private bool IsStableIndex(uint id)
	{
		if (aliasLoads.Contains(id) || !values.TryGetValue(id, out SpirvValue? value) || value.Operand is not { } operand)
		{
			return false;
		}
		return operand.OperandType switch
		{
			UsilOperandType.ImmediateInt or UsilOperandType.InputRegister => true,
			UsilOperandType.ConstantBuffer => operand.ArrayRelative is null,
			UsilOperandType.TempRegister => !variableRegisters.Contains(operand.RegisterIndex),
			_ => false,
		};
	}
}
