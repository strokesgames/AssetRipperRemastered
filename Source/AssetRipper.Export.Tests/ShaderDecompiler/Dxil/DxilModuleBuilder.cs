namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Builds small DXIL modules as LLVM 3.7 bitcode, the way DXC writes them: relative operand numbering, explicit call types,
/// dx.op declarations and the dx.entryPoints metadata.
/// </summary>
/// <remarks>
/// Values are numbered when the module is built: functions first, then the module constants, then the results of the
/// entry function's instructions. Every record is written unabbreviated, which the reader handles like abbreviated ones.
/// </remarks>
internal sealed class DxilModuleBuilder
{
	private readonly List<(uint Code, ulong[] Operands, string Name)> types = [];
	private readonly List<(int ValueType, Value Initializer, Value Value)> globals = [];
	private readonly List<(string Name, int Type, bool IsDeclaration, Value Value)> functions = [];
	private readonly List<(int Type, uint Code, ulong[] Operands, Value Value, Value[] Elements)> constants = [];
	private readonly List<Instruction> instructions = [];
	private readonly List<(uint Code, Func<ulong[]> Operands)> metadata = [];
	private readonly List<(string Name, int[] Nodes)> namedMetadata = [];
	private readonly Dictionary<string, Value> operations = new(StringComparer.Ordinal);
	private readonly Dictionary<int, int> returnTypes = [];
	private int blockCount = 1;

	/// <summary>
	/// Creates a builder with the types every DXIL module has.
	/// </summary>
	public DxilModuleBuilder()
	{
		Void = AddType(2);
		Int1 = AddType(7, 1);
		Int8 = AddType(7, 8);
		Int32 = AddType(7, 32);
		Float = AddType(3);
		Int8Pointer = AddType(8, (ulong)Int8, 0);
		Handle = AddNamedStruct("dx.types.Handle", Int8Pointer);
		ConstantBufferRow = AddNamedStruct("dx.types.CBufRet.f32", Float, Float, Float, Float);
		ResourceResult = AddNamedStruct("dx.types.ResRet.f32", Float, Float, Float, Float, Int32);
		Metadata = AddType(16);
		EntryType = FunctionType(Void);
	}

	/// <summary>
	/// A value whose number is assigned when the module is built.
	/// </summary>
	public sealed class Value
	{
		/// <summary>
		/// Creates a value of type <paramref name="type"/>.
		/// </summary>
		public Value(int type)
		{
			Type = type;
		}

		private int id = -1;

		/// <summary>
		/// The value number, or that of the value it was bound to.
		/// </summary>
		public int Id
		{
			get => Target?.Id ?? id;
			set => id = value;
		}

		/// <summary>
		/// The value a forward reference stands for.
		/// </summary>
		public Value? Target { get; set; }

		/// <summary>
		/// The type table index.
		/// </summary>
		public int Type { get; }
	}

	/// <summary>
	/// An instruction record whose operands are computed from the number of the next value.
	/// </summary>
	private sealed record class Instruction(uint Code, Func<int, ulong[]> Operands, Value? Result);

	public int Void { get; }

	public int Int1 { get; }

	public int Int8 { get; }

	public int Int32 { get; }

	public int Float { get; }

	public int Int8Pointer { get; }

	public int Handle { get; }

	public int ConstantBufferRow { get; }

	public int ResourceResult { get; }

	public int Metadata { get; }

	public int EntryType { get; }

	/// <summary>
	/// Adds a type record and returns its index.
	/// </summary>
	public int AddType(uint code, params ulong[] operands)
	{
		types.Add((code, operands, string.Empty));
		return types.Count - 1;
	}

	/// <summary>
	/// Adds a named struct type.
	/// </summary>
	public int AddNamedStruct(string name, params int[] members)
	{
		types.Add((20, [0, .. members.Select(m => (ulong)m)], name));
		return types.Count - 1;
	}

	/// <summary>
	/// Adds a function type.
	/// </summary>
	public int FunctionType(int returnType, params int[] parameters)
	{
		int type = AddType(21, [0, (ulong)returnType, .. parameters.Select(p => (ulong)p)]);
		returnTypes[type] = returnType;
		return type;
	}

	/// <summary>
	/// Adds an array type.
	/// </summary>
	public int ArrayType(int count, int element)
	{
		return AddType(11, (ulong)count, (ulong)element);
	}

	/// <summary>
	/// Adds a vector type.
	/// </summary>
	public int VectorType(int count, int element)
	{
		return AddType(12, (ulong)count, (ulong)element);
	}

