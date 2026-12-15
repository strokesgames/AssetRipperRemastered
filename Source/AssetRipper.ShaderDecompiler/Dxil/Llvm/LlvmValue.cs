using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Dxil.Llvm;

/// <summary>
/// A value in an LLVM module: a constant, a global, a function, an argument or an instruction result.
/// </summary>
internal abstract class LlvmValue
{
	/// <summary>
	/// Creates a value of <paramref name="type"/>.
	/// </summary>
	protected LlvmValue(LlvmType type)
	{
		Type = type;
	}

	/// <summary>
	/// The type of the value.
	/// </summary>
	public LlvmType Type { get; }

	/// <summary>
	/// The name from the value symbol table, or empty.
	/// </summary>
	public string Name { get; set; } = string.Empty;
}

/// <summary>
/// A constant.
/// </summary>
internal sealed class LlvmConstant : LlvmValue
{
	/// <summary>
	/// Creates a constant of <paramref name="kind"/>.
	/// </summary>
	public LlvmConstant(LlvmType type, LlvmConstantKind kind) : base(type)
	{
		Kind = kind;
	}

	/// <summary>
	/// What kind of constant this is.
	/// </summary>
	public LlvmConstantKind Kind { get; }

	/// <summary>
	/// The raw bits of an integer or floating point constant: the sign-extended value of an integer, the IEEE bits of a float.
	/// </summary>
	public ulong Bits { get; set; }

	/// <summary>
	/// The elements of an aggregate or data constant, or the operands of a constant expression.
	/// </summary>
	public LlvmValue[] Elements { get; set; } = [];

	/// <summary>
	/// The raw element values of a data constant (integers or IEEE bits), when the elements are not separate constants.
	/// </summary>
	public ulong[] Data { get; set; } = [];

	/// <summary>
	/// The operation of a constant expression: the cast or binary opcode, or the comparison predicate.
	/// </summary>
	public int ExpressionOpcode { get; set; }

	/// <summary>
	/// The value ids of the elements, before they are resolved.
	/// </summary>
	internal int[] ElementIds { get; set; } = [];

	/// <summary>
	/// The integer value, sign-extended to 64 bits.
	/// </summary>
	public long IntegerValue => unchecked((long)Bits);

	/// <summary>
	/// The integer value zero-extended from its bit width.
	/// </summary>
	public ulong UnsignedValue => Type.Width is > 0 and < 64 ? Bits & ((1UL << Type.Width) - 1) : Bits;

	/// <summary>
	/// The value of a floating point constant.
	/// </summary>
	public double FloatValue => Type.Kind switch
	{
		LlvmTypeKind.Double => BitConverter.Int64BitsToDouble(unchecked((long)Bits)),
		LlvmTypeKind.Half => (double)BitConverter.Int16BitsToHalf(unchecked((short)Bits)),
		_ => BitConverter.Int32BitsToSingle(unchecked((int)Bits)),
	};

	/// <summary>
	/// The 32 bits a scalar constant has in a register: floats as their IEEE bits (halves widened to float), integers truncated.
	/// </summary>
	public uint GetRegisterBits()
	{
		return Type.Kind switch
		{
			LlvmTypeKind.Half => unchecked((uint)BitConverter.SingleToInt32Bits((float)BitConverter.Int16BitsToHalf(unchecked((short)Bits)))),
			LlvmTypeKind.Double => unchecked((uint)BitConverter.SingleToInt32Bits((float)FloatValue)),
			LlvmTypeKind.Integer when Type.Width == 1 => (Bits & 1) != 0 ? 0xFFFFFFFFu : 0u,
			LlvmTypeKind.Integer when Type.Width < 32 => unchecked((uint)UnsignedValue),
			_ => unchecked((uint)Bits),
		};
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Kind switch
		{
			LlvmConstantKind.Integer => IntegerValue.ToString(CultureInfo.InvariantCulture),
			LlvmConstantKind.Float => FloatValue.ToString("R", CultureInfo.InvariantCulture),
			LlvmConstantKind.Undef => "undef",
			LlvmConstantKind.Null => "zeroinitializer",
			_ => Kind.ToString(),
		};
	}
}

/// <summary>
/// The kinds of <see cref="LlvmConstant"/>.
/// </summary>
internal enum LlvmConstantKind
{
	Integer,
	Float,
	Undef,
	Null,
	Aggregate,
	Data,
	String,
	Cast,
	Binary,
	ElementPointer,
	Compare,
	Select,

	/// <summary>
	/// A constant the decompiler does not use, such as inline assembly or a block address.
	/// </summary>
	Other,
}

/// <summary>
/// A global variable.
/// </summary>
internal sealed class LlvmGlobalVariable : LlvmValue
{
	/// <summary>
	/// Creates a global whose address has type <paramref name="pointerType"/>.
	/// </summary>
	public LlvmGlobalVariable(LlvmType pointerType, LlvmType valueType) : base(pointerType)
	{
		ValueType = valueType;
	}

	/// <summary>
	/// The type of the stored value.
	/// </summary>
	public LlvmType ValueType { get; }

	/// <summary>
	/// Whether the global is constant.
	/// </summary>
	public bool IsConstant { get; set; }

	/// <summary>
	/// The initializer, or null.
	/// </summary>
	public LlvmValue? Initializer { get; set; }

	/// <summary>
	/// The value id of the initializer plus one, or zero, before it is resolved.
	/// </summary>
	internal int InitializerId { get; set; }

	/// <summary>
	/// The address space: 0 for private data, 3 for groupshared memory.
	/// </summary>
	public int AddressSpace => Type.AddressSpace;
}

/// <summary>
/// A function declaration or definition.
/// </summary>
internal sealed class LlvmFunction : LlvmValue
{
	/// <summary>
	/// Creates a function whose address has type <paramref name="pointerType"/>.
	/// </summary>
	public LlvmFunction(LlvmType pointerType, LlvmType functionType) : base(pointerType)
	{
		FunctionType = functionType;
	}

	/// <summary>
	/// The function type: return type in <see cref="LlvmType.ElementType"/>, parameters in <see cref="LlvmType.Members"/>.
	/// </summary>
	public LlvmType FunctionType { get; }

	/// <summary>
	/// Whether the function has no body in this module.
	/// </summary>
	public bool IsDeclaration { get; set; }

	/// <summary>
	/// The arguments of a defined function.
	/// </summary>
	public List<LlvmArgument> Arguments { get; } = [];

	/// <summary>
	/// The basic blocks of a defined function; the first is the entry.
	/// </summary>
	public List<LlvmBasicBlock> Blocks { get; } = [];
}

/// <summary>
/// A function argument.
/// </summary>
internal sealed class LlvmArgument : LlvmValue
{
	/// <summary>
	/// Creates argument <paramref name="index"/>.
	/// </summary>
	public LlvmArgument(LlvmType type, int index) : base(type)
	{
		Index = index;
	}

	/// <summary>
	/// The position in the parameter list.
	/// </summary>
	public int Index { get; }
}

/// <summary>
/// A value this decompiler does not model, such as an alias.
/// </summary>
internal sealed class LlvmOpaqueValue : LlvmValue
{
	/// <summary>
	/// Creates the value.
	/// </summary>
	public LlvmOpaqueValue(LlvmType type) : base(type)
	{
	}
}
