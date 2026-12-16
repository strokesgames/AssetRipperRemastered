using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The pointer an id stands for.
	/// </summary>
	private AccessPath ResolvePointer(uint id)
	{
		if (paths.TryGetValue(id, out AccessPath? path))
		{
			return path;
		}
		if (variables.ContainsKey(id))
		{
			return new AccessPath(id, []);
		}
		throw new SpirvException($"%{id} is not a pointer the converter knows.");
	}

	private void ConvertAccessChain(SpirvInstruction instruction)
	{
		AccessPath basePath = ResolvePointer(instruction[2]);
		PathIndex[] indices = new PathIndex[basePath.Indices.Length + instruction.OperandCount - 3];
		basePath.Indices.CopyTo(indices, 0);
		for (int i = 3; i < instruction.OperandCount; i++)
		{
			uint index = instruction[i];
			indices[basePath.Indices.Length + i - 3] = module.TryGetConstantValue(index, out uint constant)
				? PathIndex.FromConstant(constant)
				: PathIndex.FromId(index);
		}
		paths[instruction[1]] = new AccessPath(basePath.Root, indices);
	}

	/// <summary>
	/// The operand of the place <paramref name="path"/> points to, for reading or writing a scalar or vector.
	/// </summary>
	/// <returns>The operand, or null when the place cannot be represented.</returns>
	private UsilOperand? GetLocation(AccessPath path, out Variable variable)
	{
		variable = variables[path.Root];
		SpirvType type = variable.Type;
		int position = 0;
		if (variable.Kind == VariableKind.PerVertex)
		{
			if (path.Indices.Length == 0 || !path.Indices[0].IsConstant || !variable.Members!.TryGetValue((int)path.Indices[0].Constant, out Variable? memberVariable))
			{
				return null;
			}
			variable = memberVariable;
			type = memberVariable.Type;
			position = 1;
		}

		if (variable.SpecialOperand != UsilOperandType.None && IsSingleElementArrayIndex(variable, path, position))
		{
			// The coverage mask is an array of one word in SPIR-V and one uint in Direct3D.
			position++;
		}

		switch (variable.Kind)
		{
			case VariableKind.Temporary:
			case VariableKind.Input:
			case VariableKind.Output:
				{
					int count = GetComponentCount(type);
					int[] lanes = Lanes(count);
					if (position < path.Indices.Length)
					{
						PathIndex component = path.Indices[position];
						if (position + 1 != path.Indices.Length || type.Kind != SpirvTypeKind.Vector || !component.IsConstant || component.Constant >= count)
						{
							return null;
						}
						lanes = [(int)component.Constant];
					}
					UsilOperandType operandType = variable.Kind switch
					{
						VariableKind.Input when variable.SpecialOperand != UsilOperandType.None => variable.SpecialOperand,
						VariableKind.Input => UsilOperandType.InputRegister,
						VariableKind.Output when variable.SpecialOperand != UsilOperandType.None => variable.SpecialOperand,
						VariableKind.Output => UsilOperandType.OutputRegister,
						_ => UsilOperandType.TempRegister,
					};
					if (variable.Kind == VariableKind.Temporary && variable.Register < 0)
					{
						variable.Register = AllocateTemporary();
						variableRegisters.Add(variable.Register);
					}
					UsilOperand operand = RegisterOperand(operandType, Math.Max(variable.Register, 0), lanes);
					if (variable.SpecialOperand != UsilOperandType.None)
					{
						// The coverage mask and stencil reference are uint registers, written and read without conversion.
						operand.ValueKind = variable.ValueKind;
					}
					return operand;
				}
			case VariableKind.Indexable:
			case VariableKind.ImmediateArray:
				{
					if (position >= path.Indices.Length)
					{
						return null;
					}
					SpirvType element = module.GetType(variable.Type.ElementType);
					UsilOperand operand = variable.Kind == VariableKind.Indexable
						? RegisterOperand(UsilOperandType.IndexableTempRegister, variable.Register, Lanes(GetComponentCount(element)))
						: RegisterOperand(UsilOperandType.ImmediateConstantBuffer, 0, Lanes(GetComponentCount(element)));
					if (variable.Kind == VariableKind.ImmediateArray)
					{
						operand.ValueKind = UsilValueKind.UInt;
					}
					SetIndex(operand, path.Indices[position]);
					if (position + 1 < path.Indices.Length)
					{
						PathIndex component = path.Indices[position + 1];
						if (position + 2 != path.Indices.Length || element.Kind != SpirvTypeKind.Vector || !component.IsConstant || component.Constant >= element.Count)
						{
							return null;
						}
						operand.Mask = [(int)component.Constant];
					}
					return operand;
				}
			case VariableKind.UniformBlock:
				return GetUniformLocation(variable, path);
			default:
				return null;
		}
	}

	/// <summary>
	/// Sets the constant or dynamic array index of an operand.
	/// </summary>
	private void SetIndex(UsilOperand operand, PathIndex index)
	{
		if (index.IsConstant)
		{
			operand.ArrayIndex = (int)index.Constant;
		}
		else
		{
			operand.ArrayRelative = Read(index.Id, 1);
		}
	}

	/// <summary>
	/// A place in a uniform block: its byte offset, dynamic array indices, type and the struct member that holds it.
	/// </summary>
	private sealed class UniformPlace
	{
		/// <summary>
		/// Creates the place of a whole block of type <paramref name="type"/>.
		/// </summary>
		public UniformPlace(SpirvType type)
		{
			Type = type;
		}

		public int Offset { get; set; }
		public List<(uint Index, int RowStride, int Subtracted)> Dynamic { get; } = [];
		public SpirvType Type { get; set; }
		public uint Parent { get; set; }
		public int Member { get; set; }

		/// <summary>
		/// The column of a row-major matrix that the last index selected, whose components are not contiguous; or -1.
		/// </summary>
		public int RowMajorColumn { get; set; } = -1;
	}

	/// <summary>
	/// Follows an access chain into a uniform block, adding up member offsets and array strides.
	/// </summary>
	private UniformPlace? WalkUniform(Variable variable, AccessPath path)
	{
		UniformPlace place = new(variable.Type);
		foreach (PathIndex index in path.Indices)
		{
			SpirvType type = place.Type;
			switch (type.Kind)
			{
				case SpirvTypeKind.Struct:
					{
						if (!index.IsConstant || index.Constant >= type.Members.Length)
						{
							return null;
						}
						int memberIndex = (int)index.Constant;
						place.Offset += (int)(module.GetMemberDecorationValue(type.Id, memberIndex, SpirvDecoration.Offset) ?? 0);
						place.Parent = type.Id;
						place.Member = memberIndex;
						place.Type = module.GetType(type.Members[memberIndex]);
					}
					break;
				case SpirvTypeKind.Array:
				case SpirvTypeKind.RuntimeArray:
					{
						int stride = (int)(module.GetDecorationValue(type.Id, SpirvDecoration.ArrayStride) ?? 16);
						if (index.IsConstant)
						{
							place.Offset += (int)index.Constant * stride;
						}
						else if (stride % 16 == 0)
						{
							(uint dynamicIndex, int constantIndex, int subtracted) = SplitIndexOffset(index.Id);
							place.Offset += constantIndex * stride;
							place.Dynamic.Add((dynamicIndex, stride / 16, subtracted));
						}
						else
						{
							return null;
						}
						place.Type = module.GetType(type.ElementType);
					}
					break;
				case SpirvTypeKind.Matrix:
					{
						if (!index.IsConstant)
						{
							return null;
						}
						int stride = (int)(module.GetMemberDecorationValue(place.Parent, place.Member, SpirvDecoration.MatrixStride) ?? 16);
						if (module.HasMemberDecoration(place.Parent, place.Member, SpirvDecoration.RowMajor))
						{
							// Column k of a row-major matrix is component k of every row.
							place.RowMajorColumn = (int)index.Constant;
						}
						else
						{
							place.Offset += (int)index.Constant * stride;
						}
						place.Type = module.GetType(type.ElementType);
					}
					break;
				case SpirvTypeKind.Vector:
					{
						if (!index.IsConstant)
						{
							return null;
						}
						if (place.RowMajorColumn >= 0)
						{
							int stride = (int)(module.GetMemberDecorationValue(place.Parent, place.Member, SpirvDecoration.MatrixStride) ?? 16);
							place.Offset += (int)index.Constant * stride + place.RowMajorColumn * 4;
							place.RowMajorColumn = -1;
						}
						else
						{
							place.Offset += (int)index.Constant * 4;
						}
						place.Type = module.GetType(type.ElementType);
					}
					break;
				default:
					return null;
			}
		}
		return place;
	}

	/// <summary>
	/// The constant buffer operand of a scalar or vector in a uniform block: its 16-byte row, the components in the row, and
	/// a relative row index for dynamic array indices.
	/// </summary>
	private UsilOperand? GetUniformLocation(Variable variable, AccessPath path)
	{
		UniformPlace? place = WalkUniform(variable, path);
		if (place is null || place.RowMajorColumn >= 0)
		{
			return null;
		}
		int count = GetComponentCount(place.Type);
		if (count == 0)
		{
			return null;
		}
		return UniformOperand(variable, place.Offset, count, place.Dynamic.Count > 0 ? BuildRowIndex(place.Dynamic) : null);
	}

	/// <summary>
	/// The constant buffer operand of <paramref name="count"/> components at a byte offset of a uniform block, with the
	/// offset moved where the merged <c>$Globals</c> puts it.
	/// </summary>
	private UsilOperand? UniformOperand(Variable variable, int offset, int count, UsilOperand? relative)
	{
		(uint set, uint binding) = variable.Binding;
		if (!bindings.TryGetConstantBuffer(set, binding, offset, out int register, out int newOffset))
		{
			register = variable.Register;
			newOffset = offset;
		}
		int firstLane = (newOffset % 16) / 4;
		if (firstLane + count > 4)
		{
			return null;
		}
		UsilOperand operand = RegisterOperand(UsilOperandType.ConstantBuffer, register, Enumerable.Range(firstLane, count).ToArray());
		operand.ArrayIndex = newOffset / 16;
		operand.ArrayRelative = relative is null ? null : Copy(relative);
		return operand;
	}

	/// <summary>
	/// Loads a matrix from a uniform block as its contiguous vectors: the columns of a column-major matrix, or the rows of a
	/// row-major one (marked with <see cref="SpirvValue.RowMatrix"/>), which is how FXC reads matrices too.
	/// </summary>
	private SpirvValue? LoadUniformMatrix(Variable variable, AccessPath path)
	{
		UniformPlace? place = WalkUniform(variable, path);
		if (place is null || place.Type.Kind != SpirvTypeKind.Matrix || place.RowMajorColumn >= 0)
		{
			return null;
		}
		SpirvType matrix = place.Type;
		int rows = module.GetType(matrix.ElementType).Count;
		int columns = matrix.Count;
		bool rowMajor = module.HasMemberDecoration(place.Parent, place.Member, SpirvDecoration.RowMajor);
		int stride = (int)(module.GetMemberDecorationValue(place.Parent, place.Member, SpirvDecoration.MatrixStride) ?? 16);
		(int vectors, int size) = rowMajor ? (rows, columns) : (columns, rows);
		UsilOperand? relative = place.Dynamic.Count > 0 ? BuildRowIndex(place.Dynamic) : null;
		SpirvValue[] elements = new SpirvValue[vectors];
		for (int i = 0; i < vectors; i++)
		{
			UsilOperand? operand = UniformOperand(variable, place.Offset + i * stride, size, relative);
			if (operand is null)
			{
				return null;
			}
			if (relative is not null)
			{
				UsilOperand copy = NewTemporary(size);
				EmitMove(copy, operand);
				operand = Copy(copy);
			}
			elements[i] = new SpirvValue(operand, GetKind(matrix));
		}
		return new SpirvValue(elements, rowMajor);
	}

	/// <summary>
	/// Loads column <see cref="UniformPlace.RowMajorColumn"/> of a row-major matrix, one component from each row.
	/// </summary>
	private UsilOperand? LoadRowMajorColumn(Variable variable, AccessPath path, SpirvInstruction instruction)
	{
		UniformPlace? place = WalkUniform(variable, path);
		if (place is null || place.RowMajorColumn < 0 || place.Type.Kind != SpirvTypeKind.Vector)
		{
			return null;
		}
		int stride = (int)(module.GetMemberDecorationValue(place.Parent, place.Member, SpirvDecoration.MatrixStride) ?? 16);
		UsilOperand? relative = place.Dynamic.Count > 0 ? BuildRowIndex(place.Dynamic) : null;
		UsilOperand dest = DefineResult(instruction);
		for (int row = 0; row < place.Type.Count; row++)
		{
			UsilOperand? source = UniformOperand(variable, place.Offset + row * stride + place.RowMajorColumn * 4, 1, relative);
			if (source is null)
			{
				return null;
			}
			EmitMove(RegisterOperand(UsilOperandType.TempRegister, dest.RegisterIndex, [row]), source);
		}
		return dest;
	}

	/// <summary>
	/// Combines dynamic array indices into one relative row index, multiplying each by its rows per element.
	/// </summary>
	private UsilOperand BuildRowIndex(List<(uint Index, int RowStride, int Subtracted)> dynamic)
	{
		UsilOperand? sum = null;
		foreach ((uint index, int rowStride, int subtracted) in dynamic)
		{
			UsilOperand term = SubtractIndexOffset(Read(index, 1), subtracted);
			if (rowStride == 1 && sum is null)
			{
				sum = term;
				continue;
			}
			UsilOperand result = NewTemporary(1);
			if (rowStride == 1)
			{
				EmitInteger(UsilInstructionType.Add, false, result, term, sum!);
			}
			else if (sum is null)
			{
				EmitInteger(UsilInstructionType.Multiply, false, result, term, IntImmediate(rowStride));
			}
			else
			{
				EmitInteger(UsilInstructionType.MultiplyAdd, false, result, term, IntImmediate(rowStride), sum);
			}
			sum = Copy(result);
		}
		return sum!;
	}

	private void ConvertLoad(SpirvInstruction instruction)
	{
		uint id = instruction[1];
		AccessPath path = ResolvePointer(instruction[2]);
		Variable root = variables[path.Root];
		SpirvType resultType = GetResultType(instruction);
		switch (root.Kind)
		{
			case VariableKind.Resource:
				values[id] = root.Resource!;
				return;
			case VariableKind.Constant:
				values[id] = path.Indices.Length == 0 ? root.ConstantValue! : Immediate([0], GetKind(resultType));
				return;
			case VariableKind.Unsupported:
				Unsupported(instruction, "the variable is not supported");
				values[id] = CreateZero(resultType);
				return;
			case VariableKind.StorageBuffer:
				if (!TryLoadStorage(root, path, instruction))
				{
					Unsupported(instruction, "the storage buffer access cannot be represented");
					values[id] = CreateZero(resultType);
				}
				return;
			case VariableKind.GroupShared:
				if (!TryLoadGroupShared(root, path, instruction))
				{
					Unsupported(instruction, "the thread group shared memory access cannot be represented");
					values[id] = CreateZero(resultType);
				}
				return;
		}

		if (resultType.Kind == SpirvTypeKind.Matrix && root.Kind == VariableKind.UniformBlock && LoadUniformMatrix(root, path) is { } matrix)
		{
			values[id] = matrix;
			return;
		}
		if (GetComponentCount(resultType) == 0)
		{
			if (LoadComposite(path, resultType) is { } composite)
			{
				values[id] = composite;
			}
			else
			{
				Unsupported(instruction, $"loads of a whole {resultType.Kind} are not supported");
				values[id] = CreateZero(resultType);
			}
			return;
		}

		UsilOperand? location = GetLocation(path, out Variable variable);
		if (location is null && root.Kind == VariableKind.UniformBlock && LoadRowMajorColumn(root, path, instruction) is not null)
		{
			return;
		}
		if (location is null && TryLoadDynamicComponent(path, instruction))
		{
			return;
		}
		if (location is null)
		{
			Unsupported(instruction, "the access chain cannot be represented");
			values[id] = CreateZero(resultType);
			return;
		}
		location = RedirectFragCoord(location, variable);
		bool alias = variable.Kind switch
		{
			VariableKind.Input => true,
			VariableKind.UniformBlock or VariableKind.ImmediateArray => location.ArrayRelative is null,
			VariableKind.Temporary or VariableKind.Output => aliasLoads.Contains(id) && variable.SpecialOperand == UsilOperandType.None,
			_ => false,
		};
		if (alias)
		{
			values[id] = new SpirvValue(location, GetKind(resultType));
		}
		else
		{
			EmitMove(DefineResult(instruction), location);
		}
	}

	/// <summary>
	/// Loads a scalar or vector of 32-bit words from a storage buffer: <c>buffer[element].data[dword]</c> of a structured
	/// buffer or <c>Load4</c> at the byte address of a byte address buffer, see <see cref="TryGetStorageAddress"/>.
	/// </summary>
	private bool TryLoadStorage(Variable variable, AccessPath path, SpirvInstruction instruction)
	{
		if (TryGetStorageAddress(variable, path, out StorageAddress address) is not { } resource || address.Count != GetComponentCount(GetResultType(instruction)))
		{
			return false;
		}
		UsilOperand dest = DefineResult(instruction);
		UsilOperand buffer = RegisterOperand(variable.Writable ? UsilOperandType.UavRegister : UsilOperandType.ResourceRegister, variable.Register, Lanes(address.Count));
		if (resource.Type == UsilResourceType.StructuredBuffer)
		{
			Emit(UsilInstructionType.LoadResourceStructured, dest, address.Element!, address.ByteOffset, buffer);
		}
		else
		{
			Emit(UsilInstructionType.LoadResourceRaw, dest, address.ByteOffset, buffer);
		}
		return true;
	}

	/// <summary>
	/// Loads an array, struct or matrix element by element.
	/// </summary>
	private SpirvValue? LoadComposite(AccessPath path, SpirvType type)
	{
		EnsureStack();
		int length = type.Kind switch
		{
			SpirvTypeKind.Array or SpirvTypeKind.Matrix => type.Count,
			SpirvTypeKind.Struct => type.Members.Length,
			_ => 0,
		};
		if (length == 0 || length > 64)
		{
			return null;
		}
		SpirvValue[] elements = new SpirvValue[length];
		for (int i = 0; i < length; i++)
		{
			AccessPath elementPath = path with { Indices = [.. path.Indices, PathIndex.FromConstant((uint)i)] };
			SpirvType elementType = module.GetType(type.Kind == SpirvTypeKind.Struct ? type.Members[i] : type.ElementType);
			if (elementType.Kind == SpirvTypeKind.Matrix && variables[path.Root].Kind == VariableKind.UniformBlock && LoadUniformMatrix(variables[path.Root], elementPath) is { } matrix)
			{
				elements[i] = matrix;
			}
			else if (GetComponentCount(elementType) > 0)
			{
				UsilOperand? location = GetLocation(elementPath, out Variable variable);
				if (location is null)
				{
					return null;
				}
				if (variable.Kind != VariableKind.UniformBlock || location.ArrayRelative is not null)
				{
					UsilOperand copy = NewTemporary(location.Mask.Length);
					EmitMove(copy, location);
					location = Copy(copy);
				}
				elements[i] = new SpirvValue(location, GetKind(elementType));
			}
			else if (LoadComposite(elementPath, elementType) is { } inner)
			{
				elements[i] = inner;
			}
			else
			{
				return null;
			}
		}
		return new SpirvValue(elements);
	}

	private void ConvertStore(SpirvInstruction instruction, SpirvBlock block, int index)
	{
		if (coalesced.Contains(instruction[1]))
		{
			return;
		}
		AccessPath path = ResolvePointer(instruction[0]);
		if (IsPositionFlip(instruction, path, block, index))
		{
			RemovedPositionFlip = true;
			return;
		}
		if (TryGetUnflippedPosition(instruction, path, block, index) is { } unflipped)
		{
			RemovedPositionFlip = true;
			StoreValue(path, unflipped, instruction);
			return;
		}
		StoreValue(path, instruction[1], instruction);
	}

	/// <summary>
	/// The position before Unity's Y flip when a store writes the whole position with its Y component negated, as DXC
	/// compiles the flip: <c>CompositeInsert(-CompositeExtract(p, 1), p, 1)</c>.
	/// </summary>
	private uint? TryGetUnflippedPosition(SpirvInstruction store, AccessPath path, SpirvBlock block, int index)
	{
		if (entryPoint.Model != SpirvExecutionModel.Vertex || !IsPosition(path) || IsPositionLane(path, 1)
			|| !module.Definitions.TryGetValue(store[1], out SpirvInstruction? insert) || insert.Op != SpirvOp.CompositeInsert
			|| insert.OperandCount != 5 || insert[4] != 1
			|| !module.Definitions.TryGetValue(insert[2], out SpirvInstruction? negate) || negate.Op != SpirvOp.FNegate
			|| !module.Definitions.TryGetValue(negate[2], out SpirvInstruction? extract) || extract.Op != SpirvOp.CompositeExtract
			|| extract.OperandCount != 4 || extract[3] != 1 || !KeepsComponent(insert[3], extract[2], 1)
			|| block.Terminator.Op != SpirvOp.Return)
		{
			return null;
		}
		for (int i = index + 1; i < block.Instructions.Count; i++)
		{
			SpirvInstruction later = block.Instructions[i];
			if (later.Op == SpirvOp.Store && GetRoot(later[0]) == path.Root)
			{
				return null;
			}
		}
		return insert[3];
	}

	/// <summary>
	/// Stores the value of <paramref name="valueId"/>.
	/// </summary>
	private void StoreValue(AccessPath path, uint valueId, SpirvInstruction? instruction = null)
	{
		Variable root = variables[path.Root];
		if (root.Kind is VariableKind.Unsupported or VariableKind.Constant or VariableKind.ImmediateArray)
		{
			if (instruction is not null && root.Kind == VariableKind.Unsupported)
			{
				Unsupported(instruction, "the variable is not supported");
			}
			return;
		}
		StoreValue(path, GetValue(valueId), instruction);
	}

	/// <summary>
	/// Stores a value: one move for a scalar or vector, one move per element for a composite.
	/// </summary>
	private void StoreValue(AccessPath path, SpirvValue value, SpirvInstruction? instruction)
	{
		EnsureStack();
		if (value.Elements is not null)
		{
			SpirvValue[] elements = value.RowMatrix ? Transpose(value).Elements! : value.Elements;
			for (int i = 0; i < elements.Length; i++)
			{
				StoreValue(path with { Indices = [.. path.Indices, PathIndex.FromConstant((uint)i)] }, elements[i], instruction);
			}
			return;
		}
		if (variables[path.Root] is { Kind: VariableKind.StorageBuffer } buffer)
		{
			if (!TryStoreStorage(buffer, path, value) && instruction is not null)
			{
				Unsupported(instruction, "the storage buffer access cannot be represented");
			}
			return;
		}
		if (variables[path.Root] is { Kind: VariableKind.GroupShared } memory)
		{
			if (!TryStoreGroupShared(memory, path, value) && instruction is not null)
			{
				Unsupported(instruction, "the thread group shared memory access cannot be represented");
			}
			return;
		}
		UsilOperand? location = GetLocation(path, out Variable variable);
		if (location is null || value.Operand is null || variable.Kind is VariableKind.Input or VariableKind.UniformBlock)
		{
			if (instruction is not null)
			{
				Unsupported(instruction, "the store target cannot be represented");
			}
			return;
		}
		EmitMove(location, Resize(value.Operand, location.Mask.Length));
	}

	/// <summary>
	/// Whether a store is Unity's flip of the clip-space Y coordinate: the last write of the position in the vertex stage,
	/// storing the negated Y it just loaded.
	/// </summary>
	/// <remarks>
	/// Unity appends <c>gl_Position.y = -gl_Position.y;</c> to every Vulkan vertex program so that Direct3D style clip space
	/// works with Vulkan's viewport, whose Y axis points down. The decompiled program is compiled for Direct3D again, where
	/// the flip would turn the image upside down.
	/// </remarks>
	private bool IsPositionFlip(SpirvInstruction store, AccessPath path, SpirvBlock block, int index)
	{
		if (entryPoint.Model != SpirvExecutionModel.Vertex || !IsPositionLane(path, 1))
		{
			return false;
		}
		if (!module.Definitions.TryGetValue(store[1], out SpirvInstruction? negate) || negate.Op != SpirvOp.FNegate
			|| !module.Definitions.TryGetValue(negate[2], out SpirvInstruction? load) || load.Op != SpirvOp.Load
			|| !paths.ContainsKey(load[2]) && !variables.ContainsKey(load[2]) || !IsPositionLane(ResolvePointer(load[2]), 1))
		{
			return false;
		}
		if (block.Terminator.Op != SpirvOp.Return)
		{
			return false;
		}
		for (int i = index + 1; i < block.Instructions.Count; i++)
		{
			SpirvInstruction later = block.Instructions[i];
			if (later.Op == SpirvOp.Store && GetRoot(later[0]) == path.Root)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether <paramref name="value"/> is <paramref name="source"/> with only other components than <paramref name="lane"/> replaced.
	/// </summary>
	private bool KeepsComponent(uint value, uint source, uint lane)
	{
		for (int depth = 0; depth < 16; depth++)
		{
			if (value == source)
			{
				return true;
			}
			if (!module.Definitions.TryGetValue(value, out SpirvInstruction? insert) || insert.Op != SpirvOp.CompositeInsert || insert.OperandCount != 5 || insert[4] == lane)
			{
				return false;
			}
			value = insert[3];
		}
		return false;
	}

	private bool IsPosition(AccessPath path)
	{
		Variable variable = variables[path.Root];
		if (variable.Kind == VariableKind.PerVertex)
		{
			return path.Indices.Length > 0 && path.Indices[0].IsConstant
				&& variable.Members!.TryGetValue((int)path.Indices[0].Constant, out Variable? memberVariable) && memberVariable.BuiltIn == SpirvBuiltIn.Position;
		}
		return variable.BuiltIn == SpirvBuiltIn.Position;
	}

	private bool IsPositionLane(AccessPath path, int lane)
	{
		if (!IsPosition(path))
		{
			return false;
		}
		int componentIndex = variables[path.Root].Kind == VariableKind.PerVertex ? 1 : 0;
		return path.Indices.Length == componentIndex + 1 && path.Indices[componentIndex].IsConstant && path.Indices[componentIndex].Constant == lane;
	}

	/// <summary>
	/// Finds the loads of function, private and output variables that can be read in place instead of copied.
	/// </summary>
	/// <remarks>
	/// A load is read in place when every use of its value, and of the swizzles, extracts and copies of it, is in the same
	/// block after the load and the variable is not written between the load and the last use. A store that is itself the
	/// last use is allowed, because a move reads its source before it writes. Every operand word that equals a defined id
	/// counts as a use, which can only make the check stricter.
	/// </remarks>
	private void FindAliasLoads(SpirvFunction function)
	{
		Dictionary<uint, List<(uint Block, int Index)>> uses = [];
		foreach (SpirvBlock block in function.Blocks)
		{
			for (int i = 0; i < block.Instructions.Count; i++)
			{
				SpirvInstruction instruction = block.Instructions[i];
				if (instruction.Op == SpirvOp.Phi)
				{
					for (int k = 2; k + 1 < instruction.OperandCount; k += 2)
					{
						AddUse(uses, instruction[k], instruction[k + 1], int.MaxValue);
					}
					continue;
				}
				int first = SpirvOpInfo.HasResultType(instruction.Op) ? 2 : SpirvOpInfo.HasResult(instruction.Op) ? 1 : 0;
				for (int k = first; k < instruction.OperandCount; k++)
				{
					uint word = instruction[k];
					if (module.Definitions.ContainsKey(word))
					{
						AddUse(uses, word, block.Label, i);
					}
				}
			}
		}

		foreach (SpirvBlock block in function.Blocks)
		{
			for (int i = 0; i < block.Instructions.Count; i++)
			{
				SpirvInstruction load = block.Instructions[i];
				if (load.Op != SpirvOp.Load)
				{
					continue;
				}
				uint root = GetRoot(load[2]);
				if (IsAliasableRoot(root) && CanAlias(block, i, load[1], root, uses))
				{
					aliasLoads.Add(load[1]);
				}
			}
		}
		FindCoalescedStores(function, uses);
		FindFlipInstructions(function, uses);
	}

	private static void AddUse(Dictionary<uint, List<(uint Block, int Index)>> uses, uint id, uint block, int index)
	{
		if (!uses.TryGetValue(id, out List<(uint, int)>? list))
		{
			list = [];
			uses.Add(id, list);
		}
		list.Add((block, index));
	}

	private bool CanAlias(SpirvBlock block, int loadIndex, uint loadId, uint root, Dictionary<uint, List<(uint Block, int Index)>> uses)
	{
		HashSet<uint> aliases = [loadId];
		for (int i = loadIndex + 1; i < block.Instructions.Count; i++)
		{
			SpirvInstruction instruction = block.Instructions[i];
			if (IsPureAlias(instruction, aliases))
			{
				aliases.Add(instruction[1]);
			}
		}
		int lastUse = loadIndex;
		foreach (uint alias in aliases)
		{
			if (!uses.TryGetValue(alias, out List<(uint Block, int Index)>? list))
			{
				continue;
			}
			foreach ((uint useBlock, int useIndex) in list)
			{
				if (useBlock != block.Label || useIndex == int.MaxValue || useIndex <= loadIndex)
				{
					return false;
				}
				lastUse = Math.Max(lastUse, useIndex);
			}
		}
		for (int i = loadIndex + 1; i <= lastUse && i < block.Instructions.Count; i++)
		{
			SpirvInstruction instruction = block.Instructions[i];
			bool writes = instruction.Op switch
			{
				SpirvOp.Store or SpirvOp.CopyMemory => GetRoot(instruction[0]) == root,
				SpirvOp.FunctionCall => instruction.GetOperands(3).ToArray().Any(a => GetRoot(a) == root),
				_ => false,
			};
			if (writes && !(i == lastUse && instruction.Op == SpirvOp.Store))
			{
				return false;
			}
		}
		foreach (uint alias in aliases)
		{
			if (module.Definitions[alias].Op == SpirvOp.CompositeConstruct)
			{
				aliasConstructs.Add(alias);
			}
		}
		return true;
	}

	/// <summary>
	/// Whether an instruction only renames components of a value in <paramref name="sources"/>, which the converter does
	/// without an instruction. This must agree with the conversion of those instructions.
	/// </summary>
	private bool IsPureAlias(SpirvInstruction instruction, HashSet<uint> sources)
	{
		switch (instruction.Op)
		{
			case SpirvOp.CopyObject:
			case SpirvOp.Bitcast:
				return sources.Contains(instruction[2]);
			case SpirvOp.CompositeExtract:
				return sources.Contains(instruction[2]) && instruction.OperandCount == 4 && module.GetValueType(instruction[2])?.Kind == SpirvTypeKind.Vector;
			case SpirvOp.VectorShuffle:
				return GetShuffleSource(instruction) is { } source && sources.Contains(source);
			case SpirvOp.CompositeConstruct:
				return module.GetValueType(instruction[1])?.Kind == SpirvTypeKind.Vector && instruction.GetOperands(2).ToArray().All(sources.Contains);
			default:
				return false;
		}
	}

	/// <summary>
	/// The single vector a shuffle takes all its components from, or null when it takes them from both.
	/// </summary>
	private uint? GetShuffleSource(SpirvInstruction instruction)
	{
		int firstCount = module.GetValueType(instruction[2]) is { } firstType ? GetComponentCount(firstType) : 0;
		if (firstCount == 0 && module.Definitions.TryGetValue(instruction[2], out SpirvInstruction? constant) && SpirvOpInfo.HasResultType(constant.Op))
		{
			firstCount = GetComponentCount(module.GetType(constant[0]));
		}
		bool fromFirst = false;
		bool fromSecond = false;
		for (int i = 4; i < instruction.OperandCount; i++)
		{
			uint component = instruction[i];
			if (component == uint.MaxValue)
			{
				continue;
			}
			if (component < firstCount)
			{
				fromFirst = true;
			}
			else
			{
				fromSecond = true;
			}
		}
		if (fromFirst && fromSecond)
		{
			return instruction[2] == instruction[3] ? instruction[2] : null;
		}
		return fromSecond ? instruction[3] : instruction[2];
	}

	/// <summary>
	/// The variable a pointer id points into, or 0 when it cannot be traced (such as a function parameter).
	/// </summary>
	private uint GetRoot(uint pointer)
	{
		for (int depth = 0; depth < 64; depth++)
		{
			if (!module.Definitions.TryGetValue(pointer, out SpirvInstruction? definition))
			{
				return 0;
			}
			switch (definition.Op)
			{
				case SpirvOp.Variable:
					return pointer;
				case SpirvOp.AccessChain:
				case SpirvOp.InBoundsAccessChain:
				case SpirvOp.CopyObject:
					pointer = definition[2];
					break;
				default:
					return 0;
			}
		}
		return 0;
	}

	private bool IsAliasableRoot(uint root)
	{
		if (root == 0 || !module.Definitions.TryGetValue(root, out SpirvInstruction? definition))
		{
			return false;
		}
		SpirvStorageClass storage = (SpirvStorageClass)definition[2];
		if (storage is not (SpirvStorageClass.Function or SpirvStorageClass.Private or SpirvStorageClass.Output))
		{
			return false;
		}
		SpirvType type = module.GetType(module.GetType(definition[0]).ElementType);
		return GetComponentCount(type) > 0 || (type.Kind == SpirvTypeKind.Struct && IsPerVertexBlock(type));
	}

	/// <summary>
	/// One index of an access chain: a constant or the id of a dynamic value.
	/// </summary>
	private readonly record struct PathIndex(uint Id, uint Constant, bool IsConstant)
	{
		public static PathIndex FromConstant(uint value)
		{
			return new(0, value, true);
		}

		public static PathIndex FromId(uint id)
		{
			return new(id, 0, false);
		}
	}
}
