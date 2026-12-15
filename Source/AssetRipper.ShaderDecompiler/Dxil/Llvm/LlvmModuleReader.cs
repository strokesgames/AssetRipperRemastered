using AssetRipper.ShaderDecompiler.Dxil.Bitcode;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Dxil.Llvm;

/// <summary>
/// Builds an <see cref="LlvmModule"/> from the block tree of an LLVM 3.7 bitcode file, the version DXIL is based on.
/// </summary>
/// <remarks>
/// <para>
/// Values are numbered as LLVM numbers them: global variables, functions and aliases in record order, then the module
/// constants; inside a function the arguments, the function constants and the instruction results follow. Operands are
/// stored as value ids while a block is read, because constants and phi nodes can refer to values defined later, and
/// are resolved once the block is complete. With module version 1 (which DXIL uses) instruction operands are relative
/// to the number of the instruction.
/// </para>
/// <para>
/// Only the subset of records that DXC emits is decoded. A value-producing record the reader does not know would shift
/// the numbering of every later value, so it is rejected instead of skipped.
/// </para>
/// </remarks>
internal sealed class LlvmModuleReader
{
	private const uint ConstantsBlockId = 11;
	private const uint FunctionBlockId = 12;
	private const uint ModuleBlockId = 8;
	private const uint MetadataBlockId = 15;
	private const uint TypeBlockId = 17;
	private const uint ValueSymbolTableBlockId = 14;

	private readonly LlvmModule module = new();
	private readonly List<LlvmType> types = [];
	private readonly List<LlvmValue> moduleValues = [];
	private readonly List<LlvmMetadata> metadata = [];
	private readonly Dictionary<(LlvmType, int), LlvmType> pointerTypes = [];
	private readonly Dictionary<string, int[]> namedIds = new(StringComparer.Ordinal);
	private readonly LlvmType voidType = Create(LlvmTypeKind.Void);
	private readonly LlvmType booleanType = CreateInteger(1);
	private bool relativeIds;

	/// <summary>
	/// Reads the module in <paramref name="bitcode"/>.
	/// </summary>
	/// <exception cref="DxilException">The bitcode is malformed or uses records the reader does not support.</exception>
	public static LlvmModule Read(byte[] bitcode)
	{
		List<BitcodeBlock> blocks = BitcodeParser.Parse(bitcode);
		BitcodeBlock moduleBlock = blocks.FirstOrDefault(b => b.Id == ModuleBlockId)
			?? throw new DxilException("The bitcode has no module block.");
		LlvmModuleReader reader = new();
		reader.ReadModule(moduleBlock);
		return reader.module;
	}

	private void ReadModule(BitcodeBlock block)
	{
		List<LlvmFunction> bodies = [];
		List<BitcodeBlock> functionBlocks = [];
		List<BitcodeBlock> symbolTables = [];
		foreach (object item in block.Items)
		{
			if (item is BitcodeBlock child)
			{
				switch (child.Id)
				{
					case TypeBlockId:
						ReadTypes(child);
						break;
					case ConstantsBlockId:
						ReadConstants(child, moduleValues);
						break;
					case MetadataBlockId:
						ReadMetadata(child);
						break;
					case ValueSymbolTableBlockId:
						symbolTables.Add(child);
						break;
					case FunctionBlockId:
						functionBlocks.Add(child);
						break;
				}
				continue;
			}
			BitcodeRecord record = (BitcodeRecord)item;
			switch (record.Code)
			{
				case 1:
					module.Version = (int)record.Get(0);
					relativeIds = module.Version >= 1;
					break;
				case 2:
					module.Triple = record.GetString();
					break;
				case 7:
					ReadGlobalVariable(record);
					break;
				case 8:
					{
						LlvmFunction function = ReadFunctionRecord(record);
						if (!function.IsDeclaration)
						{
							bodies.Add(function);
						}
					}
					break;
				case 9:
				case 14:
					moduleValues.Add(new LlvmOpaqueValue(GetType(record.Get(0))));
					break;
			}
		}

		foreach (LlvmGlobalVariable global in module.Globals)
		{
			if (global.InitializerId > 0)
			{
				global.Initializer = GetValue(moduleValues, global.InitializerId - 1);
			}
		}
		ResolveMetadata();
		foreach (BitcodeBlock symbolTable in symbolTables)
		{
			ReadValueSymbolTable(symbolTable, moduleValues, null);
		}
		if (functionBlocks.Count != bodies.Count)
		{
			throw new DxilException($"The module has {bodies.Count} function definitions but {functionBlocks.Count} function bodies.");
		}
		for (int i = 0; i < bodies.Count; i++)
		{
			ReadFunctionBody(functionBlocks[i], bodies[i]);
		}
	}

