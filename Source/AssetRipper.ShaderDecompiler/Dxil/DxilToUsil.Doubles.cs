using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Double precision values, as Shader Model 5 holds them: the low and the high word of each in two uint components of a
/// register, computed with <c>asdouble</c> and stored back with <c>asuint</c>.
/// </summary>
/// <remarks>
/// <para>
/// FXC compiles double arithmetic, comparisons and conversions for Shader Model 5 (dadd, dmul, ddiv, dfma, dtof and the
/// others), so the decompiled program computes in double precision as the original did. Each operation is an
/// <see cref="UsilInstructionType.Intrinsic"/> with an expression template whose double arguments are read with
/// <c>asdouble(low, high)</c>.
/// </para>
/// <para>
/// Doubles in local or global arrays, double remainders and bit casts between doubles and 64-bit integers are reported as
/// unsupported.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	private static bool IsDouble(LlvmType type)
	{
		return type.Kind == LlvmTypeKind.Double;
	}

	/// <summary>
	/// Whether <paramref name="instruction"/> computes or reads a double, or a struct of doubles such as a constant buffer row.
	/// </summary>
	private static bool InvolvesDouble(LlvmInstruction instruction)
	{
		return HoldsDouble(instruction.Type) || instruction.Operands.Any(o => HoldsDouble(o.Type));
	}

	private static bool HoldsDouble(LlvmType type)
	{
		return IsDouble(type) || (type.Kind is LlvmTypeKind.Struct or LlvmTypeKind.Vector or LlvmTypeKind.Array
			&& (type.Members.Any(IsDouble) || type.ElementType is { Kind: LlvmTypeKind.Double }));
	}

	/// <summary>
	/// Two adjacent components of one register for a double.
	/// </summary>
	private UsilOperand AllocatePair()
	{
		if (nextLane > 2)
		{
			laneRegister = registerCount++;
			nextLane = 0;
		}
		UsilOperand pair = Temp(laneRegister, [nextLane, nextLane + 1]);
		nextLane += 2;
		return pair;
	}

	/// <summary>
	/// The low and the high word of a double constant.
	/// </summary>
	private static UsilOperand DoubleImmediate(LlvmConstant constant)
	{
		ulong bits = constant.Kind is LlvmConstantKind.Float or LlvmConstantKind.Integer ? constant.Bits : 0;
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ImmediateInt;
		operand.ImmInt = [unchecked((int)(uint)bits), unchecked((int)(uint)(bits >> 32))];
		operand.Mask = [0, 1];
		operand.ValueKind = UsilValueKind.UInt;
		return operand;
	}

	/// <summary>
	/// Converts an instruction that involves doubles; returns false when the operation is not supported for doubles.
	/// </summary>
	private bool TryConvertDouble(LlvmInstruction instruction)
	{
		switch (instruction.Opcode)
		{
			case LlvmOpcode.Binary when IsDouble(instruction.Type):
				{
					string? template = (LlvmBinaryOpcode)instruction.SubOpcode switch
					{
						LlvmBinaryOpcode.Add => "{0} + {1}",
						LlvmBinaryOpcode.Sub => "{0} - ({1})",
						LlvmBinaryOpcode.Mul => "({0}) * ({1})",
						LlvmBinaryOpcode.SDiv => "({0}) / ({1})",
						_ => null,
					};
					if (template is null)
					{
						return false;
					}
					DefineDouble(instruction, template, [UsilValueKind.Float, UsilValueKind.Float], [true, true], Read(instruction.Operands[0]), Read(instruction.Operands[1]));
				}
				return true;
			case LlvmOpcode.Compare when IsDouble(instruction.Operands[0].Type):
				return CompareDoubles(instruction);
			case LlvmOpcode.Cast:
				return CastDouble(instruction, (LlvmCastOpcode)instruction.SubOpcode, instruction.Operands[0]);
			case LlvmOpcode.Select when IsDouble(instruction.Type):
				{
					UsilOperand destination = AllocatePair();
					slots[instruction] = new DxilOperandSlot(destination);
					Emit(UsilInstructionType.MoveConditional, new UsilOperand(destination), Read(instruction.Operands[0]), Read(instruction.Operands[1]), Read(instruction.Operands[2]));
				}
				return true;
			case LlvmOpcode.ExtractValue when slots.GetValueOrDefault(instruction.Operands[0]) is DxilConstantBufferRowSlot row
				&& instruction.Indices.Length == 1 && instruction.Indices[0] is 0 or 1 && IsDouble(instruction.Type):
				{
					// A row of cbufferLoadLegacy.f64 holds two doubles: words 0 and 1, then 2 and 3.
					UsilOperand words = new(row.Row);
					int first = (int)instruction.Indices[0] * 2;
					words.Mask = [first, first + 1];
					slots[instruction] = new DxilOperandSlot(words);
				}
				return true;
			case LlvmOpcode.Call when instruction.Callee is { } callee && callee.Name.StartsWith(OperationPrefix, StringComparison.Ordinal)
				&& instruction.Arguments.Length > 0 && TryGetInteger(instruction.Arguments[0], out long number):
				return CallDouble(instruction, (DxilOpCode)number, instruction.Arguments);
			default:
				return false;
		}
	}

	private bool CompareDoubles(LlvmInstruction instruction)
	{
		string? template = (LlvmPredicate)instruction.SubOpcode switch
		{
			LlvmPredicate.OrderedEqual or LlvmPredicate.UnorderedEqual => "{0} == {1}",
			LlvmPredicate.OrderedNotEqual or LlvmPredicate.UnorderedNotEqual => "{0} != {1}",
			LlvmPredicate.OrderedGreater or LlvmPredicate.UnorderedGreater => "{0} > {1}",
			LlvmPredicate.OrderedGreaterOrEqual or LlvmPredicate.UnorderedGreaterOrEqual => "{0} >= {1}",
			LlvmPredicate.OrderedLess or LlvmPredicate.UnorderedLess => "{0} < {1}",
			LlvmPredicate.OrderedLessOrEqual or LlvmPredicate.UnorderedLessOrEqual => "{0} <= {1}",
			// ord: neither is NaN; uno: either is. x != x holds exactly for NaN.
			LlvmPredicate.Ordered => "{0} == {0} && {1} == {1}",
			LlvmPredicate.Unordered => "{0} != {0} || {1} != {1}",
			_ => null,
		};
		if (template is null)
		{
			return false;
		}
		DefineScalar(instruction, template, UsilValueKind.Bool, [UsilValueKind.Float, UsilValueKind.Float], [true, true], Read(instruction.Operands[0]), Read(instruction.Operands[1]));
		return true;
	}

	private bool CastDouble(LlvmInstruction instruction, LlvmCastOpcode opcode, LlvmValue value)
	{
		bool fromDouble = IsDouble(value.Type);
		bool toDouble = IsDouble(instruction.Type);
		if (fromDouble && toDouble)
		{
			slots[instruction] = new DxilOperandSlot(Read(value));
			return true;
		}
		if (toDouble && !(value.Type.IsInteger && value.Type.Width == 1))
		{
			UsilValueKind kind = opcode switch
			{
				LlvmCastOpcode.SIToFP => UsilValueKind.Int,
				LlvmCastOpcode.UIToFP => UsilValueKind.UInt,
				LlvmCastOpcode.FPExt => UsilValueKind.Float,
				_ => UsilValueKind.Bool,
			};
			if (kind == UsilValueKind.Bool || IsWideInteger(value.Type))
			{
				return false;
			}
			DefineDouble(instruction, "(double)({0})", [kind], [false], Read(value));
			return true;
		}
		if (fromDouble)
		{
			(string? template, UsilValueKind kind) = opcode switch
			{
				LlvmCastOpcode.FPTrunc => ("(float)({0})", UsilValueKind.Float),
				LlvmCastOpcode.FPToSI when !IsWideInteger(instruction.Type) => ("(int)({0})", UsilValueKind.Int),
				LlvmCastOpcode.FPToUI when !IsWideInteger(instruction.Type) => ("(uint)({0})", UsilValueKind.UInt),
				_ => (null, UsilValueKind.Float),
			};
			if (template is null)
			{
				return false;
			}
			DefineScalar(instruction, template, kind, [UsilValueKind.Float], [true], Read(value));
			return true;
		}
		return false;
	}

	private bool CallDouble(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		switch (opcode)
		{
			case DxilOpCode.FAbs:
				DefineDouble(instruction, "abs({0})", [UsilValueKind.Float], [true], Read(arguments[1]));
				return true;
			case DxilOpCode.FMax:
			case DxilOpCode.FMin:
				DefineDouble(instruction, opcode == DxilOpCode.FMax ? "max({0}, {1})" : "min({0}, {1})", [UsilValueKind.Float, UsilValueKind.Float], [true, true],
					Read(arguments[1]), Read(arguments[2]));
				return true;
			case DxilOpCode.Fma:
				DefineDouble(instruction, "fma({0}, {1}, {2})", [UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Float], [true, true, true],
					Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
				return true;
			case DxilOpCode.FMad:
				DefineDouble(instruction, "({0}) * ({1}) + {2}", [UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Float], [true, true, true],
					Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
				return true;
			case DxilOpCode.MakeDouble:
				// makeDouble(low, high): the words are the double.
				slots[instruction] = new DxilOperandSlot(Compose(arguments.Slice(1, 2)));
				return true;
			case DxilOpCode.SplitDouble:
				{
					// splitDouble(value) returns { low, high } in the components of one register.
					int register = AllocateRegister();
					Emit(UsilInstructionType.Move, Temp(register, [0, 1]), Read(arguments[1]));
					slots[instruction] = new DxilVectorSlot(register);
				}
				return true;
			case DxilOpCode.LegacyDoubleToFloat:
				DefineScalar(instruction, "(float)({0})", UsilValueKind.Float, [UsilValueKind.Float], [true], Read(arguments[1]));
				return true;
			case DxilOpCode.LegacyDoubleToSInt32:
				DefineScalar(instruction, "(int)({0})", UsilValueKind.Int, [UsilValueKind.Float], [true], Read(arguments[1]));
				return true;
			case DxilOpCode.LegacyDoubleToUInt32:
				DefineScalar(instruction, "(uint)({0})", UsilValueKind.UInt, [UsilValueKind.Float], [true], Read(arguments[1]));
				return true;
			case DxilOpCode.CBufferLoadLegacy when instruction.Type.Members.Count == 2 && instruction.Type.Members.All(IsDouble):
				ConstantBufferLoadLegacy(instruction, arguments);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Defines a double from an expression, in two new register components.
	/// </summary>
	private void DefineDouble(LlvmInstruction instruction, string template, UsilValueKind[] kinds, bool[] doubles, params UsilOperand[] sources)
	{
		UsilOperand destination = AllocatePair();
		slots[instruction] = new DxilOperandSlot(destination);
		UsilIntrinsic intrinsic = new(template, UsilValueKind.Float, kinds);
		intrinsic.Template = template;
		intrinsic.DoubleArguments = doubles;
		intrinsic.ResultIsDouble = true;
		Emit(UsilInstructionType.Intrinsic, new UsilOperand(destination), sources).Intrinsic = intrinsic;
	}

	/// <summary>
	/// Defines a 32-bit value from an expression of doubles.
	/// </summary>
	private void DefineScalar(LlvmInstruction instruction, string template, UsilValueKind kind, UsilValueKind[] kinds, bool[] doubles, params UsilOperand[] sources)
	{
		UsilIntrinsic intrinsic = new(template, kind, kinds);
		intrinsic.Template = template;
		intrinsic.DoubleArguments = doubles;
		Define(instruction, UsilInstructionType.Intrinsic, sources).Intrinsic = intrinsic;
	}
}
