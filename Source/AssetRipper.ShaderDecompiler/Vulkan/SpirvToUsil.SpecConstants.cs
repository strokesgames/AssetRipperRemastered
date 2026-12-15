using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// Evaluates an OpSpecConstantOp with the default values of the specialization constants it reads, as the program runs
	/// when the application does not specialize it.
	/// </summary>
	/// <remarks>
	/// The integer, bool and composite operations that the specification allows on specialization constants of shaders are
	/// evaluated; any other operation stops the conversion with a reason, as an unknown constant would.
	/// </remarks>
	/// <exception cref="SpirvException">The operation cannot be evaluated.</exception>
	private SpirvValue FoldSpecConstantOp(SpirvInstruction definition)
	{
		EnsureStack();
		SpirvType type = GetResultType(definition);
		SpirvOp op = (SpirvOp)definition[2];
		switch (op)
		{
			case SpirvOp.CompositeExtract:
				{
					SpirvValue value = GetValue(definition[3]);
					for (int i = 4; i < definition.OperandCount; i++)
					{
						int index = (int)definition[i];
						if (value.Elements is { } elements && index < elements.Length)
						{
							value = elements[index];
						}
						else if (value.Operand is { IsImmediate: true } operand && index < operand.GetValueCount() && i == definition.OperandCount - 1)
						{
							value = Immediate([GetImmediateBits(operand)[index]], value.Kind);
						}
						else
						{
							throw new SpirvException($"A specialization constant extract index {index} is out of range.");
						}
					}
					return value;
				}
			case SpirvOp.VectorShuffle:
				{
					uint[] first = ConstantBits(definition[3]);
					uint[] second = ConstantBits(definition[4]);
					uint[] result = new uint[definition.OperandCount - 5];
					for (int i = 0; i < result.Length; i++)
					{
						uint component = definition[5 + i];
						result[i] = component == uint.MaxValue ? 0 : component < first.Length ? first[component] : second[component - first.Length];
					}
					return Immediate(result, GetKind(type));
				}
			case SpirvOp.Select:
				{
					uint[] condition = ConstantBits(definition[3]);
					uint[] whenTrue = ConstantBits(definition[4]);
					uint[] whenFalse = ConstantBits(definition[5]);
					return Immediate(whenTrue.Select((t, i) => condition[Math.Min(i, condition.Length - 1)] != 0 ? t : whenFalse[i]).ToArray(), GetKind(type));
				}
		}

		uint[] a = ConstantBits(definition[3]);
		uint[] b = definition.OperandCount > 4 ? ConstantBits(definition[4]) : a;
		bool boolean = GetScalarType(type).Kind == SpirvTypeKind.Bool;
		uint[] bits = new uint[Math.Max(a.Length, 1)];
		for (int i = 0; i < bits.Length; i++)
		{
			uint x = a[i];
			uint y = b[Math.Min(i, b.Length - 1)];
			int sx = unchecked((int)x);
			int sy = unchecked((int)y);
			uint value = op switch
			{
				SpirvOp.SConvert or SpirvOp.UConvert => x,
				SpirvOp.SNegate => unchecked((uint)-sx),
				SpirvOp.Not => ~x,
				SpirvOp.IAdd => unchecked(x + y),
				SpirvOp.ISub => unchecked(x - y),
				SpirvOp.IMul => unchecked(x * y),
				SpirvOp.UDiv => y == 0 ? 0 : x / y,
				SpirvOp.SDiv => sy == 0 || (sx == int.MinValue && sy == -1) ? 0 : unchecked((uint)(sx / sy)),
				SpirvOp.UMod => y == 0 ? 0 : x % y,
				SpirvOp.SRem => sy == 0 || sy == -1 ? 0 : unchecked((uint)(sx % sy)),
				SpirvOp.SMod => sy == 0 || sy == -1 ? 0 : unchecked((uint)(((sx % sy) + sy) % sy)),
				SpirvOp.ShiftRightLogical => x >> (int)(y & 31),
				SpirvOp.ShiftRightArithmetic => unchecked((uint)(sx >> (int)(y & 31))),
				SpirvOp.ShiftLeftLogical => x << (int)(y & 31),
				SpirvOp.BitwiseOr or SpirvOp.LogicalOr => x | y,
				SpirvOp.BitwiseXor => x ^ y,
				SpirvOp.BitwiseAnd or SpirvOp.LogicalAnd => x & y,
				SpirvOp.LogicalNot => x == 0 ? uint.MaxValue : 0,
				SpirvOp.LogicalEqual => (x == 0) == (y == 0) ? uint.MaxValue : 0,
				SpirvOp.IEqual => x == y ? uint.MaxValue : 0,
				SpirvOp.LogicalNotEqual => (x == 0) != (y == 0) ? uint.MaxValue : 0,
				SpirvOp.INotEqual => x != y ? uint.MaxValue : 0,
				SpirvOp.ULessThan => x < y ? uint.MaxValue : 0,
				SpirvOp.SLessThan => sx < sy ? uint.MaxValue : 0,
				SpirvOp.UGreaterThan => x > y ? uint.MaxValue : 0,
				SpirvOp.SGreaterThan => sx > sy ? uint.MaxValue : 0,
				SpirvOp.ULessThanEqual => x <= y ? uint.MaxValue : 0,
				SpirvOp.SLessThanEqual => sx <= sy ? uint.MaxValue : 0,
				SpirvOp.UGreaterThanEqual => x >= y ? uint.MaxValue : 0,
				SpirvOp.SGreaterThanEqual => sx >= sy ? uint.MaxValue : 0,
				_ => throw new SpirvException($"The specialization constant operation Op{op} is not supported."),
			};
			bits[i] = boolean ? (value != 0 ? uint.MaxValue : 0) : value;
		}
		return Immediate(bits, GetKind(type));
	}

	/// <summary>
	/// The bits of each component of a scalar or vector constant, bools as all ones or zero.
	/// </summary>
	private uint[] ConstantBits(uint id)
	{
		SpirvValue value = GetValue(id);
		if (value.Operand is not { IsImmediate: true } operand)
		{
			throw new SpirvException($"Specialization constant operand %{id} is not a constant scalar or vector.");
		}
		return GetImmediateBits(operand);
	}
}