	/// <summary>
	/// Adds a pointer type.
	/// </summary>
	public int PointerType(int element)
	{
		return AddType(8, (ulong)element, 0);
	}

	/// <summary>
	/// Declares the entry function, which has no parameters and returns void.
	/// </summary>
	public Value DefineEntry(string name)
	{
		Value value = new(EntryType);
		functions.Add((name, EntryType, false, value));
		return value;
	}

	/// <summary>
	/// Declares <c>dx.op.<paramref name="name"/></c> once and returns it; the opcode parameter is added in front.
	/// </summary>
	public Value Operation(string name, int returnType, params int[] parameters)
	{
		if (!operations.TryGetValue(name, out Value? value))
		{
			int type = FunctionType(returnType, [Int32, .. parameters]);
			value = new Value(type);
			functions.Add(($"dx.op.{name}", type, true, value));
			operations.Add(name, value);
		}
		return value;
	}

	/// <summary>
	/// An integer constant of <paramref name="type"/> (i32 by default).
	/// </summary>
	public Value Int(long value, int? type = null)
	{
		Value result = new(type ?? Int32);
		ulong encoded = value >= 0 ? (ulong)value << 1 : ((ulong)(-value) << 1) | 1;
		constants.Add((result.Type, 4, [encoded], result, []));
		return result;
	}

	/// <summary>
	/// A float constant.
	/// </summary>
	public Value Constant(float value)
	{
		Value result = new(Float);
		constants.Add((Float, 6, [(ulong)(uint)BitConverter.SingleToInt32Bits(value)], result, []));
		return result;
	}

	/// <summary>
	/// A double constant of <paramref name="doubleType"/>, a type added with <c>AddType(4)</c>.
	/// </summary>
	public Value DoubleConstant(double value, int doubleType)
	{
		Value result = new(doubleType);
		constants.Add((doubleType, 6, [(ulong)BitConverter.DoubleToInt64Bits(value)], result, []));
		return result;
	}

	/// <summary>
	/// An undefined value of <paramref name="type"/>.
	/// </summary>
	public Value Undef(int type)
	{
		Value result = new(type);
		constants.Add((type, 3, [], result, []));
		return result;
	}

	/// <summary>
	/// A constant aggregate of <paramref name="type"/> made of other constants.
	/// </summary>
	public Value Aggregate(int type, params Value[] elements)
	{
		Value result = new(type);
		constants.Add((type, 7, [], result, elements));
		return result;
	}

	/// <summary>
	/// A constant global of <paramref name="valueType"/>, such as a static const array; the value is its address.
	/// </summary>
	public Value Global(int valueType, Value initializer)
	{
		Value result = new(PointerType(valueType));
		globals.Add((valueType, initializer, result));
		return result;
	}

	/// <summary>
	/// A constant array or vector of raw element values (integers, or the IEEE bits of floats).
	/// </summary>
	public Value Data(int type, params ulong[] elements)
	{
		Value result = new(type);
		constants.Add((type, 22, elements, result, []));
		return result;
	}

	/// <summary>
	/// A stand-in for a value defined later, such as the back-edge value of a phi; see <see cref="Bind"/>.
	/// </summary>
	public Value Forward(int type)
	{
		return new(type);
	}

	/// <summary>
	/// Makes <paramref name="forward"/> refer to <paramref name="value"/>.
	/// </summary>
	public static void Bind(Value forward, Value value)
	{
		forward.Target = value;
	}

	/// <summary>
	/// The number of basic blocks of the entry function.
	/// </summary>
	public void SetBlockCount(int count)
	{
		blockCount = count;
	}

	private Value Add(uint code, int? resultType, Func<int, ulong[]> operands)
	{
		Value? result = resultType is { } type ? new Value(type) : null;
		instructions.Add(new Instruction(code, operands, result));
		return result!;
	}

	private static ulong Relative(int next, Value value)
	{
		return unchecked((uint)(next - value.Id));
	}

	private static ulong SignedRelative(int next, Value value)
	{
		long delta = next - value.Id;
		return delta >= 0 ? (ulong)delta << 1 : ((ulong)(-delta) << 1) | 1;
	}

	/// <summary>
	/// Calls a dx.op function with an opcode and arguments.
	/// </summary>
	public Value? Call(Value function, int opcode, params Value[] arguments)
	{
		int returnType = returnTypes[function.Type];
		Value code = Int(opcode);
		Value[] all = [code, .. arguments];
		return Add(34, returnType == Void ? null : returnType,
			next => [0, 1UL << 15, (ulong)function.Type, Relative(next, function), .. all.Select(a => Relative(next, a))]);
	}