	private void ReadTypes(BitcodeBlock block)
	{
		string pendingName = string.Empty;
		int index = 0;
		HashSet<int> forwardReferences = [];
		foreach (BitcodeRecord record in block.Records)
		{
			if (record.Code == 1)
			{
				// NUMENTRY only sizes the table.
				continue;
			}
			if (record.Code == 19)
			{
				pendingName = record.GetString();
				continue;
			}
			LlvmType type = GetOrCreateType(index);
			switch (record.Code)
			{
				case 2:
					type.Kind = LlvmTypeKind.Void;
					break;
				case 3:
					type.Kind = LlvmTypeKind.Float;
					break;
				case 4:
					type.Kind = LlvmTypeKind.Double;
					break;
				case 5:
					type.Kind = LlvmTypeKind.Label;
					break;
				case 6:
					type.Kind = LlvmTypeKind.Opaque;
					type.Name = pendingName;
					pendingName = string.Empty;
					break;
				case 7:
					type.Kind = LlvmTypeKind.Integer;
					type.Width = (int)record.Get(0);
					break;
				case 8:
					type.Kind = LlvmTypeKind.Pointer;
					type.ElementType = GetTypeOperand(record.Get(0), index, forwardReferences);
					type.AddressSpace = (int)record.Get(1);
					pointerTypes.TryAdd((type.ElementType, type.AddressSpace), type);
					break;
				case 9:
					// FUNCTION_OLD: [vararg, attrid, retty, paramty...]
					type.Kind = LlvmTypeKind.Function;
					type.IsVarArg = record.Get(0) != 0;
					type.ElementType = GetTypeOperand(record.Get(2), index, forwardReferences);
					for (int i = 3; i < record.Operands.Length; i++)
					{
						type.Members.Add(GetTypeOperand(record.Operands[i], index, forwardReferences));
					}
					break;
				case 10:
					type.Kind = LlvmTypeKind.Half;
					break;
				case 11:
					type.Kind = LlvmTypeKind.Array;
					type.Count = (long)record.Get(0);
					type.ElementType = GetTypeOperand(record.Get(1), index, forwardReferences);
					break;
				case 12:
					type.Kind = LlvmTypeKind.Vector;
					type.Count = (long)record.Get(0);
					type.ElementType = GetTypeOperand(record.Get(1), index, forwardReferences);
					break;
				case 16:
					type.Kind = LlvmTypeKind.Metadata;
					break;
				case 18:
				case 20:
					type.Kind = LlvmTypeKind.Struct;
					if (record.Code == 20)
					{
						type.Name = pendingName;
						pendingName = string.Empty;
					}
					for (int i = 1; i < record.Operands.Length; i++)
					{
						type.Members.Add(GetTypeOperand(record.Operands[i], index, forwardReferences));
					}
					break;
				case 21:
					// FUNCTION: [vararg, retty, paramty...]
					type.Kind = LlvmTypeKind.Function;
					type.IsVarArg = record.Get(0) != 0;
					type.ElementType = GetTypeOperand(record.Get(1), index, forwardReferences);
					for (int i = 2; i < record.Operands.Length; i++)
					{
						type.Members.Add(GetTypeOperand(record.Operands[i], index, forwardReferences));
					}
					break;
				default:
					type.Kind = LlvmTypeKind.Other;
					break;
			}
			// LLVM writes the parts of a type before it; only named and opaque structs may be referred to earlier, which is
			// how a struct can hold a pointer to itself. Any other type that a type refers to ahead would let it contain itself.
			if (forwardReferences.Contains(index) && record.Code is not (6 or 20))
			{
				throw new DxilException($"Type {index} is referred to before it is defined, which only named structs may be.");
			}
			index++;
		}
	}

	/// <summary>
	/// The type that operand <paramref name="operand"/> of type table entry <paramref name="index"/> refers to, recording a
	/// reference to that entry or a later one.
	/// </summary>
	private LlvmType GetTypeOperand(ulong operand, int index, HashSet<int> forwardReferences)
	{
		int target = (int)operand;
		if (target >= index)
		{
			forwardReferences.Add(target);
		}
		return GetOrCreateType(target);
	}

	private LlvmType GetOrCreateType(int index)
	{
		if (index < 0 || index > 1_000_000)
		{
			throw new DxilException($"Type index {index} is out of range.");
		}
		while (types.Count <= index)
		{
			types.Add(new LlvmType());
		}
		return types[index];
	}

	private LlvmType GetType(ulong index)
	{
		if (index >= (ulong)types.Count)
		{
			throw new DxilException($"Type index {index} is not defined.");
		}
		return types[(int)index];
	}

	private static LlvmType Create(LlvmTypeKind kind)
	{
		LlvmType type = new();
		type.Kind = kind;
		return type;
	}

