using System.Text;

namespace AssetRipper.ShaderDecompiler.Dxil.Llvm;

/// <summary>
/// One LLVM instruction. Instructions with a non-void type are also the value they compute.
/// </summary>
internal sealed class LlvmInstruction : LlvmValue
{
	/// <summary>
	/// Creates an instruction.
	/// </summary>
	public LlvmInstruction(LlvmOpcode opcode, LlvmType type, LlvmBasicBlock block) : base(type)
	{
		Opcode = opcode;
		Block = block;
	}

	/// <summary>
	/// The operation.
	/// </summary>
	public LlvmOpcode Opcode { get; }

	/// <summary>
	/// The block the instruction is in.
	/// </summary>
	public LlvmBasicBlock Block { get; }

	/// <summary>
	/// The operands. For calls the callee comes last; for phi nodes the incoming values, in the order of <see cref="Targets"/>.
	/// </summary>
	public LlvmValue[] Operands { get; set; } = [];

	/// <summary>
	/// The value ids of <see cref="Operands"/> before they are resolved.
	/// </summary>
	internal int[] OperandIds { get; set; } = [];

	/// <summary>
	/// The operation detail: the <see cref="LlvmBinaryOpcode"/>, the <see cref="LlvmCastOpcode"/> or the <see cref="LlvmPredicate"/>.
	/// </summary>
	public int SubOpcode { get; set; }

	/// <summary>
	/// The optimization flags of a binary operation (nuw/nsw/exact or fast-math flags).
	/// </summary>
	public int Flags { get; set; }

	/// <summary>
	/// The constant indices of extractvalue and insertvalue.
	/// </summary>
	public long[] Indices { get; set; } = [];

	/// <summary>
	/// The branch targets: for br the true then false block (or the only block), for switch the default block followed by
	/// one block per case, for phi the incoming block of each operand.
	/// </summary>
	public LlvmBasicBlock[] Targets { get; set; } = [];

	/// <summary>
	/// The type given explicitly by the instruction: the allocated type of alloca, the source element type of a GEP.
	/// </summary>
	public LlvmType? ExplicitType { get; set; }

	/// <summary>
	/// The called function of a call instruction, or null.
	/// </summary>
	public LlvmFunction? Callee => Opcode == LlvmOpcode.Call && Operands.Length > 0 ? Operands[^1] as LlvmFunction : null;

	/// <summary>
	/// The arguments of a call instruction.
	/// </summary>
	public ReadOnlySpan<LlvmValue> Arguments => Opcode == LlvmOpcode.Call && Operands.Length > 0 ? Operands.AsSpan(0, Operands.Length - 1) : [];

	/// <summary>
	/// Whether the instruction ends a basic block.
	/// </summary>
	public bool IsTerminator => Opcode is LlvmOpcode.Return or LlvmOpcode.Branch or LlvmOpcode.Switch or LlvmOpcode.Unreachable;

	/// <inheritdoc/>
	public override string ToString()
	{
		StringBuilder builder = new();
		if (Type.Kind != LlvmTypeKind.Void)
		{
			builder.Append(Name.Length > 0 ? $"%{Name} = " : "%? = ");
		}
		builder.Append(Opcode switch
		{
			LlvmOpcode.Binary => ((LlvmBinaryOpcode)SubOpcode).ToString().ToLowerInvariant(),
			LlvmOpcode.Cast => ((LlvmCastOpcode)SubOpcode).ToString().ToLowerInvariant(),
			LlvmOpcode.Compare => $"cmp {(LlvmPredicate)SubOpcode}",
			LlvmOpcode.Call => $"call {Callee?.Name}",
			_ => Opcode.ToString().ToLowerInvariant(),
		});
		return builder.ToString();
	}
}

