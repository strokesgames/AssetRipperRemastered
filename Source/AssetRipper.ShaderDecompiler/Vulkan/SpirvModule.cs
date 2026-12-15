using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// A parsed SPIR-V module: its declarations indexed by id and its functions split into blocks.
/// </summary>
internal sealed class SpirvModule
{
	private readonly Dictionary<uint, SpirvType> types = [];
	private readonly Dictionary<uint, List<SpirvInstruction>> decorations = [];
	private readonly Dictionary<uint, List<SpirvInstruction>> memberDecorations = [];

	private SpirvModule(uint[] words)
	{
		Words = words;
	}

	/// <summary>
	/// The module words, including the five header words.
	/// </summary>
	public uint[] Words { get; }

	/// <summary>
	/// The SPIR-V version word of the header.
	/// </summary>
	public uint Version => Words[1];

	/// <summary>
	/// The generator word of the header.
	/// </summary>
	public uint Generator => Words[2];

	/// <summary>
	/// The id bound of the header: every id is smaller.
	/// </summary>
	public uint Bound => Words[3];

	/// <summary>
	/// All instructions in module order.
	/// </summary>
	public List<SpirvInstruction> Instructions { get; } = [];

	/// <summary>
	/// The instruction that defines each result id.
	/// </summary>
	public Dictionary<uint, SpirvInstruction> Definitions { get; } = [];

	/// <summary>
	/// The debug names of ids (OpName).
	/// </summary>
	public Dictionary<uint, string> Names { get; } = [];

	/// <summary>
	/// The debug names of struct members (OpMemberName).
	/// </summary>
	public Dictionary<(uint Struct, uint Member), string> MemberNames { get; } = [];

	/// <summary>
	/// The extended instruction sets by id.
	/// </summary>
	public Dictionary<uint, string> ExtInstImports { get; } = [];

	/// <summary>
	/// The entry points.
	/// </summary>
	public List<SpirvEntryPoint> EntryPoints { get; } = [];

	/// <summary>
	/// The execution modes, by entry point function id.
	/// </summary>
	public List<SpirvInstruction> ExecutionModes { get; } = [];

	/// <summary>
	/// The declared capabilities.
	/// </summary>
	public List<uint> Capabilities { get; } = [];

	/// <summary>
	/// The global variables (those outside functions), in declaration order.
	/// </summary>
	public List<SpirvInstruction> GlobalVariables { get; } = [];

	/// <summary>
	/// The functions by id.
	/// </summary>
	public Dictionary<uint, SpirvFunction> Functions { get; } = [];