	private static LlvmType CreateInteger(int width)
	{
		LlvmType type = Create(LlvmTypeKind.Integer);
		type.Width = width;
		return type;
	}

	private LlvmType GetPointerType(LlvmType element, int addressSpace)
	{
		if (!pointerTypes.TryGetValue((element, addressSpace), out LlvmType? pointer))
		{
			pointer = Create(LlvmTypeKind.Pointer);
			pointer.ElementType = element;
			pointer.AddressSpace = addressSpace;
			pointerTypes.Add((element, addressSpace), pointer);
		}
		return pointer;
	}

	private void ReadGlobalVariable(BitcodeRecord record)
	{
		// GLOBALVAR: [type, isconst | explicitType << 1 | addrspace << 2, initid + 1, linkage, ...]
		LlvmType type = GetType(record.Get(0));
		ulong flags = record.Get(1);
		bool explicitType = (flags & 2) != 0;
		LlvmType pointerType;
		LlvmType valueType;
		if (explicitType)
		{
			valueType = type;
			pointerType = GetPointerType(type, (int)(flags >> 2));
		}
		else
		{
			pointerType = type;
			valueType = type.ElementType ?? throw new DxilException("A global variable without an explicit type is not a pointer.");
		}
		LlvmGlobalVariable global = new(pointerType, valueType);
		global.IsConstant = (flags & 1) != 0;
		global.InitializerId = (int)record.Get(2);
		module.Globals.Add(global);
		moduleValues.Add(global);
	}

	private LlvmFunction ReadFunctionRecord(BitcodeRecord record)
	{
		// FUNCTION: [type, callingconv, isproto, linkage, ...]
		LlvmType type = GetType(record.Get(0));
		LlvmType functionType = type.Kind == LlvmTypeKind.Pointer && type.ElementType is { } pointee ? pointee : type;
		if (functionType.Kind != LlvmTypeKind.Function)
		{
			throw new DxilException("A function record does not have a function type.");
		}
		LlvmFunction function = new(GetPointerType(functionType, 0), functionType);
		function.IsDeclaration = record.Get(2) != 0;
		module.Functions.Add(function);
		moduleValues.Add(function);
		return function;
	}

	private static long DecodeSigned(ulong value)
	{
		if ((value & 1) == 0)
		{
			return (long)(value >> 1);
		}
		if (value == 1)
		{
			return long.MinValue;
		}
		return -(long)(value >> 1);
	}

	private void ReadConstants(BitcodeBlock block, List<LlvmValue> values)
	{
		LlvmType current = CreateInteger(32);
		List<LlvmConstant> created = [];
		foreach (BitcodeRecord record in block.Records)
		{
			if (record.Code == 1)
			{
				current = GetType(record.Get(0));
				continue;
			}
			LlvmConstant constant;
			switch (record.Code)
			{
				case 2:
					constant = new LlvmConstant(current, LlvmConstantKind.Null);
					break;
				case 3:
					constant = new LlvmConstant(current, LlvmConstantKind.Undef);
					break;
				case 4:
				case 5:
					constant = new LlvmConstant(current, LlvmConstantKind.Integer);
					constant.Bits = unchecked((ulong)DecodeSigned(record.Get(0)));
					break;
				case 6:
					constant = new LlvmConstant(current, LlvmConstantKind.Float);
					constant.Bits = record.Get(0);
					break;
				case 7:
					constant = new LlvmConstant(current, LlvmConstantKind.Aggregate);
					constant.ElementIds = ToIds(record.Operands, 0, 1);
					break;
				case 8:
				case 9:
					constant = new LlvmConstant(current, LlvmConstantKind.String);
					constant.Data = record.Operands;
					break;
				case 10:
					// CE_BINOP: [opcode, lhs, rhs, flags]
					constant = new LlvmConstant(current, LlvmConstantKind.Binary);
					constant.ExpressionOpcode = (int)record.Get(0);
					constant.ElementIds = [(int)record.Get(1), (int)record.Get(2)];
					break;
				case 11:
					// CE_CAST: [opcode, opty, opval]
					constant = new LlvmConstant(current, LlvmConstantKind.Cast);
					constant.ExpressionOpcode = (int)record.Get(0);
					constant.ElementIds = [(int)record.Get(2)];
					break;
				case 12:
				case 20:
					{
						// CE_GEP: [pointee type], then (type, value) pairs.
						constant = new LlvmConstant(current, LlvmConstantKind.ElementPointer);
						int start = record.Operands.Length % 2 == 1 ? 1 : 0;
						constant.ElementIds = ToIds(record.Operands, start + 1, 2);
					}
					break;
				case 13:
					constant = new LlvmConstant(current, LlvmConstantKind.Select);
					constant.ElementIds = ToIds(record.Operands, 0, 1);
					break;
				case 17:
					// CE_CMP: [opty, lhs, rhs, pred]
					constant = new LlvmConstant(current, LlvmConstantKind.Compare);
					constant.ElementIds = [(int)record.Get(1), (int)record.Get(2)];
					constant.ExpressionOpcode = (int)record.Get(3);
					break;
				case 22:
					constant = new LlvmConstant(current, LlvmConstantKind.Data);
					constant.Data = record.Operands;
					break;
				default:
					constant = new LlvmConstant(current, LlvmConstantKind.Other);
					break;
			}
			values.Add(constant);
			created.Add(constant);
		}
		foreach (LlvmConstant constant in created)
		{
			if (constant.ElementIds.Length > 0)
			{
				constant.Elements = constant.ElementIds.Select(id => GetValue(values, id)).ToArray();
			}
		}
		CheckAcyclic(created);
	}