/// <summary>
/// The LLVM instructions the reader understands.
/// </summary>
internal enum LlvmOpcode
{
	Binary,
	Cast,
	ElementPointer,
	Select,
	ExtractElement,
	InsertElement,
	ShuffleVector,
	Compare,
	Return,
	Branch,
	Switch,
	Unreachable,
	Phi,
	Alloca,
	Load,
	Store,
	ExtractValue,
	InsertValue,
	Call,
	AtomicReadModifyWrite,
	CompareExchange,
	Fence,

	/// <summary>
	/// An instruction the reader skipped; it has no value.
	/// </summary>
	Other,
}

/// <summary>
/// The binary operation codes of the bitcode format. Floating point types reuse the integer codes.
/// </summary>
internal enum LlvmBinaryOpcode
{
	Add = 0,
	Sub = 1,
	Mul = 2,
	UDiv = 3,

	/// <summary>
	/// Signed division, or fdiv for floating point types.
	/// </summary>
	SDiv = 4,
	URem = 5,

	/// <summary>
	/// Signed remainder, or frem for floating point types.
	/// </summary>
	SRem = 6,
	Shl = 7,
	LShr = 8,
	AShr = 9,
	And = 10,
	Or = 11,
	Xor = 12,
}

/// <summary>
/// The cast operation codes of the bitcode format.
/// </summary>
internal enum LlvmCastOpcode
{
	Trunc = 0,
	ZExt = 1,
	SExt = 2,
	FPToUI = 3,
	FPToSI = 4,
	UIToFP = 5,
	SIToFP = 6,
	FPTrunc = 7,
	FPExt = 8,
	PtrToInt = 9,
	IntToPtr = 10,
	BitCast = 11,
	AddrSpaceCast = 12,
}

/// <summary>
/// The comparison predicates of fcmp (0-15) and icmp (32-41).
/// </summary>
internal enum LlvmPredicate
{
	FalseAlways = 0,
	OrderedEqual = 1,
	OrderedGreater = 2,
	OrderedGreaterOrEqual = 3,
	OrderedLess = 4,
	OrderedLessOrEqual = 5,
	OrderedNotEqual = 6,
	Ordered = 7,
	Unordered = 8,
	UnorderedEqual = 9,
	UnorderedGreater = 10,
	UnorderedGreaterOrEqual = 11,
	UnorderedLess = 12,
	UnorderedLessOrEqual = 13,
	UnorderedNotEqual = 14,
	TrueAlways = 15,
	IntEqual = 32,
	IntNotEqual = 33,
	UnsignedGreater = 34,
	UnsignedGreaterOrEqual = 35,
	UnsignedLess = 36,
	UnsignedLessOrEqual = 37,
	SignedGreater = 38,
	SignedGreaterOrEqual = 39,
	SignedLess = 40,
	SignedLessOrEqual = 41,
}

/// <summary>
/// A basic block of a function.
/// </summary>
internal sealed class LlvmBasicBlock
{
	/// <summary>
	/// Creates block <paramref name="index"/>.
	/// </summary>
	public LlvmBasicBlock(int index)
	{
		Index = index;
	}

	/// <summary>
	/// The position in the function.
	/// </summary>
	public int Index { get; }

	/// <summary>
	/// The name from the value symbol table, or empty.
	/// </summary>
	public string Name { get; set; } = string.Empty;

	/// <summary>
	/// The instructions; the last one is the terminator.
	/// </summary>
	public List<LlvmInstruction> Instructions { get; } = [];

	/// <summary>
	/// The terminator, or null when the block is empty.
	/// </summary>
	public LlvmInstruction? Terminator => Instructions.Count > 0 && Instructions[^1].IsTerminator ? Instructions[^1] : null;

	/// <summary>
	/// The successor blocks in terminator order, without duplicates.
	/// </summary>
	public List<LlvmBasicBlock> Successors { get; } = [];

	/// <summary>
	/// The predecessor blocks, without duplicates.
	/// </summary>
	public List<LlvmBasicBlock> Predecessors { get; } = [];

	/// <inheritdoc/>
	public override string ToString()
	{
		return Name.Length > 0 ? Name : $"bb{Index}";
	}
}
