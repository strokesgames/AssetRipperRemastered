using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// 64-bit values: doubles and 64-bit integers, each held as its low and high word in two uint components of a register.
/// </summary>
/// <remarks>
/// <para>
/// Doubles are computed with <c>asdouble(low, high)</c> and stored back with <c>asuint</c>, which FXC compiles to the
/// Shader Model 5 double instructions (dadd, dmul, ddiv, dfma, dtof and the others), so the program computes in double
/// precision as the original did. 64-bit integers only exist from Shader Model 6.0: they are computed as
/// <c>uint64_t</c> and <c>int64_t</c>, and the program records the Int64 feature, so its pass is compiled with DXC.
/// </para>
/// <para>
/// Each operation is an <see cref="UsilInstructionType.Intrinsic"/> with an expression template whose 64-bit arguments
/// and result the writer converts from and to the two words, see <see cref="UsilIntrinsic.WideArguments"/>.
/// 64-bit values in local or global arrays, double remainders and the 64-bit forms of most <c>dx.op</c> operations are
/// reported as unsupported.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	private const string Int64Feature = "Int64";

	private static bool IsDouble(LlvmType type)
	{
		return type.Kind == LlvmTypeKind.Double;
	}

	private static bool IsWideInteger(LlvmType type)
	{
		return type.IsInteger && type.Width > 32;
	}

	/// <summary>
	/// Whether a value of <paramref name="type"/> is held as two words.
	/// </summary>
	private static bool IsWide(LlvmType type)
	{
		return IsDouble(type) || IsWideInteger(type);
	}

	/// <summary>
	/// Whether <paramref name="instruction"/> computes or reads a 64-bit value, or a struct of them such as a constant
	/// buffer row of doubles.
	/// </summary>
	private static bool InvolvesWideValue(LlvmInstruction instruction)
	{
		return HoldsWideValue(instruction.Type) || instruction.Operands.Any(o => HoldsWideValue(o.Type));
	}

	private static bool HoldsWideValue(LlvmType type)
	{
		return IsWide(type) || (type.Kind is LlvmTypeKind.Struct or LlvmTypeKind.Vector or LlvmTypeKind.Array
			&& (type.Members.Any(IsWide) || type.ElementType is { } element && IsWide(element)));
	}

	/// <summary>
	/// Two adjacent components of one register for a 64-bit value.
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
	/// The low and the high word of a 64-bit constant.
	/// </summary>
	private static UsilOperand WideImmediate(LlvmConstant constant)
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
	/// The form a 64-bit value of <paramref name="type"/> is read in: double, or a signed or unsigned 64-bit integer.
	/// </summary>
	private static UsilWideKind WideKind(LlvmType type, bool signed)
	{
		return IsDouble(type) ? UsilWideKind.Double : signed ? UsilWideKind.Int64 : UsilWideKind.UInt64;
	}

	/// <summary>
	/// Converts an instruction that involves 64-bit values; returns false when the operation is not supported for them.
	/// </summary>
	private bool TryConvertWideValue(LlvmInstruction instruction)
	{
		switch (instruction.Opcode)
		{
			case LlvmOpcode.Binary when IsWide(instruction.Type):
				return WideBinary(instruction);
			case LlvmOpcode.Compare when IsWide(instruction.Operands[0].Type):
				return CompareWide(instruction);
			case LlvmOpcode.Cast:
				return CastWide(instruction, (LlvmCastOpcode)instruction.SubOpcode, instruction.Operands[0]);
			case LlvmOpcode.Select when IsWide(instruction.Type):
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
				return CallWide(instruction, (DxilOpCode)number, instruction.Arguments);
			default:
				return false;
		}
	}

	private bool WideBinary(LlvmInstruction instruction)
	{
		LlvmBinaryOpcode opcode = (LlvmBinaryOpcode)instruction.SubOpcode;
		bool isDouble = IsDouble(instruction.Type);
		(string? template, bool signed) = (opcode, isDouble) switch
		{
			(LlvmBinaryOpcode.Add, _) => ("{0} + {1}", false),
			(LlvmBinaryOpcode.Sub, _) => ("{0} - ({1})", false),
			(LlvmBinaryOpcode.Mul, _) => ("({0}) * ({1})", false),
			(LlvmBinaryOpcode.SDiv, _) => ("({0}) / ({1})", true),
			(LlvmBinaryOpcode.UDiv, false) => ("({0}) / ({1})", false),
			(LlvmBinaryOpcode.URem, false) => ("({0}) % ({1})", false),
			(LlvmBinaryOpcode.SRem, false) => ("({0}) % ({1})", true),
			(LlvmBinaryOpcode.Shl, false) => ("({0}) << ({1})", false),
			(LlvmBinaryOpcode.LShr, false) => ("({0}) >> ({1})", false),
			(LlvmBinaryOpcode.AShr, false) => ("({0}) >> ({1})", true),
			(LlvmBinaryOpcode.And, false) => ("({0}) & ({1})", false),
			(LlvmBinaryOpcode.Or, false) => ("({0}) | ({1})", false),
			(LlvmBinaryOpcode.Xor, false) => ("({0}) ^ ({1})", false),
			_ => (null, false),
		};
		if (template is null)
		{
			return false;
		}
		UsilWideKind kind = WideKind(instruction.Type, signed);
		// A shift amount only uses its low six bits.
		UsilWideKind amount = opcode is LlvmBinaryOpcode.Shl or LlvmBinaryOpcode.LShr or LlvmBinaryOpcode.AShr ? UsilWideKind.UInt64 : kind;
		DefineWide(instruction, template, kind, [UsilValueKind.UInt, UsilValueKind.UInt], [kind, amount], Read(instruction.Operands[0]), Read(instruction.Operands[1]));
		return true;
	}

	private bool CompareWide(LlvmInstruction instruction)
	{
		LlvmPredicate predicate = (LlvmPredicate)instruction.SubOpcode;
		string? template = predicate switch
		{
			LlvmPredicate.OrderedEqual or LlvmPredicate.UnorderedEqual or LlvmPredicate.IntEqual => "{0} == {1}",
			LlvmPredicate.OrderedNotEqual or LlvmPredicate.UnorderedNotEqual or LlvmPredicate.IntNotEqual => "{0} != {1}",
			LlvmPredicate.OrderedGreater or LlvmPredicate.UnorderedGreater or LlvmPredicate.UnsignedGreater or LlvmPredicate.SignedGreater => "{0} > {1}",
			LlvmPredicate.OrderedGreaterOrEqual or LlvmPredicate.UnorderedGreaterOrEqual or LlvmPredicate.UnsignedGreaterOrEqual
				or LlvmPredicate.SignedGreaterOrEqual => "{0} >= {1}",
			LlvmPredicate.OrderedLess or LlvmPredicate.UnorderedLess or LlvmPredicate.UnsignedLess or LlvmPredicate.SignedLess => "{0} < {1}",
			LlvmPredicate.OrderedLessOrEqual or LlvmPredicate.UnorderedLessOrEqual or LlvmPredicate.UnsignedLessOrEqual
				or LlvmPredicate.SignedLessOrEqual => "{0} <= {1}",
			// ord: neither is NaN; uno: either is. x != x holds exactly for NaN.
			LlvmPredicate.Ordered => "{0} == {0} && {1} == {1}",
			LlvmPredicate.Unordered => "{0} != {0} || {1} != {1}",
			_ => null,
		};
		if (template is null)
		{
			return false;
		}
		bool signed = predicate is LlvmPredicate.SignedGreater or LlvmPredicate.SignedGreaterOrEqual or LlvmPredicate.SignedLess or LlvmPredicate.SignedLessOrEqual;
		UsilWideKind kind = WideKind(instruction.Operands[0].Type, signed);
		DefineFromWide(instruction, template, UsilValueKind.Bool, [UsilValueKind.UInt, UsilValueKind.UInt], [kind, kind], Read(instruction.Operands[0]), Read(instruction.Operands[1]));
		return true;
	}

	private bool CastWide(LlvmInstruction instruction, LlvmCastOpcode opcode, LlvmValue value)
	{
		LlvmType from = value.Type;
		LlvmType to = instruction.Type;
		if (IsWide(from) && IsWide(to))
		{
			// The same words: a bit cast between a double and a 64-bit integer, or a cast that keeps the width.
			if (opcode is LlvmCastOpcode.BitCast or LlvmCastOpcode.ZExt or LlvmCastOpcode.SExt or LlvmCastOpcode.Trunc or LlvmCastOpcode.FPExt or LlvmCastOpcode.FPTrunc)
			{
				slots[instruction] = new DxilOperandSlot(Read(value));
				return true;
			}
			bool signed = opcode is LlvmCastOpcode.SIToFP or LlvmCastOpcode.FPToSI;
			string type = IsDouble(to) ? "double" : signed ? "int64_t" : "uint64_t";
			DefineWide(instruction, $"({type})({{0}})", WideKind(to, signed), [UsilValueKind.UInt], [WideKind(from, signed)], Read(value));
			return true;
		}
		if (IsWide(to))
		{
			// From a 32-bit or smaller value. Bool masks read as bools, as their conversions to numbers need.
			bool fromBool = from.IsInteger && from.Width == 1;
			if (from.IsInteger && from.Width is > 1 and < 32)
			{
				return false;
			}
			(string? template, UsilValueKind kind) = opcode switch
			{
				LlvmCastOpcode.FPExt => ("(double)({0})", UsilValueKind.Float),
				LlvmCastOpcode.SIToFP when !fromBool => ("(double)({0})", UsilValueKind.Int),
				LlvmCastOpcode.UIToFP when !fromBool => ("(double)({0})", UsilValueKind.UInt),
				LlvmCastOpcode.SIToFP => ("({0}) ? -1.0L : 0.0L", UsilValueKind.Bool),
				LlvmCastOpcode.UIToFP => ("({0}) ? 1.0L : 0.0L", UsilValueKind.Bool),
				LlvmCastOpcode.ZExt => ("(uint64_t)({0})", fromBool ? UsilValueKind.Bool : UsilValueKind.UInt),
				LlvmCastOpcode.SExt => (fromBool ? "-(int64_t)({0})" : "(int64_t)({0})", fromBool ? UsilValueKind.Bool : UsilValueKind.Int),
				LlvmCastOpcode.FPToSI => ("(int64_t)({0})", UsilValueKind.Float),
				LlvmCastOpcode.FPToUI => ("(uint64_t)({0})", UsilValueKind.Float),
				_ => (null, UsilValueKind.Float),
			};
			if (template is null)
			{
				return false;
			}
			DefineWide(instruction, template, WideKind(to, opcode is LlvmCastOpcode.SExt or LlvmCastOpcode.FPToSI), [kind], [UsilWideKind.None], Read(value));
			return true;
		}
		if (IsWide(from))
		{
			// To a 32-bit or smaller value.
			bool signed = opcode is LlvmCastOpcode.FPToSI or LlvmCastOpcode.SIToFP;
			(string? template, UsilValueKind kind) = opcode switch
			{
				LlvmCastOpcode.FPTrunc => ("(float)({0})", UsilValueKind.Float),
				LlvmCastOpcode.FPToSI => ("(int)({0})", UsilValueKind.Int),
				LlvmCastOpcode.FPToUI => ("(uint)({0})", UsilValueKind.UInt),
				LlvmCastOpcode.SIToFP or LlvmCastOpcode.UIToFP => ("(float)({0})", UsilValueKind.Float),
				LlvmCastOpcode.Trunc when to.Width == 1 => ("(({0}) & 1) != 0", UsilValueKind.Bool),
				LlvmCastOpcode.Trunc when to.Width < 32 => ($"(uint)({{0}}) & {(1u << to.Width) - 1}u", UsilValueKind.UInt),
				LlvmCastOpcode.Trunc => ("(uint)({0})", UsilValueKind.UInt),
				_ => (null, UsilValueKind.Float),
			};
			if (template is null)
			{
				return false;
			}
			DefineFromWide(instruction, template, kind, [UsilValueKind.UInt], [WideKind(from, signed)], Read(value));
			return true;
		}
		return false;
	}

	private bool CallWide(LlvmInstruction instruction, DxilOpCode opcode, ReadOnlySpan<LlvmValue> arguments)
	{
		switch (opcode)
		{
			case DxilOpCode.FAbs when IsDouble(instruction.Type):
				DefineWide(instruction, "abs({0})", UsilWideKind.Double, [UsilValueKind.UInt], [UsilWideKind.Double], Read(arguments[1]));
				return true;
			case DxilOpCode.FMax or DxilOpCode.FMin or DxilOpCode.IMax or DxilOpCode.IMin or DxilOpCode.UMax or DxilOpCode.UMin when IsWide(instruction.Type):
				{
					bool signed = opcode is DxilOpCode.IMax or DxilOpCode.IMin;
					UsilWideKind kind = WideKind(instruction.Type, signed);
					string function = opcode is DxilOpCode.FMax or DxilOpCode.IMax or DxilOpCode.UMax ? "max" : "min";
					DefineWide(instruction, $"{function}({{0}}, {{1}})", kind, [UsilValueKind.UInt, UsilValueKind.UInt], [kind, kind], Read(arguments[1]), Read(arguments[2]));
				}
				return true;
			case DxilOpCode.Fma when IsDouble(instruction.Type):
				DefineWide(instruction, "fma({0}, {1}, {2})", UsilWideKind.Double, [UsilValueKind.UInt, UsilValueKind.UInt, UsilValueKind.UInt],
					[UsilWideKind.Double, UsilWideKind.Double, UsilWideKind.Double], Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
				return true;
			case DxilOpCode.FMad when IsDouble(instruction.Type):
				// As for floats, mad compiles back to FMad with DXC, where a * b + c would be a separate multiply and add.
				DefineWide(instruction, "mad({0}, {1}, {2})", UsilWideKind.Double, [UsilValueKind.UInt, UsilValueKind.UInt, UsilValueKind.UInt],
					[UsilWideKind.Double, UsilWideKind.Double, UsilWideKind.Double], Read(arguments[1]), Read(arguments[2]), Read(arguments[3]));
				return true;
			case DxilOpCode.Countbits when IsWideInteger(arguments[1].Type):
				DefineFromWide(instruction, "countbits({0})", UsilValueKind.UInt, [UsilValueKind.UInt], [UsilWideKind.UInt64], Read(arguments[1]));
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
				DefineFromWide(instruction, "(float)({0})", UsilValueKind.Float, [UsilValueKind.UInt], [UsilWideKind.Double], Read(arguments[1]));
				return true;
			case DxilOpCode.LegacyDoubleToSInt32:
				DefineFromWide(instruction, "(int)({0})", UsilValueKind.Int, [UsilValueKind.UInt], [UsilWideKind.Double], Read(arguments[1]));
				return true;
			case DxilOpCode.LegacyDoubleToUInt32:
				DefineFromWide(instruction, "(uint)({0})", UsilValueKind.UInt, [UsilValueKind.UInt], [UsilWideKind.Double], Read(arguments[1]));
				return true;
			case DxilOpCode.CBufferLoadLegacy when instruction.Type.Members.Count == 2 && instruction.Type.Members.All(IsDouble):
				ConstantBufferLoadLegacy(instruction, arguments);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Defines a 64-bit value from an expression, in two new register components.
	/// </summary>
	private void DefineWide(LlvmInstruction instruction, string template, UsilWideKind result, UsilValueKind[] kinds, UsilWideKind[] wides, params UsilOperand[] sources)
	{
		UsilOperand destination = AllocatePair();
		slots[instruction] = new DxilOperandSlot(destination);
		UsilIntrinsic intrinsic = CreateWideIntrinsic(template, UsilValueKind.UInt, kinds, wides);
		intrinsic.WideResult = result;
		RequireWideFeature(result);
		Emit(UsilInstructionType.Intrinsic, new UsilOperand(destination), sources).Intrinsic = intrinsic;
	}

	/// <summary>
	/// Defines a 32-bit value from an expression of 64-bit values.
	/// </summary>
	private void DefineFromWide(LlvmInstruction instruction, string template, UsilValueKind kind, UsilValueKind[] kinds, UsilWideKind[] wides, params UsilOperand[] sources)
	{
		Define(instruction, UsilInstructionType.Intrinsic, sources).Intrinsic = CreateWideIntrinsic(template, kind, kinds, wides);
	}

	private UsilIntrinsic CreateWideIntrinsic(string template, UsilValueKind kind, UsilValueKind[] kinds, UsilWideKind[] wides)
	{
		UsilIntrinsic intrinsic = new(template, kind, kinds);
		intrinsic.Template = template;
		intrinsic.WideArguments = wides;
		foreach (UsilWideKind wide in wides)
		{
			RequireWideFeature(wide);
		}
		return intrinsic;
	}

	/// <summary>
	/// Records that the program computes with 64-bit integers, which only Shader Model 6 has.
	/// </summary>
	private void RequireWideFeature(UsilWideKind kind)
	{
		if (kind is UsilWideKind.Int64 or UsilWideKind.UInt64)
		{
			Shader.RequiredFeatures.Add(Int64Feature);
		}
	}
}