	/// <summary>
	/// Checks that no constant is a part of itself.
	/// </summary>
	/// <remarks>
	/// A constant may refer to one that comes later in the block, so the ids cannot be checked one by one. Without the check,
	/// code that follows the parts of aggregates could recurse until the stack overflows, which no handler could catch. The
	/// walk keeps its own stack for the same reason.
	/// </remarks>
	/// <exception cref="DxilException">A constant is a part of itself.</exception>
	private static void CheckAcyclic(List<LlvmConstant> constants)
	{
		// False while the parts of a constant are being walked, true once they are all done.
		Dictionary<LlvmConstant, bool> finished = [];
		Stack<(LlvmConstant Constant, int Next)> stack = [];
		foreach (LlvmConstant root in constants)
		{
			if (!finished.TryAdd(root, false))
			{
				continue;
			}
			stack.Push((root, 0));
			while (stack.Count > 0)
			{
				(LlvmConstant constant, int next) = stack.Pop();
				if (next == constant.Elements.Length)
				{
					finished[constant] = true;
					continue;
				}
				stack.Push((constant, next + 1));
				if (constant.Elements[next] is not LlvmConstant part)
				{
					continue;
				}
				if (finished.TryAdd(part, false))
				{
					stack.Push((part, 0));
				}
				else if (!finished[part])
				{
					throw new DxilException("A constant is a part of itself.");
				}
			}
		}
	}

	private static int[] ToIds(ulong[] operands, int start, int step)
	{
		List<int> ids = [];
		for (int i = start; i < operands.Length; i += step)
		{
			ids.Add((int)operands[i]);
		}
		return [.. ids];
	}

	private static LlvmValue GetValue(List<LlvmValue> values, int id)
	{
		if (id < 0 || id >= values.Count)
		{
			throw new DxilException($"Value id {id} is not defined ({values.Count} values).");
		}
		return values[id];
	}

	private void ReadMetadata(BitcodeBlock block)
	{
		string pendingName = string.Empty;
		foreach (BitcodeRecord record in block.Records)
		{
			switch (record.Code)
			{
				case 1:
					metadata.Add(new LlvmMetadataString(record.GetString()));
					break;
				case 2:
					metadata.Add(new LlvmMetadataValue((int)record.Get(1)));
					break;
				case 3:
				case 5:
					metadata.Add(new LlvmMetadataNode(record.Operands.Select(o => (int)o).ToArray()));
					break;
				case 4:
					pendingName = record.GetString();
					break;
				case 10:
					{
						List<LlvmMetadata?> operands = [];
						foreach (ulong id in record.Operands)
						{
							operands.Add(id < (ulong)metadata.Count ? metadata[(int)id] : null);
						}
						// Named nodes can refer to nodes that follow them; those are resolved with the rest.
						module.NamedMetadata[pendingName] = operands;
						namedIds[pendingName] = record.Operands.Select(o => (int)o).ToArray();
					}
					break;
				case 35:
					ReadMetadataStrings(record);
					break;
				case 6:
				case 11:
				case 36:
				case 38:
				case 39:
					break;
				default:
					metadata.Add(LlvmMetadataOther.Instance);
					break;
			}
		}
	}

	private void ReadMetadataStrings(BitcodeRecord record)
	{
		// METADATA_STRINGS: [count, offset to the characters] with a blob of VBR6 lengths followed by the characters.
		int count = (int)record.Get(0);
		int offset = (int)record.Get(1);
		byte[] blob = record.Blob ?? [];
		if (offset > blob.Length)
		{
			throw new DxilException("The metadata strings record is malformed.");
		}
		BitstreamReader lengths = new(blob.AsSpan(0, offset).ToArray());
		int position = offset;
		for (int i = 0; i < count; i++)
		{
			int length = lengths.ReadVbrInt(6);
			if (position + length > blob.Length)
			{
				throw new DxilException("A metadata string runs past the end of its record.");
			}
			metadata.Add(new LlvmMetadataString(System.Text.Encoding.UTF8.GetString(blob, position, length)));
			position += length;
		}
	}