	/// <summary>
	/// Parses a module from little-endian bytes.
	/// </summary>
	/// <exception cref="SpirvException">The data is not a valid SPIR-V module.</exception>
	public static SpirvModule Parse(ReadOnlySpan<byte> bytes)
	{
		if ((bytes.Length & 3) != 0)
		{
			throw new SpirvException("A SPIR-V module must be a whole number of words.");
		}
		uint[] words = new uint[bytes.Length / 4];
		for (int i = 0; i < words.Length; i++)
		{
			words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i * 4)..]);
		}
		return Parse(words);
	}

	/// <summary>
	/// Parses a module from its words.
	/// </summary>
	/// <exception cref="SpirvException">The data is not a valid SPIR-V module.</exception>
	public static SpirvModule Parse(uint[] words)
	{
		if (words.Length < 5 || words[0] != SmolvDecoder.SpirvMagic)
		{
			throw new SpirvException("The data is not a SPIR-V module.");
		}
		SpirvModule module = new(words);
		module.ReadInstructions();
		module.Index();
		return module;
	}

	/// <summary>
	/// The type declared with <paramref name="id"/>.
	/// </summary>
	/// <exception cref="SpirvException">No type has that id.</exception>
	public SpirvType GetType(uint id)
	{
		return types.TryGetValue(id, out SpirvType? type) ? type : throw new SpirvException($"%{id} is not a type.");
	}

	/// <summary>
	/// Whether <paramref name="id"/> is a type.
	/// </summary>
	public bool IsType(uint id)
	{
		return types.ContainsKey(id);
	}

	/// <summary>
	/// The result type of the instruction that defines <paramref name="id"/>, or null.
	/// </summary>
	public SpirvType? GetValueType(uint id)
	{
		if (Definitions.TryGetValue(id, out SpirvInstruction? definition) && SpirvOpInfo.HasResultType(definition.Op))
		{
			return types.GetValueOrDefault(definition[0]);
		}
		return null;
	}

	/// <summary>
	/// The first decoration <paramref name="decoration"/> of <paramref name="id"/>, as its literal operands.
	/// </summary>
	public bool TryGetDecoration(uint id, SpirvDecoration decoration, out ReadOnlySpan<uint> literals)
	{
		if (decorations.TryGetValue(id, out List<SpirvInstruction>? list))
		{
			foreach (SpirvInstruction instruction in list)
			{
				if (instruction[1] == (uint)decoration)
				{
					literals = instruction.GetOperands(2);
					return true;
				}
			}
		}
		literals = [];
		return false;
	}

	/// <summary>
	/// The first literal of decoration <paramref name="decoration"/> of <paramref name="id"/>, or null.
	/// </summary>
	public uint? GetDecorationValue(uint id, SpirvDecoration decoration)
	{
		return TryGetDecoration(id, decoration, out ReadOnlySpan<uint> literals) && literals.Length > 0 ? literals[0] : null;
	}

	/// <summary>
	/// Whether <paramref name="id"/> has decoration <paramref name="decoration"/>.
	/// </summary>
	public bool HasDecoration(uint id, SpirvDecoration decoration)
	{
		return TryGetDecoration(id, decoration, out _);
	}

	/// <summary>
	/// The first literal of decoration <paramref name="decoration"/> of member <paramref name="member"/> of a struct, or null.
	/// </summary>
	public uint? GetMemberDecorationValue(uint structId, int member, SpirvDecoration decoration)
	{
		if (memberDecorations.TryGetValue(structId, out List<SpirvInstruction>? list))
		{
			foreach (SpirvInstruction instruction in list)
			{
				if (instruction[1] == (uint)member && instruction[2] == (uint)decoration)
				{
					return instruction.OperandCount > 3 ? instruction[3] : 0;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Whether member <paramref name="member"/> of a struct has decoration <paramref name="decoration"/>.
	/// </summary>
	public bool HasMemberDecoration(uint structId, int member, SpirvDecoration decoration)
	{
		return GetMemberDecorationValue(structId, member, decoration) is not null;
	}

	/// <summary>
	/// The value of an integer or bool constant.
	/// </summary>
	public bool TryGetConstantValue(uint id, out uint value)
	{
		value = 0;
		if (!Definitions.TryGetValue(id, out SpirvInstruction? definition))
		{
			return false;
		}
		switch (definition.Op)
		{
			case SpirvOp.Constant:
			case SpirvOp.SpecConstant:
				value = definition[2];
				return true;
			case SpirvOp.ConstantTrue:
			case SpirvOp.SpecConstantTrue:
				value = 1;
				return true;
			case SpirvOp.ConstantFalse:
			case SpirvOp.SpecConstantFalse:
			case SpirvOp.ConstantNull:
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Whether <paramref name="id"/> is a constant.
	/// </summary>
	public bool IsConstant(uint id)
	{
		return Definitions.TryGetValue(id, out SpirvInstruction? definition) && definition.Op is SpirvOp.Constant or SpirvOp.ConstantComposite
			or SpirvOp.ConstantTrue or SpirvOp.ConstantFalse or SpirvOp.ConstantNull or SpirvOp.SpecConstant or SpirvOp.SpecConstantTrue
			or SpirvOp.SpecConstantFalse or SpirvOp.SpecConstantComposite;
	}

	/// <summary>
	/// The debug name of <paramref name="id"/>, or null.
	/// </summary>
	public string? GetName(uint id)
	{
		return Names.GetValueOrDefault(id);
	}

	private void ReadInstructions()
	{
		int position = 5;
		while (position < Words.Length)
		{
			int wordCount = (int)(Words[position] >> 16);
			if (wordCount == 0 || position + wordCount > Words.Length)
			{
				throw new SpirvException($"Invalid instruction length {wordCount} at word {position}.");
			}
			SpirvInstruction instruction = new(Words, position, wordCount);
			Instructions.Add(instruction);
			if (SpirvOpInfo.HasResult(instruction.Op))
			{
				int resultIndex = SpirvOpInfo.HasResultType(instruction.Op) ? 1 : 0;
				if (instruction.OperandCount <= resultIndex)
				{
					throw new SpirvException($"{instruction.Op} at word {position} has no result id.");
				}
				if (!Definitions.TryAdd(instruction[resultIndex], instruction))
				{
					throw new SpirvException($"%{instruction[resultIndex]} is defined twice.");
				}
			}
			position += wordCount;
		}
	}

	private void Index()
	{
		SpirvFunction? function = null;
		SpirvBlock? block = null;
		HashSet<uint> forwardPointers = [];
		foreach (SpirvInstruction instruction in Instructions)
		{
			switch (instruction.Op)
			{
				case SpirvOp.Name:
					Names[instruction[0]] = instruction.ReadString(1, out _);
					break;
				case SpirvOp.MemberName:
					MemberNames[(instruction[0], instruction[1])] = instruction.ReadString(2, out _);
					break;
				case SpirvOp.ExtInstImport:
					ExtInstImports[instruction[0]] = instruction.ReadString(1, out _);
					break;
				case SpirvOp.EntryPoint:
					{
						string name = instruction.ReadString(2, out int nameWords);
						EntryPoints.Add(new SpirvEntryPoint((SpirvExecutionModel)instruction[0], instruction[1], name, instruction.GetOperands(2 + nameWords).ToArray()));
					}
					break;
				case SpirvOp.ExecutionMode:
					ExecutionModes.Add(instruction);
					break;
				case SpirvOp.Capability:
					Capabilities.Add(instruction[0]);
					break;
				case SpirvOp.Decorate:
					GetList(decorations, instruction[0]).Add(instruction);
					break;
				case SpirvOp.MemberDecorate:
					GetList(memberDecorations, instruction[0]).Add(instruction);
					break;
				case SpirvOp.Function:
					function = new SpirvFunction(instruction[1], instruction[0], instruction);
					Functions[function.Id] = function;
					break;
				case SpirvOp.FunctionParameter:
					function?.Parameters.Add(instruction);
					break;
				case SpirvOp.FunctionEnd:
					function = null;
					block = null;
					break;
				case SpirvOp.Label:
					if (function is null)
					{
						throw new SpirvException("A label outside a function.");
					}
					block = new SpirvBlock(instruction[0]);
					function.Blocks.Add(block);
					break;
				case SpirvOp.Variable when function is null:
					GlobalVariables.Add(instruction);
					break;
				case SpirvOp.TypeForwardPointer:
					forwardPointers.Add(instruction[0]);
					break;
				default:
					if (instruction.Op is SpirvOp.ConstantComposite or SpirvOp.SpecConstantComposite)
					{
						CheckConstituents(instruction);
					}
					if (TryReadType(instruction) is { } type)
					{
						CheckOperandTypes(instruction, type, forwardPointers);
						types[type.Id] = type;
					}
					else if (block is not null)
					{
						block.Instructions.Add(instruction);
					}
					break;
			}
		}
	}

	/// <summary>
	/// Checks that no type a type declaration refers to is defined at or after it, as SPIR-V requires; only a pointer may be
	/// announced earlier with OpTypeForwardPointer, and an id announced that way must be declared as a pointer.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The converter follows the parts of vectors, arrays and structs without a depth limit, so a type that contains itself
	/// would make it loop forever or overflow the stack. With every other part defined earlier, a cycle always passes through a
	/// pointer: the walk down to the scalar type of a vector or matrix ends there, and the recursive walks stop before the
	/// stack runs out.
	/// </para>
	/// <para>
	/// A part that is defined earlier but is not a type this reader models, such as OpTypeOpaque or a type of a later
	/// extension, is accepted here and only fails the stage that uses it, through <see cref="GetType(uint)"/>.
	/// </para>
	/// </remarks>
	/// <exception cref="SpirvException">A part is defined at or after the declaration, or a forward-declared id is not
	/// declared as a pointer.</exception>
	private void CheckOperandTypes(SpirvInstruction instruction, SpirvType type, HashSet<uint> forwardPointers)
	{
		if (type.Kind != SpirvTypeKind.Pointer && forwardPointers.Contains(type.Id))
		{
			throw new SpirvException($"%{type.Id} is announced with OpTypeForwardPointer but declared as a {type.Kind}, not a pointer.");
		}
		IEnumerable<uint> parts = type.Kind switch
		{
			SpirvTypeKind.Struct => type.Members,
			SpirvTypeKind.Function => [type.ElementType, .. type.Members],
			SpirvTypeKind.Vector or SpirvTypeKind.Matrix or SpirvTypeKind.Image or SpirvTypeKind.SampledImage or SpirvTypeKind.Array
				or SpirvTypeKind.RuntimeArray or SpirvTypeKind.Pointer => [type.ElementType],
			_ => [],
		};
		foreach (uint part in parts)
		{
			if (forwardPointers.Contains(part))
			{
				continue;
			}
			if (Definitions.TryGetValue(part, out SpirvInstruction? definition) && definition.Offset >= instruction.Offset)
			{
				throw new SpirvException($"Type %{type.Id} refers to %{part}, which is not a type declared before it.");
			}
		}
	}

	/// <summary>
	/// Checks that the constituents of a composite constant are defined before it, as SPIR-V requires, so that no constant
	/// contains itself.
	/// </summary>
	/// <exception cref="SpirvException">A constituent is not defined earlier.</exception>
	private void CheckConstituents(SpirvInstruction instruction)
	{
		foreach (uint part in instruction.GetOperands(2))
		{
			if (!Definitions.TryGetValue(part, out SpirvInstruction? definition) || definition.Offset >= instruction.Offset)
			{
				throw new SpirvException($"Constant %{instruction[1]} uses %{part}, which is not defined before it.");
			}
		}
	}

	private static List<SpirvInstruction> GetList(Dictionary<uint, List<SpirvInstruction>> lists, uint id)
	{
		if (!lists.TryGetValue(id, out List<SpirvInstruction>? list))
		{
			list = [];
			lists.Add(id, list);
		}
		return list;
	}

	private SpirvType? TryReadType(SpirvInstruction instruction)
	{
		switch (instruction.Op)
		{
			case SpirvOp.TypeVoid:
				return new SpirvType(instruction[0], SpirvTypeKind.Void);
			case SpirvOp.TypeBool:
				return SpirvType.Scalar(instruction[0], SpirvTypeKind.Bool, 32, false);
			case SpirvOp.TypeInt:
				return SpirvType.Scalar(instruction[0], SpirvTypeKind.Int, (int)instruction[1], instruction[2] != 0);
			case SpirvOp.TypeFloat:
				return SpirvType.Scalar(instruction[0], SpirvTypeKind.Float, (int)instruction[1], false);
			case SpirvOp.TypeVector:
				return SpirvType.Composite(instruction[0], SpirvTypeKind.Vector, instruction[1], (int)instruction[2]);
			case SpirvOp.TypeMatrix:
				return SpirvType.Composite(instruction[0], SpirvTypeKind.Matrix, instruction[1], (int)instruction[2]);
			case SpirvOp.TypeImage:
				return SpirvType.Image(instruction[0], instruction[1], (SpirvDim)instruction[2], instruction[3], instruction[4] != 0, instruction[5] != 0, instruction[6]);
			case SpirvOp.TypeSampler:
				return new SpirvType(instruction[0], SpirvTypeKind.Sampler);
			case SpirvOp.TypeSampledImage:
				return SpirvType.Composite(instruction[0], SpirvTypeKind.SampledImage, instruction[1], 0);
			case SpirvOp.TypeArray:
				{
					int length = TryGetConstantValue(instruction[2], out uint value) ? (int)Math.Min(value, int.MaxValue) : 0;
					return SpirvType.Composite(instruction[0], SpirvTypeKind.Array, instruction[1], length);
				}
			case SpirvOp.TypeRuntimeArray:
				return SpirvType.Composite(instruction[0], SpirvTypeKind.RuntimeArray, instruction[1], 0);
			case SpirvOp.TypeStruct:
				return SpirvType.Struct(instruction[0], instruction.GetOperands(1).ToArray());
			case SpirvOp.TypePointer:
				return SpirvType.Pointer(instruction[0], (SpirvStorageClass)instruction[1], instruction[2]);
			case SpirvOp.TypeFunction:
				return SpirvType.Function(instruction[0], instruction[1], instruction.GetOperands(2).ToArray());
			default:
				return null;
		}
	}
}

/// <summary>
/// A SPIR-V entry point.
/// </summary>
/// <param name="Model">The execution model, which is the shader stage.</param>
/// <param name="Function">The id of the entry function.</param>
/// <param name="Name">The entry point name.</param>
/// <param name="Interface">The ids of the global variables the entry point uses as inputs and outputs.</param>
internal sealed record class SpirvEntryPoint(SpirvExecutionModel Model, uint Function, string Name, uint[] Interface);

/// <summary>
/// A SPIR-V function and its blocks.
/// </summary>
/// <param name="Id">The function id.</param>
/// <param name="ResultType">The return type id.</param>
/// <param name="Declaration">The OpFunction instruction.</param>
internal sealed record class SpirvFunction(uint Id, uint ResultType, SpirvInstruction Declaration)
{
	/// <summary>
	/// The OpFunctionParameter instructions.
	/// </summary>
	public List<SpirvInstruction> Parameters { get; } = [];

	/// <summary>
	/// The blocks in module order; the first one is the entry block.
	/// </summary>
	public List<SpirvBlock> Blocks { get; } = [];
}

/// <summary>
/// A SPIR-V basic block.
/// </summary>
/// <param name="Label">The label id.</param>
internal sealed record class SpirvBlock(uint Label)
{
	/// <summary>
	/// The instructions after the label, ending with the merge instruction (if any) and the terminator.
	/// </summary>
	public List<SpirvInstruction> Instructions { get; } = [];

	/// <summary>
	/// The terminator.
	/// </summary>
	public SpirvInstruction Terminator => Instructions.Count > 0 ? Instructions[^1] : throw new SpirvException($"Block %{Label} is empty.");

	/// <summary>
	/// The OpSelectionMerge or OpLoopMerge before the terminator, or null.
	/// </summary>
	public SpirvInstruction? Merge => Instructions.Count > 1 && Instructions[^2].Op is SpirvOp.SelectionMerge or SpirvOp.LoopMerge ? Instructions[^2] : null;
}