	/// <summary>
	/// A binary operation (codes as in the bitcode format: 0 add, 1 sub, 2 mul, 4 sdiv/fdiv, 10 and...).
	/// </summary>
	public Value Binary(int opcode, Value left, Value right)
	{
		return Add(2, left.Type, next => [Relative(next, left), Relative(next, right), (ulong)opcode]);
	}

	/// <summary>
	/// Reads element <paramref name="index"/> of a vector.
	/// </summary>
	public Value ExtractElement(Value vector, Value index, int elementType)
	{
		return Add(6, elementType, next => [Relative(next, vector), Relative(next, index)]);
	}

	/// <summary>
	/// Replaces element <paramref name="index"/> of a vector.
	/// </summary>
	public Value InsertElement(Value vector, Value element, Value index)
	{
		return Add(7, vector.Type, next => [Relative(next, vector), Relative(next, element), Relative(next, index)]);
	}

	/// <summary>
	/// Picks elements of two vectors by a constant mask into a vector of <paramref name="resultType"/>.
	/// </summary>
	public Value ShuffleVector(Value first, Value second, Value mask, int resultType)
	{
		return Add(8, resultType, next => [Relative(next, first), Relative(next, second), Relative(next, mask)]);
	}

	/// <summary>
	/// A comparison with the given predicate.
	/// </summary>
	public Value Compare(int predicate, Value left, Value right)
	{
		return Add(28, Int1, next => [Relative(next, left), Relative(next, right), (ulong)predicate]);
	}

	/// <summary>
	/// A cast to <paramref name="type"/>.
	/// </summary>
	public Value Cast(int opcode, Value value, int type)
	{
		return Add(3, type, next => [Relative(next, value), (ulong)type, (ulong)opcode]);
	}

	/// <summary>
	/// A select.
	/// </summary>
	public Value Select(Value condition, Value whenTrue, Value whenFalse)
	{
		return Add(29, whenTrue.Type, next => [Relative(next, whenTrue), Relative(next, whenFalse), Relative(next, condition)]);
	}

	/// <summary>
	/// Extracts member <paramref name="index"/> of a struct value.
	/// </summary>
	public Value Extract(Value aggregate, int index, int memberType)
	{
		return Add(26, memberType, next => [Relative(next, aggregate), (ulong)index]);
	}

	/// <summary>
	/// A phi node; incoming values may be defined later.
	/// </summary>
	public Value Phi(int type, params (Value Value, int Block)[] incoming)
	{
		return Add(16, type, next => [(ulong)type, .. incoming.SelectMany(i => new[] { SignedRelative(next, i.Value), (ulong)i.Block })]);
	}

	/// <summary>
	/// An alloca of <paramref name="allocatedType"/>; <paramref name="one"/> is the i32 constant 1.
	/// </summary>
	public Value Alloca(int allocatedType, int pointerType, Value one)
	{
		return Add(19, pointerType, _ => [(ulong)allocatedType, (ulong)Int32, (ulong)one.Id, (1UL << 6) | 3]);
	}

	/// <summary>
	/// An inbounds getelementptr.
	/// </summary>
	public Value ElementPointer(int sourceType, int resultType, Value pointer, params Value[] indices)
	{
		return Add(43, resultType, next => [1, (ulong)sourceType, Relative(next, pointer), .. indices.Select(i => Relative(next, i))]);
	}

	/// <summary>
	/// A load of <paramref name="type"/>.
	/// </summary>
	public Value Load(Value pointer, int type)
	{
		return Add(20, type, next => [Relative(next, pointer), (ulong)type, 3, 0]);
	}

	/// <summary>
	/// A store.
	/// </summary>
	public void Store(Value pointer, Value value)
	{
		Add(44, null, next => [Relative(next, pointer), Relative(next, value), 3, 0]);
	}

	/// <summary>
	/// An unconditional branch.
	/// </summary>
	public void Branch(int target)
	{
		Add(11, null, _ => [(ulong)target]);
	}

	/// <summary>
	/// A conditional branch.
	/// </summary>
	public void Branch(Value condition, int whenTrue, int whenFalse)
	{
		Add(11, null, next => [(ulong)whenTrue, (ulong)whenFalse, Relative(next, condition)]);
	}