	private void ResolveMetadata()
	{
		foreach (LlvmMetadata item in metadata)
		{
			switch (item)
			{
				case LlvmMetadataNode node:
					for (int i = 0; i < node.OperandIds.Length; i++)
					{
						int id = node.OperandIds[i];
						node.Operands[i] = id > 0 && id <= metadata.Count ? metadata[id - 1] : null;
					}
					break;
				case LlvmMetadataValue value:
					value.Value = value.ValueId >= 0 && value.ValueId < moduleValues.Count ? moduleValues[value.ValueId] : null;
					break;
			}
		}
		foreach ((string name, int[] ids) in namedIds)
		{
			module.NamedMetadata[name] = ids.Select(id => id >= 0 && id < metadata.Count ? metadata[id] : null).ToList();
		}
	}

	private static void ReadValueSymbolTable(BitcodeBlock block, List<LlvmValue> values, List<LlvmBasicBlock>? blocks)
	{
		foreach (BitcodeRecord record in block.Records)
		{
			ulong id = record.Get(0);
			switch (record.Code)
			{
				case 1 when id < (ulong)values.Count:
					values[(int)id].Name = record.GetString(1);
					break;
				case 2 when blocks is not null && id < (ulong)blocks.Count:
					blocks[(int)id].Name = record.GetString(1);
					break;
				case 3 when id < (ulong)values.Count:
					values[(int)id].Name = record.GetString(2);
					break;
			}
		}
	}

	private void ReadFunctionBody(BitcodeBlock block, LlvmFunction function)
	{
		List<LlvmValue> values = new(moduleValues);
		for (int i = 0; i < function.FunctionType.Members.Count; i++)
		{
			LlvmArgument argument = new(function.FunctionType.Members[i], i);
			function.Arguments.Add(argument);
			values.Add(argument);
		}

		List<LlvmInstruction> instructions = [];
		List<BitcodeBlock> symbolTables = [];
		int blockIndex = 0;
		foreach (object item in block.Items)
		{
			if (item is BitcodeBlock child)
			{
				switch (child.Id)
				{
					case ConstantsBlockId:
						ReadConstants(child, values);
						break;
					case ValueSymbolTableBlockId:
						symbolTables.Add(child);
						break;
				}
				continue;
			}
			BitcodeRecord record = (BitcodeRecord)item;
			switch (record.Code)
			{
				case 1:
					{
						int count = (int)Math.Min(record.Get(0), 1_000_000);
						for (int i = 0; i < count; i++)
						{
							function.Blocks.Add(new LlvmBasicBlock(i));
						}
					}
					break;
				case 33:
				case 35:
					// Debug locations.
					break;
				default:
					{
						if (blockIndex >= function.Blocks.Count)
						{
							throw new DxilException("An instruction follows the last basic block.");
						}
						LlvmBasicBlock current = function.Blocks[blockIndex];
						LlvmInstruction instruction = ReadInstruction(record, values, function, current);
						current.Instructions.Add(instruction);
						instructions.Add(instruction);
						if (instruction.Type.IsFirstClass)
						{
							values.Add(instruction);
						}
						if (instruction.IsTerminator)
						{
							blockIndex++;
						}
					}
					break;
			}
		}

		foreach (LlvmInstruction instruction in instructions)
		{
			instruction.Operands = instruction.OperandIds.Select(id => GetValue(values, id)).ToArray();
		}
		foreach (BitcodeBlock symbolTable in symbolTables)
		{
			ReadValueSymbolTable(symbolTable, values, function.Blocks);
		}
		foreach (LlvmBasicBlock basicBlock in function.Blocks)
		{
			if (basicBlock.Terminator is { } terminator)
			{
				foreach (LlvmBasicBlock target in terminator.Targets)
				{
					if (!basicBlock.Successors.Contains(target))
					{
						basicBlock.Successors.Add(target);
						target.Predecessors.Add(basicBlock);
					}
				}
			}
		}
	}

	private int ReadRelative(ulong[] record, ref int slot, int next)
	{
		if (slot >= record.Length)
		{
			throw new DxilException("An instruction record is missing an operand.");
		}
		ulong raw = record[slot++];
		return relativeIds ? (int)unchecked((uint)next - (uint)raw) : (int)raw;
	}

	private int ReadSignedRelative(ulong[] record, ref int slot, int next)
	{
		if (slot >= record.Length)
		{
			throw new DxilException("A phi record is missing an operand.");
		}
		long delta = DecodeSigned(record[slot++]);
		return relativeIds ? (int)(next - delta) : (int)delta;
	}

	private int ReadValueAndType(ulong[] record, ref int slot, int next, List<LlvmValue> values, out LlvmType type)
	{
		int id = ReadRelative(record, ref slot, next);
		if ((uint)id < (uint)next && id < values.Count)
		{
			type = values[id].Type;
		}
		else
		{
			if (slot >= record.Length)
			{
				throw new DxilException("A forward reference has no type.");
			}
			type = GetType(record[slot++]);
		}
		return id;
	}

	private LlvmBasicBlock GetBlock(LlvmFunction function, ulong index)
	{
		if (index >= (ulong)function.Blocks.Count)
		{
			throw new DxilException($"Branch target {index} is not a block of the function.");
		}
		return function.Blocks[(int)index];
	}

	private LlvmInstruction ReadInstruction(BitcodeRecord record, List<LlvmValue> values, LlvmFunction function, LlvmBasicBlock block)
	{
		ulong[] r = record.Operands;
		int next = values.Count;
		int slot = 0;
		LlvmInstruction instruction;
		switch (record.Code)
		{
			case 2:
				{
					// BINOP: [lhs, rhs, opcode, flags]
					int lhs = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int rhs = ReadRelative(r, ref slot, next);
					instruction = new LlvmInstruction(LlvmOpcode.Binary, type, block);
					instruction.SubOpcode = (int)Required(r, slot++);
					instruction.Flags = (int)(slot < r.Length ? r[slot] : 0);
					instruction.OperandIds = [lhs, rhs];
				}
				break;
			case 3:
				{
					// CAST: [value, destination type, opcode]
					int value = ReadValueAndType(r, ref slot, next, values, out _);
					LlvmType type = GetType(Required(r, slot++));
					instruction = new LlvmInstruction(LlvmOpcode.Cast, type, block);
					instruction.SubOpcode = (int)Required(r, slot);
					instruction.OperandIds = [value];
				}
				break;
			case 4:
			case 30:
			case 43:
				{
					// GEP: [inbounds, source element type, pointer, indices...]; the old forms have no type.
					LlvmType? sourceType = null;
					if (record.Code == 43)
					{
						sourceType = GetType(Required(r, 1));
						slot = 2;
					}
					List<int> ids = [];
					List<LlvmType> idTypes = [];
					while (slot < r.Length)
					{
						ids.Add(ReadValueAndType(r, ref slot, next, values, out LlvmType operandType));
						idTypes.Add(operandType);
					}
					if (ids.Count == 0)
					{
						throw new DxilException("A getelementptr has no pointer.");
					}
					LlvmType baseType = idTypes[0];
					sourceType ??= baseType.ElementType ?? throw new DxilException("A getelementptr base is not a pointer.");
					LlvmType resultElement = sourceType;
					for (int i = 2; i < ids.Count; i++)
					{
						long index = ids[i] < values.Count && values[ids[i]] is LlvmConstant { Kind: LlvmConstantKind.Integer } constant ? constant.IntegerValue : 0;
						resultElement = resultElement.GetMemberType(index) ?? throw new DxilException("A getelementptr indexes into a scalar.");
					}
					instruction = new LlvmInstruction(LlvmOpcode.ElementPointer, GetPointerType(resultElement, baseType.AddressSpace), block);
					instruction.ExplicitType = sourceType;
					instruction.OperandIds = [.. ids];
				}
				break;
			case 5:
				{
					// SELECT (old): [true value, false value, condition]
					int trueValue = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int falseValue = ReadRelative(r, ref slot, next);
					int condition = ReadRelative(r, ref slot, next);
					instruction = new LlvmInstruction(LlvmOpcode.Select, type, block);
					instruction.OperandIds = [condition, trueValue, falseValue];
				}
				break;
			case 29:
				{
					// VSELECT: [true value, false value, condition with type]
					int trueValue = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int falseValue = ReadRelative(r, ref slot, next);
					int condition = ReadValueAndType(r, ref slot, next, values, out _);
					instruction = new LlvmInstruction(LlvmOpcode.Select, type, block);
					instruction.OperandIds = [condition, trueValue, falseValue];
				}
				break;
			case 6:
				{
					int vector = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int index = ReadValueAndType(r, ref slot, next, values, out _);
					instruction = new LlvmInstruction(LlvmOpcode.ExtractElement, type.ElementType ?? voidType, block);
					instruction.OperandIds = [vector, index];
				}
				break;
			case 7:
				{
					int vector = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int element = ReadRelative(r, ref slot, next);
					int index = ReadValueAndType(r, ref slot, next, values, out _);
					instruction = new LlvmInstruction(LlvmOpcode.InsertElement, type, block);
					instruction.OperandIds = [vector, element, index];
				}
				break;
			case 8:
				{
					int first = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int second = ReadRelative(r, ref slot, next);
					int mask = ReadValueAndType(r, ref slot, next, values, out LlvmType maskType);
					LlvmType result = Create(LlvmTypeKind.Vector);
					result.ElementType = type.ElementType;
					result.Count = maskType.Count;
					instruction = new LlvmInstruction(LlvmOpcode.ShuffleVector, result, block);
					instruction.OperandIds = [first, second, mask];
				}
				break;
			case 9:
			case 28:
				{
					// CMP: [lhs, rhs, predicate]
					int lhs = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int rhs = ReadRelative(r, ref slot, next);
					LlvmType result = booleanType;
					if (type.Kind == LlvmTypeKind.Vector)
					{
						result = Create(LlvmTypeKind.Vector);
						result.ElementType = booleanType;
						result.Count = type.Count;
					}
					instruction = new LlvmInstruction(LlvmOpcode.Compare, result, block);
					instruction.SubOpcode = (int)Required(r, slot);
					instruction.OperandIds = [lhs, rhs];
				}
				break;
			case 10:
				{
					instruction = new LlvmInstruction(LlvmOpcode.Return, voidType, block);
					List<int> ids = [];
					while (slot < r.Length)
					{
						ids.Add(ReadValueAndType(r, ref slot, next, values, out _));
					}
					instruction.OperandIds = [.. ids];
				}
				break;
			case 11:
				{
					// BR: [target] or [true target, false target, condition]
					instruction = new LlvmInstruction(LlvmOpcode.Branch, voidType, block);
					if (r.Length == 1)
					{
						instruction.Targets = [GetBlock(function, r[0])];
					}
					else
					{
						instruction.Targets = [GetBlock(function, Required(r, 0)), GetBlock(function, Required(r, 1))];
						slot = 2;
						instruction.OperandIds = [ReadRelative(r, ref slot, next)];
					}
				}
				break;
			case 12:
				{
					// SWITCH: [type, condition, default target, (case value id, target)...]
					if ((Required(r, 0) >> 16) == 0x4B5)
					{
						throw new DxilException("The wide-integer switch record is not supported.");
					}
					slot = 1;
					int condition = ReadRelative(r, ref slot, next);
					List<LlvmBasicBlock> targets = [GetBlock(function, Required(r, 2))];
					List<int> ids = [condition];
					for (int i = 3; i + 1 < r.Length; i += 2)
					{
						ids.Add((int)r[i]);
						targets.Add(GetBlock(function, r[i + 1]));
					}
					instruction = new LlvmInstruction(LlvmOpcode.Switch, voidType, block);
					instruction.OperandIds = [.. ids];
					instruction.Targets = [.. targets];
				}
				break;
			case 15:
				instruction = new LlvmInstruction(LlvmOpcode.Unreachable, voidType, block);
				break;
			case 16:
				{
					// PHI: [type, (signed relative value, block)...]
					LlvmType type = GetType(Required(r, 0));
					slot = 1;
					List<int> ids = [];
					List<LlvmBasicBlock> targets = [];
					while (slot + 1 < r.Length)
					{
						ids.Add(ReadSignedRelative(r, ref slot, next));
						targets.Add(GetBlock(function, r[slot++]));
					}
					instruction = new LlvmInstruction(LlvmOpcode.Phi, type, block);
					instruction.OperandIds = [.. ids];
					instruction.Targets = [.. targets];
				}
				break;
			case 19:
				{
					// ALLOCA: [type, size type, size (absolute id), alignment | explicit type << 6]
					LlvmType type = GetType(Required(r, 0));
					bool explicitType = ((Required(r, 3) >> 6) & 1) != 0;
					LlvmType allocated = explicitType ? type : type.ElementType ?? throw new DxilException("An alloca type is not a pointer.");
					instruction = new LlvmInstruction(LlvmOpcode.Alloca, GetPointerType(allocated, 0), block);
					instruction.ExplicitType = allocated;
					instruction.OperandIds = [(int)Required(r, 2)];
				}
				break;
			case 20:
				{
					// LOAD: [pointer, (type), alignment, volatile]
					int pointer = ReadValueAndType(r, ref slot, next, values, out LlvmType pointerType);
					LlvmType type = slot + 3 == r.Length
						? GetType(r[slot])
						: pointerType.ElementType ?? throw new DxilException("A load operand is not a pointer.");
					instruction = new LlvmInstruction(LlvmOpcode.Load, type, block);
					instruction.OperandIds = [pointer];
				}
				break;
			case 24:
			case 44:
				{
					// STORE: [pointer, value, alignment, volatile]; the old form has no value type.
					int pointer = ReadValueAndType(r, ref slot, next, values, out _);
					int value = record.Code == 44 ? ReadValueAndType(r, ref slot, next, values, out _) : ReadRelative(r, ref slot, next);
					instruction = new LlvmInstruction(LlvmOpcode.Store, voidType, block);
					instruction.OperandIds = [pointer, value];
				}
				break;
			case 26:
				{
					// EXTRACTVAL: [aggregate, indices...]
					int aggregate = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					List<long> indices = [];
					while (slot < r.Length)
					{
						long index = (long)r[slot++];
						indices.Add(index);
						type = type.GetMemberType(index) ?? throw new DxilException("An extractvalue index is out of range.");
					}
					instruction = new LlvmInstruction(LlvmOpcode.ExtractValue, type, block);
					instruction.Indices = [.. indices];
					instruction.OperandIds = [aggregate];
				}
				break;
			case 27:
				{
					// INSERTVAL: [aggregate, value, indices...]
					int aggregate = ReadValueAndType(r, ref slot, next, values, out LlvmType type);
					int value = ReadValueAndType(r, ref slot, next, values, out _);
					List<long> indices = [];
					while (slot < r.Length)
					{
						indices.Add((long)r[slot++]);
					}
					instruction = new LlvmInstruction(LlvmOpcode.InsertValue, type, block);
					instruction.Indices = [.. indices];
					instruction.OperandIds = [aggregate, value];
				}
				break;
			case 34:
				instruction = ReadCall(r, values, function, block);
				break;
			case 36:
				instruction = new LlvmInstruction(LlvmOpcode.Fence, voidType, block);
				break;
			case 38:
				{
					// ATOMICRMW: [pointer, value, operation, volatile, ordering, scope]
					int pointer = ReadValueAndType(r, ref slot, next, values, out LlvmType pointerType);
					int value = ReadRelative(r, ref slot, next);
					instruction = new LlvmInstruction(LlvmOpcode.AtomicReadModifyWrite, pointerType.ElementType ?? voidType, block);
					instruction.SubOpcode = (int)Required(r, slot);
					instruction.OperandIds = [pointer, value];
				}
				break;
			case 37:
			case 46:
				{
					// CMPXCHG: [pointer, compare, new value, ...] returning { value, i1 }.
					int pointer = ReadValueAndType(r, ref slot, next, values, out LlvmType pointerType);
					int compare = record.Code == 46 ? ReadValueAndType(r, ref slot, next, values, out _) : ReadRelative(r, ref slot, next);
					int replacement = ReadRelative(r, ref slot, next);
					LlvmType result = Create(LlvmTypeKind.Struct);
					result.Members.Add(pointerType.ElementType ?? voidType);
					result.Members.Add(booleanType);
					instruction = new LlvmInstruction(LlvmOpcode.CompareExchange, result, block);
					instruction.OperandIds = [pointer, compare, replacement];
				}
				break;
			default:
				throw new DxilException(string.Create(CultureInfo.InvariantCulture, $"Instruction record {record.Code} is not supported."));
		}
		return instruction;
	}