	/// <summary>
	/// A switch on an i32 value; case values are constants.
	/// </summary>
	public void Switch(Value condition, int defaultTarget, params (Value Value, int Block)[] cases)
	{
		Add(12, null, next => [(ulong)Int32, Relative(next, condition), (ulong)defaultTarget, .. cases.SelectMany(c => new[] { (ulong)c.Value.Id, (ulong)c.Block })]);
	}

	/// <summary>
	/// Returns from the entry function.
	/// </summary>
	public void Return()
	{
		Add(10, null, _ => []);
	}

	/// <summary>
	/// A metadata string; returns its metadata id.
	/// </summary>
	public int MetadataString(string text)
	{
		metadata.Add((1, () => [.. text.Select(c => (ulong)c)]));
		return metadata.Count - 1;
	}

	/// <summary>
	/// A constant or function used as metadata; returns its metadata id.
	/// </summary>
	public int MetadataValue(Value value)
	{
		metadata.Add((2, () => [(ulong)value.Type, (ulong)value.Id]));
		return metadata.Count - 1;
	}

	/// <summary>
	/// A metadata node of other metadata ids (null for an empty operand); returns its metadata id.
	/// </summary>
	public int MetadataNode(params int?[] operands)
	{
		metadata.Add((3, () => [.. operands.Select(o => o is { } id ? (ulong)id + 1 : 0)]));
		return metadata.Count - 1;
	}

	/// <summary>
	/// An i32 constant as metadata.
	/// </summary>
	public int MetadataInt(long value)
	{
		return MetadataValue(Int(value));
	}

	/// <summary>
	/// Named metadata, such as dx.entryPoints.
	/// </summary>
	public void NamedMetadata(string name, params int[] nodes)
	{
		namedMetadata.Add((name, nodes));
	}

	/// <summary>
	/// Writes the module.
	/// </summary>
	public byte[] Build()
	{
		int id = 0;
		foreach ((int _, Value _, Value value) in globals)
		{
			value.Id = id++;
		}
		foreach ((string _, int _, bool _, Value value) in functions)
		{
			value.Id = id++;
		}
		foreach ((int _, uint _, ulong[] _, Value value, Value[] _) in constants)
		{
			value.Id = id++;
		}
		int firstInstruction = id;
		foreach (Instruction instruction in instructions)
		{
			if (instruction.Result is { } result)
			{
				result.Id = id++;
			}
		}

		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(8, 3);
		writer.Record(1, 1);

		writer.EnterBlock(17, 4);
		writer.Record(1, (ulong)types.Count);
		foreach ((uint code, ulong[] operands, string name) in types)
		{
			if (name.Length > 0)
			{
				writer.StringRecord(19, name);
			}
			writer.Record(code, operands);
		}
		writer.ExitBlock();

		writer.StringRecord(2, "dxil-ms-dx");
		foreach ((int valueType, Value initializer, Value _) in globals)
		{
			// GLOBALVAR: [value type, constant | explicit type, initializer id + 1, internal linkage]
			writer.Record(7, (ulong)valueType, 3, (ulong)initializer.Id + 1, 3);
		}
		foreach ((string _, int type, bool isDeclaration, Value _) in functions)
		{
			writer.Record(8, (ulong)type, 0, isDeclaration ? 1UL : 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
		}

		writer.EnterBlock(11, 4);
		int currentType = -1;
		foreach ((int type, uint code, ulong[] operands, Value _, Value[] elements) in constants)
		{
			if (type != currentType)
			{
				writer.Record(1, (ulong)type);
				currentType = type;
			}
			writer.Record(code, code == 7 ? [.. elements.Select(e => (ulong)e.Id)] : operands);
		}
		writer.ExitBlock();

		writer.EnterBlock(15, 3);
		foreach ((uint code, Func<ulong[]> operands) in metadata)
		{
			writer.Record(code, operands());
		}
		foreach ((string name, int[] nodes) in namedMetadata)
		{
			writer.StringRecord(4, name);
			writer.Record(10, [.. nodes.Select(n => (ulong)n)]);
		}
		writer.ExitBlock();

		writer.EnterBlock(14, 4);
		foreach ((string name, int _, bool _, Value value) in functions)
		{
			writer.StringRecord(1, name, (ulong)value.Id);
		}
		writer.ExitBlock();

		writer.EnterBlock(12, 4);
		writer.Record(1, (ulong)blockCount);
		int next = firstInstruction;
		foreach (Instruction instruction in instructions)
		{
			writer.Record(instruction.Code, instruction.Operands(next));
			if (instruction.Result is not null)
			{
				next++;
			}
		}
		writer.ExitBlock();

		writer.ExitBlock();
		return writer.ToArray();
	}
}