	private LlvmInstruction ReadCall(ulong[] r, List<LlvmValue> values, LlvmFunction function, LlvmBasicBlock block)
	{
		// CALL: [attributes, calling convention flags, (fast-math flags), (function type), callee, arguments...]
		int next = values.Count;
		ulong flags = Required(r, 1);
		int slot = 2;
		if (((flags >> 17) & 1) != 0)
		{
			slot++;
		}
		LlvmType? functionType = null;
		if (((flags >> 15) & 1) != 0)
		{
			functionType = GetType(Required(r, slot++));
		}
		int callee = ReadValueAndType(r, ref slot, next, values, out LlvmType calleeType);
		functionType ??= calleeType.ElementType;
		if (functionType is null || functionType.Kind != LlvmTypeKind.Function)
		{
			throw new DxilException("A call does not have a function type.");
		}
		List<int> ids = [];
		foreach (LlvmType parameter in functionType.Members)
		{
			if (parameter.Kind == LlvmTypeKind.Label)
			{
				slot++;
				continue;
			}
			ids.Add(ReadRelative(r, ref slot, next));
		}
		while (functionType.IsVarArg && slot < r.Length)
		{
			ids.Add(ReadValueAndType(r, ref slot, next, values, out _));
		}
		ids.Add(callee);
		LlvmInstruction instruction = new(LlvmOpcode.Call, functionType.ElementType ?? voidType, block);
		instruction.OperandIds = [.. ids];
		return instruction;
	}

	private static ulong Required(ulong[] record, int index)
	{
		if (index >= record.Length)
		{
			throw new DxilException("An instruction record is too short.");
		}
		return record[index];
	}
}
