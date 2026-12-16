using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Converts one entry point of a SPIR-V module to a USIL program, in the same register form the DXBC converter produces.
/// </summary>
/// <remarks>
/// <para>
/// Every SPIR-V value that needs storage gets its own temporary register, written once by its defining instruction (and again
/// each time a loop runs it). Function and private variables are registers too, arrays are indexable temporaries, inputs and
/// outputs are the input and output registers of the signature, and uniform blocks are read as constant buffer registers at
/// their member offsets, so the USIL passes name them from Unity's parameters exactly as for DXBC. Swizzles, extracts, copies,
/// bitcasts, constants and reads of inputs and uniforms need no instruction: they become operands of their users. Loads of
/// variables do too when no store can change the variable before the last use (see <see cref="FindAliasLoads"/>).
/// </para>
/// <para>
/// A value that is only computed to be stored to a variable is computed in the variable's register (see
/// <see cref="FindCoalescedStores"/>), constant arrays become the immediate constant buffer, and the temporaries that remain are
/// numbered densely at the end, so the output reads like the HLSLcc code it was compiled from.
/// </para>
/// <para>
/// Control flow is rebuilt from the structured merge instructions (see the control flow part), phi nodes become copies at the
/// end of each predecessor, and function calls are inlined. Bools are kept as DXBC keeps them: all bits set or clear.
/// Instructions without a translation are listed in <see cref="UShaderProgram.UnsupportedInstructions"/> and replaced by an
/// error comment, so one unknown instruction does not lose the whole stage.
/// </para>
/// </remarks>
internal sealed partial class SpirvToUsil
{
	private readonly SpirvModule module;
	private readonly SpirvEntryPoint entryPoint;
	private readonly VulkanBindings bindings;
	private readonly VulkanInterface stageInterface;
	private readonly Dictionary<uint, SpirvValue> values = [];
	private readonly Dictionary<uint, int> registers = [];
	private readonly Dictionary<uint, Variable> variables = [];
	private readonly Dictionary<uint, AccessPath> paths = [];
	private readonly Dictionary<uint, SpirvBlock> blocks = [];
	private readonly Dictionary<uint, List<SpirvInstruction>> phisByBlock = [];
	private readonly HashSet<uint> aliasLoads = [];
	private readonly HashSet<uint> aliasConstructs = [];
	private readonly HashSet<int> comparisonSamplers = [];
	private readonly HashSet<int> variableRegisters = [];
	private readonly Dictionary<uint, uint> coalescedStores = [];
	private readonly HashSet<uint> coalesced = [];
	private readonly HashSet<uint> skipped = [];
	private readonly Dictionary<uint, uint> constantArrays = [];
	private readonly HashSet<int> subpassImages = [];
	private int fragmentPositionRegister = -1;
	private bool hasImmediateArray;
	private readonly uint glslStd450;
	private int temporaryCount;
	private int indexableCount;
	private int inputRegisterCount;
	private int outputRegisterCount;

	/// <summary>
	/// Creates a converter for <paramref name="entryPoint"/>.
	/// </summary>
	public SpirvToUsil(SpirvModule module, SpirvEntryPoint entryPoint, VulkanBindings bindings, VulkanInterface stageInterface)
	{
		this.module = module;
		this.entryPoint = entryPoint;
		this.bindings = bindings;
		this.stageInterface = stageInterface;
		glslStd450 = module.ExtInstImports.FirstOrDefault(p => string.Equals(p.Value, "GLSL.std.450", StringComparison.Ordinal)).Key;
		foreach (SpirvFunction function in module.Functions.Values)
		{
			foreach (SpirvBlock block in function.Blocks)
			{
				blocks[block.Label] = block;
			}
		}
	}

	/// <summary>
	/// The converted program.
	/// </summary>
	public UShaderProgram Program { get; } = new();

	/// <summary>
	/// Whether Unity's flip of the clip-space Y coordinate at the end of the vertex stage was found and removed.
	/// </summary>
	public bool RemovedPositionFlip { get; private set; }

	/// <summary>
	/// Notes about approximations, such as built-ins Direct3D does not have.
	/// </summary>
	public List<string> Notes { get; } = [];

	/// <summary>
	/// Whether the program uses instructions that need shader model 5.
	/// </summary>
	public bool NeedsShaderModel5 { get; private set; }

	/// <summary>
	/// The t# registers of the normal maps whose samples are converted to the RGB form, see
	/// <see cref="UsilInstruction.ConvertsNormalMapToRgb"/>. Empty unless the caller fills it before <see cref="Convert"/>.
	/// </summary>
	public HashSet<int> NormalMapTextures { get; } = [];

	/// <summary>
	/// Converts the entry point.
	/// </summary>
	/// <exception cref="SpirvException">The module cannot be converted, for example because its control flow is not structured.</exception>
	public void Convert()
	{
		Program.ShaderFunctionType = entryPoint.Model switch
		{
			SpirvExecutionModel.Vertex => UShaderFunctionType.Vertex,
			SpirvExecutionModel.Fragment => UShaderFunctionType.Fragment,
			SpirvExecutionModel.GLCompute => UShaderFunctionType.Compute,
			_ => UShaderFunctionType.Unknown,
		};
		if (Program.ShaderFunctionType == UShaderFunctionType.Unknown)
		{
			throw new SpirvException($"{entryPoint.Model} entry points are not supported.");
		}
		if (!module.Functions.TryGetValue(entryPoint.Function, out SpirvFunction? function))
		{
			throw new SpirvException($"The entry function %{entryPoint.Function} is missing.");
		}

		FindConstantArrays();
		DeclareInterface();
		DeclareGlobals();
		foreach (SpirvFunction candidate in module.Functions.Values)
		{
			PreparePhis(candidate);
			FindAliasLoads(candidate);
		}
		InitializePhis();
		ApplyExecutionModes();
		EmitFragCoordConversion();
		EmitFunctionBody(function);
		RenumberTemporaries();

		for (int i = 0; i < temporaryCount; i++)
		{
			Program.Locals.Insert(i, new UsilLocal("float4", UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister) + i.ToString(CultureInfo.InvariantCulture), UsilLocalType.Vector4));
		}
		foreach (int sampler in Program.Samplers.Keys.ToList())
		{
			Program.Samplers[sampler] = comparisonSamplers.Contains(sampler);
		}
	}

	/// <summary>
	/// A value: an operand that reads it, or the handles of an image, or the parts of a composite.
	/// </summary>
	private sealed class SpirvValue
	{
		private SpirvValue(UsilOperand? operand, UsilValueKind kind, SpirvValue[]? elements, bool rowMatrix, int texture, int sampler, SpirvType? imageType)
		{
			Operand = operand;
			Kind = kind;
			Elements = elements;
			RowMatrix = rowMatrix;
			Texture = texture;
			Sampler = sampler;
			ImageType = imageType;
		}

		/// <summary>
		/// Creates a scalar or vector read by <paramref name="operand"/>.
		/// </summary>
		public SpirvValue(UsilOperand operand, UsilValueKind kind)
			: this(operand, kind, null, false, -1, -1, null)
		{
		}

		/// <summary>
		/// Creates an array, struct or matrix from its parts.
		/// </summary>
		public SpirvValue(SpirvValue[] elements, bool rowMatrix = false)
			: this(null, default, elements, rowMatrix, -1, -1, null)
		{
		}

		/// <summary>
		/// Creates the handles of an image, sampler or sampled image.
		/// </summary>
		/// <param name="texture">The t# register, or -1 for a sampler.</param>
		/// <param name="sampler">The s# register, or -1 for an image.</param>
		/// <param name="imageType">The image type, or null for a sampler.</param>
		public static SpirvValue ForResource(int texture, int sampler, SpirvType? imageType)
		{
			return new SpirvValue(null, default, null, false, texture, sampler, imageType);
		}

		/// <summary>
		/// The operand that reads a scalar or vector, with one mask entry or immediate per component.
		/// </summary>
		public UsilOperand? Operand { get; }

		/// <summary>
		/// The component type of a scalar or vector.
		/// </summary>
		public UsilValueKind Kind { get; }

		/// <summary>
		/// The t# register of an image or sampled image, or -1.
		/// </summary>
		public int Texture { get; }

		/// <summary>
		/// The s# register of a sampler or sampled image, or -1.
		/// </summary>
		public int Sampler { get; }

		/// <summary>
		/// The image type of an image or sampled image.
		/// </summary>
		public SpirvType? ImageType { get; }

		/// <summary>
		/// The elements of an array or struct, or the columns of a matrix (its rows when <see cref="RowMatrix"/> is set).
		/// </summary>
		public SpirvValue[]? Elements { get; }

		/// <summary>
		/// Whether <see cref="Elements"/> holds the rows of a matrix instead of its columns, as a row-major matrix in a
		/// uniform block is stored.
		/// </summary>
		public bool RowMatrix { get; }

		/// <summary>
		/// The number of components of a scalar or vector.
		/// </summary>
		public int Count => Operand?.GetValueCount() ?? 0;
	}

	/// <summary>
	/// The kind of storage a variable is converted to.
	/// </summary>
	private enum VariableKind
	{
		/// <summary>A scalar or vector in a temporary register.</summary>
		Temporary,
		/// <summary>An array of scalars or vectors in an indexable temporary.</summary>
		Indexable,
		/// <summary>A constant array, written as the immediate constant buffer.</summary>
		ImmediateArray,
		/// <summary>An input register.</summary>
		Input,
		/// <summary>An output register.</summary>
		Output,
		/// <summary>A uniform or push constant block read as a constant buffer.</summary>
		UniformBlock,
		/// <summary>A read-only storage buffer read as a structured or byte address buffer.</summary>
		StorageBuffer,
		/// <summary>An image, sampler or sampled image.</summary>
		Resource,
		/// <summary>The gl_PerVertex output block, whose members are separate outputs.</summary>
		PerVertex,
		/// <summary>A built-in Direct3D has no equivalent, read as a constant and written nowhere.</summary>
		Constant,
		/// <summary>A workgroup variable of a compute program, in thread group shared memory.</summary>
		GroupShared,
		/// <summary>A variable the converter cannot represent.</summary>
		Unsupported,
	}

	/// <summary>
	/// The converted storage of a variable.
	/// </summary>
	/// <remarks>
	/// Each kind has its own factory method, which sets the properties that kind uses; the others keep their defaults.
	/// </remarks>
	private sealed class Variable
	{
		private Variable(VariableKind kind, SpirvType type, int register, UsilValueKind valueKind, SpirvBuiltIn? builtIn)
		{
			Kind = kind;
			Type = type;
			Register = register;
			ValueKind = valueKind;
			BuiltIn = builtIn;
		}

		/// <summary>
		/// The kind of storage.
		/// </summary>
		public VariableKind Kind { get; }

		/// <summary>
		/// The register: temporary, indexable, input, output or constant buffer. A temporary gets its register when it is
		/// first used, so unused variables take none; until then it is -1.
		/// </summary>
		public int Register { get; set; }

		/// <summary>
		/// The type the variable holds (the pointee type).
		/// </summary>
		public SpirvType Type { get; }

		/// <summary>
		/// The component type of the scalars or vectors it holds.
		/// </summary>
		public UsilValueKind ValueKind { get; }

		/// <summary>
		/// The special operand type of an output without a register, such as the depth output.
		/// </summary>
		public UsilOperandType SpecialOperand { get; private set; } = UsilOperandType.None;

		/// <summary>
		/// The descriptor set and binding of a uniform block or resource.
		/// </summary>
		public (uint Set, uint Binding) Binding { get; private set; }

		/// <summary>
		/// The members of the gl_PerVertex block, by member index.
		/// </summary>
		public Dictionary<int, Variable>? Members { get; private set; }

		/// <summary>
		/// The constant value of a <see cref="VariableKind.Constant"/> built-in.
		/// </summary>
		public SpirvValue? ConstantValue { get; private set; }

		/// <summary>
		/// The built-in the variable is, or null.
		/// </summary>
		public SpirvBuiltIn? BuiltIn { get; }

		/// <summary>
		/// The resource of a <see cref="VariableKind.Resource"/> variable.
		/// </summary>
		public SpirvValue? Resource { get; private set; }

		/// <summary>
		/// A variable the converter cannot represent.
		/// </summary>
		public static Variable Unsupported(SpirvType type, SpirvBuiltIn? builtIn = null)
		{
			return new Variable(VariableKind.Unsupported, type, 0, default, builtIn);
		}

		/// <summary>
		/// A scalar or vector in a temporary register, which gets its register when it is first used.
		/// </summary>
		public static Variable Temporary(SpirvType type, UsilValueKind valueKind, SpirvBuiltIn? builtIn = null)
		{
			return new Variable(VariableKind.Temporary, type, -1, valueKind, builtIn);
		}

		/// <summary>
		/// An array in the indexable temporary <paramref name="register"/>.
		/// </summary>
		public static Variable Indexable(int register, SpirvType type, UsilValueKind valueKind)
		{
			return new Variable(VariableKind.Indexable, type, register, valueKind, null);
		}

		/// <summary>
		/// A constant array written as the immediate constant buffer.
		/// </summary>
		public static Variable ImmediateArray(SpirvType type, UsilValueKind valueKind)
		{
			return new Variable(VariableKind.ImmediateArray, type, 0, valueKind, null);
		}

		/// <summary>
		/// The input register <paramref name="register"/>.
		/// </summary>
		public static Variable Input(int register, SpirvType type, UsilValueKind valueKind, SpirvBuiltIn? builtIn = null)
		{
			return new Variable(VariableKind.Input, type, register, valueKind, builtIn);
		}

		/// <summary>
		/// The output register <paramref name="register"/>.
		/// </summary>
		public static Variable Output(int register, SpirvType type, UsilValueKind valueKind, SpirvBuiltIn? builtIn = null)
		{
			return new Variable(VariableKind.Output, type, register, valueKind, builtIn);
		}

		/// <summary>
		/// An output without a register, written to the special operand <paramref name="operandType"/>.
		/// </summary>
		public static Variable SpecialOutput(UsilOperandType operandType, SpirvType type, SpirvBuiltIn builtIn, UsilValueKind valueKind = UsilValueKind.Float)
		{
			Variable variable = new(VariableKind.Output, type, -1, valueKind, builtIn);
			variable.SpecialOperand = operandType;
			return variable;
		}

		/// <summary>
		/// An input without a register, read from the special operand <paramref name="operandType"/>.
		/// </summary>
		public static Variable SpecialInput(UsilOperandType operandType, SpirvType type, SpirvBuiltIn builtIn, UsilValueKind valueKind)
		{
			Variable variable = new(VariableKind.Input, type, 0, valueKind, builtIn);
			variable.SpecialOperand = operandType;
			return variable;
		}

		/// <summary>
		/// A built-in that reads as <paramref name="value"/> and is written nowhere.
		/// </summary>
		public static Variable Constant(SpirvType type, UsilValueKind valueKind, SpirvValue value, SpirvBuiltIn builtIn)
		{
			Variable variable = new(VariableKind.Constant, type, 0, valueKind, builtIn);
			variable.ConstantValue = value;
			return variable;
		}

		/// <summary>
		/// The gl_PerVertex output block with its <paramref name="members"/>.
		/// </summary>
		public static Variable PerVertex(SpirvType type, Dictionary<int, Variable> members)
		{
			Variable variable = new(VariableKind.PerVertex, type, 0, default, null);
			variable.Members = members;
			return variable;
		}

		/// <summary>
		/// A uniform or push constant block read as the constant buffer <paramref name="register"/>.
		/// </summary>
		public static Variable UniformBlock(int register, SpirvType type, (uint Set, uint Binding) binding)
		{
			Variable variable = new(VariableKind.UniformBlock, type, register, default, null);
			variable.Binding = binding;
			return variable;
		}

		/// <summary>
		/// A storage buffer read as the buffer in t# register <paramref name="register"/>, or in u# register
		/// <paramref name="register"/> when it is <paramref name="writable"/>.
		/// </summary>
		public static Variable StorageBuffer(int register, SpirvType type, (uint Set, uint Binding) binding, bool writable = false)
		{
			Variable variable = new(VariableKind.StorageBuffer, type, register, default, null);
			variable.Binding = binding;
			variable.Writable = writable;
			return variable;
		}

		/// <summary>
		/// Whether a storage buffer is writable, an unordered access view in Direct3D.
		/// </summary>
		public bool Writable { get; private set; }

		/// <summary>
		/// An image, sampler or sampled image with the handles <paramref name="resource"/>.
		/// </summary>
		public static Variable ForResource(SpirvType type, (uint Set, uint Binding) binding, SpirvValue resource)
		{
			Variable variable = new(VariableKind.Resource, type, 0, default, null);
			variable.Binding = binding;
			variable.Resource = resource;
			return variable;
		}

		/// <summary>
		/// A workgroup variable in the thread group shared memory register <paramref name="register"/>.
		/// </summary>
		public static Variable GroupShared(int register, SpirvType type)
		{
			return new Variable(VariableKind.GroupShared, type, register, default, null);
		}

		/// <summary>
		/// The same storage, as the built-in <paramref name="builtIn"/>.
		/// </summary>
		public Variable WithBuiltIn(SpirvBuiltIn builtIn)
		{
			return new Variable(Kind, Type, Register, ValueKind, builtIn);
		}
	}

	/// <summary>
	/// A pointer: a variable and the indices into it.
	/// </summary>
	/// <param name="Root">The variable id.</param>
	/// <param name="Indices">The indices, outermost first.</param>
	private sealed record class AccessPath(uint Root, PathIndex[] Indices);

	private SpirvType GetResultType(SpirvInstruction instruction)
	{
		return module.GetType(instruction[0]);
	}

	/// <summary>
	/// The component type a scalar or vector type is stored as.
	/// </summary>
	private UsilValueKind GetKind(SpirvType type)
	{
		SpirvType scalar = GetScalarType(type);
		return scalar.Kind switch
		{
			SpirvTypeKind.Float => UsilValueKind.Float,
			SpirvTypeKind.Int => scalar.Signed ? UsilValueKind.Int : UsilValueKind.UInt,
			SpirvTypeKind.Bool => UsilValueKind.UInt,
			_ => UsilValueKind.Float,
		};
	}

	/// <summary>
	/// The scalar type of a scalar, vector or matrix type.
	/// </summary>
	private SpirvType GetScalarType(SpirvType type)
	{
		while (type.Kind is SpirvTypeKind.Vector or SpirvTypeKind.Matrix)
		{
			type = module.GetType(type.ElementType);
		}
		return type;
	}

	/// <summary>
	/// The number of components of a scalar or vector type, or 0 for other types.
	/// </summary>
	private int GetComponentCount(SpirvType type)
	{
		return type.Kind switch
		{
			SpirvTypeKind.Bool or SpirvTypeKind.Int or SpirvTypeKind.Float => 1,
			SpirvTypeKind.Vector => type.Count,
			_ => 0,
		};
	}

	private int AllocateTemporary()
	{
		return temporaryCount++;
	}

	/// <summary>
	/// Stops a recursion over nested types or values before it overflows the stack, which no handler could catch.
	/// </summary>
	/// <remarks>
	/// The module reader rejects types and constants that contain themselves, but a module can still nest them deeply enough.
	/// </remarks>
	/// <exception cref="SpirvException">The stack is almost full.</exception>
	private static void EnsureStack()
	{
		if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
		{
			throw new SpirvException("The program nests types or values too deeply.");
		}
	}

	/// <summary>
	/// The temporary register of a result id. The same id always gets the same register, so instructions emitted twice
	/// (such as a loop's continue block written at every continue) still write one place.
	/// </summary>
	private int GetRegister(uint id)
	{
		if (!registers.TryGetValue(id, out int register))
		{
			register = AllocateTemporary();
			registers.Add(id, register);
		}
		return register;
	}

	private static int[] Lanes(int count)
	{
		return Enumerable.Range(0, count).ToArray();
	}

	/// <summary>
	/// A deep copy of an operand. Every instruction needs operands of its own, because the USIL passes change operands in
	/// place, and the copy constructor shares the arrays of immediates.
	/// </summary>
	private static UsilOperand Copy(UsilOperand operand)
	{
		UsilOperand copy = new(operand);
		copy.ImmInt = [.. operand.ImmInt];
		copy.ImmFloat = [.. operand.ImmFloat];
		return copy;
	}

	private static UsilOperand RegisterOperand(UsilOperandType type, int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}

	/// <summary>
	/// Defines the result of <paramref name="instruction"/> as a temporary register and returns the destination operand.
	/// </summary>
	private UsilOperand DefineResult(SpirvInstruction instruction)
	{
		SpirvType type = GetResultType(instruction);
		int count = GetComponentCount(type);
		if (count == 0)
		{
			throw new SpirvException($"{instruction.Op} produces a {type.Kind}, which cannot be stored in a register.");
		}
		uint id = instruction[1];
		if (coalescedStores.TryGetValue(id, out uint pointer) && TryGetStaticPath(pointer) is { } path
			&& GetLocation(path, out Variable variable) is { } location && location.Mask.Length == count
			&& variable.Kind is VariableKind.Temporary or VariableKind.Output && location.OperandType is UsilOperandType.TempRegister or UsilOperandType.OutputRegister)
		{
			// The value is only stored to a variable: compute it there directly.
			values[id] = new SpirvValue(Copy(location), GetKind(type));
			coalesced.Add(id);
			return location;
		}
		return DefineRegister(id, count, GetKind(type));
	}

	/// <summary>
	/// Defines <paramref name="id"/> as <paramref name="count"/> components of its temporary register.
	/// </summary>
	private UsilOperand DefineRegister(uint id, int count, UsilValueKind kind)
	{
		int register = GetRegister(id);
		UsilOperand dest = RegisterOperand(UsilOperandType.TempRegister, register, Lanes(count));
		values[id] = new SpirvValue(Copy(dest), kind);
		return dest;
	}

	/// <summary>
	/// The value of <paramref name="id"/>: converted earlier, or a constant.
	/// </summary>
	private SpirvValue GetValue(uint id)
	{
		if (values.TryGetValue(id, out SpirvValue? value))
		{
			return value;
		}
		if (module.Definitions.TryGetValue(id, out SpirvInstruction? definition) && CreateConstant(definition) is { } constant)
		{
			values[id] = constant;
			return constant;
		}
		throw new SpirvException($"%{id} is used before it is defined.");
	}

	/// <summary>
	/// An operand that reads <paramref name="id"/> as <paramref name="count"/> components: a scalar is repeated in every
	/// component, a longer vector is cut.
	/// </summary>
	private UsilOperand Read(uint id, int count)
	{
		SpirvValue value = GetValue(id);
		if (value.Operand is null)
		{
			throw new SpirvException($"%{id} is not a scalar or vector.");
		}
		return Resize(value.Operand, count);
	}

	/// <summary>
	/// An operand that reads <paramref name="id"/> with all its components.
	/// </summary>
	private UsilOperand Read(uint id)
	{
		SpirvValue value = GetValue(id);
		if (value.Operand is null)
		{
			throw new SpirvException($"%{id} is not a scalar or vector.");
		}
		return Copy(value.Operand);
	}

	private static UsilOperand Resize(UsilOperand operand, int count)
	{
		int available = operand.GetValueCount();
		if (available == count)
		{
			return Copy(operand);
		}
		int[] lanes = new int[count];
		for (int i = 0; i < count; i++)
		{
			lanes[i] = available == 1 ? 0 : Math.Min(i, available - 1);
		}
		return Select(operand, lanes);
	}

	/// <summary>
	/// The components <paramref name="lanes"/> of an operand.
	/// </summary>
	private static UsilOperand Select(UsilOperand operand, int[] lanes)
	{
		UsilOperand result = Copy(operand);
		switch (operand.OperandType)
		{
			case UsilOperandType.ImmediateFloat:
				result.ImmFloat = lanes.Select(l => operand.ImmFloat[l]).ToArray();
				result.Mask = Lanes(lanes.Length);
				break;
			case UsilOperandType.ImmediateInt:
				result.ImmInt = lanes.Select(l => operand.ImmInt[l]).ToArray();
				result.Mask = Lanes(lanes.Length);
				break;
			default:
				result.Mask = lanes.Select(l => operand.Mask[l]).ToArray();
				break;
		}
		return result;
	}

	private SpirvValue? CreateConstant(SpirvInstruction definition)
	{
		switch (definition.Op)
		{
			case SpirvOp.Constant:
			case SpirvOp.SpecConstant:
				{
					SpirvType type = GetResultType(definition);
					if (type.Width != 32)
					{
						throw new SpirvException($"{type.Width}-bit constants are not supported.");
					}
					return Immediate([definition[2]], GetKind(type));
				}
			case SpirvOp.ConstantTrue:
			case SpirvOp.SpecConstantTrue:
				return Immediate([uint.MaxValue], UsilValueKind.UInt);
			case SpirvOp.ConstantFalse:
			case SpirvOp.SpecConstantFalse:
				return Immediate([0], UsilValueKind.UInt);
			case SpirvOp.ConstantNull:
			case SpirvOp.Undef:
				return CreateZero(GetResultType(definition));
			case SpirvOp.SpecConstantOp:
				return FoldSpecConstantOp(definition);
			case SpirvOp.ConstantComposite:
			case SpirvOp.SpecConstantComposite:
				{
					EnsureStack();
					SpirvType type = GetResultType(definition);
					SpirvValue[] parts = new SpirvValue[definition.OperandCount - 2];
					for (int i = 0; i < parts.Length; i++)
					{
						parts[i] = GetValue(definition[2 + i]);
					}
					if (type.Kind == SpirvTypeKind.Vector)
					{
						List<uint> bits = [];
						foreach (SpirvValue part in parts)
						{
							bits.AddRange(GetImmediateBits(part.Operand!));
						}
						return Immediate([.. bits], GetKind(type));
					}
					return new SpirvValue(parts);
				}
			default:
				return null;
		}
	}

	private SpirvValue CreateZero(SpirvType type)
	{
		EnsureStack();
		int count = GetComponentCount(type);
		if (count > 0)
		{
			return Immediate(new uint[count], GetKind(type));
		}
		int length = type.Kind switch
		{
			SpirvTypeKind.Array or SpirvTypeKind.Matrix => type.Count,
			SpirvTypeKind.Struct => type.Members.Length,
			_ => 0,
		};
		SpirvValue[] elements = new SpirvValue[length];
		for (int i = 0; i < length; i++)
		{
			elements[i] = CreateZero(module.GetType(type.Kind == SpirvTypeKind.Struct ? type.Members[i] : type.ElementType));
		}
		return new SpirvValue(elements);
	}

	/// <summary>
	/// An immediate with the bits of each component.
	/// </summary>
	private static SpirvValue Immediate(uint[] bits, UsilValueKind kind)
	{
		UsilOperand operand = new();
		if (kind == UsilValueKind.Float)
		{
			operand.OperandType = UsilOperandType.ImmediateFloat;
			operand.ImmFloat = bits.Select(b => BitConverter.Int32BitsToSingle(unchecked((int)b))).ToArray();
		}
		else
		{
			operand.OperandType = UsilOperandType.ImmediateInt;
			operand.ImmInt = bits.Select(b => unchecked((int)b)).ToArray();
			operand.ValueKind = kind;
		}
		operand.Mask = Lanes(bits.Length);
		return new SpirvValue(operand, kind);
	}

	private static uint[] GetImmediateBits(UsilOperand operand)
	{
		return operand.OperandType switch
		{
			UsilOperandType.ImmediateFloat => operand.ImmFloat.Select(f => unchecked((uint)BitConverter.SingleToInt32Bits(f))).ToArray(),
			UsilOperandType.ImmediateInt => operand.ImmInt.Select(i => unchecked((uint)i)).ToArray(),
			_ => throw new SpirvException("A constant composite has a part that is not constant."),
		};
	}

	/// <summary>
	/// A float immediate.
	/// </summary>
	private static UsilOperand FloatImmediate(float value, int count = 1)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ImmediateFloat;
		operand.ImmFloat = Enumerable.Repeat(value, count).ToArray();
		operand.Mask = Lanes(count);
		return operand;
	}

	/// <summary>
	/// An integer immediate with the given bits.
	/// </summary>
	private static UsilOperand IntImmediate(int value, int count = 1, UsilValueKind kind = UsilValueKind.Int)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ImmediateInt;
		operand.ImmInt = Enumerable.Repeat(value, count).ToArray();
		operand.Mask = Lanes(count);
		operand.ValueKind = kind;
		return operand;
	}

	/// <summary>
	/// Adds an instruction.
	/// </summary>
	private UsilInstruction Emit(UsilInstructionType type, UsilOperand? dest, params UsilOperand[] sources)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		instruction.DestOperand = dest;
		instruction.SrcOperands.AddRange(sources);
		Program.Instructions.Add(instruction);
		return instruction;
	}

	/// <summary>
	/// Adds an integer instruction.
	/// </summary>
	private UsilInstruction EmitInteger(UsilInstructionType type, bool unsigned, UsilOperand? dest, params UsilOperand[] sources)
	{
		UsilInstruction instruction = Emit(type, dest, sources);
		instruction.IsIntVariant = true;
		instruction.IsIntUnsigned = unsigned;
		return instruction;
	}

	/// <summary>
	/// Adds a typeless copy.
	/// </summary>
	private void EmitMove(UsilOperand dest, UsilOperand source)
	{
		Emit(UsilInstructionType.Move, dest, source);
	}

	/// <summary>
	/// A new temporary register operand with <paramref name="count"/> components.
	/// </summary>
	private UsilOperand NewTemporary(int count)
	{
		return RegisterOperand(UsilOperandType.TempRegister, AllocateTemporary(), Lanes(count));
	}

	/// <summary>
	/// Records an instruction that has no translation and writes an error comment in its place.
	/// </summary>
	private void Unsupported(SpirvInstruction instruction, string? reason = null)
	{
		string text = Describe(instruction);
		if (reason is not null)
		{
			text = $"{text} ({reason})";
		}
		Program.UnsupportedInstructions.Add(text);
		UsilOperand comment = new();
		comment.OperandType = UsilOperandType.Comment;
		comment.Comment = $" ERROR: unsupported SPIR-V instruction, not decompiled: {text}";
		Emit(UsilInstructionType.Comment, comment);
	}

	/// <summary>
	/// A short text form of an instruction for reports.
	/// </summary>
	private string Describe(SpirvInstruction instruction)
	{
		string name = instruction.Op.ToString();
		if (instruction.Op == SpirvOp.ExtInst && instruction.OperandCount > 3)
		{
			string set = module.ExtInstImports.GetValueOrDefault(instruction[2], "?");
			name = instruction[2] == glslStd450 ? $"{set}.{(GlslStd450)instruction[3]}" : $"{set}.{instruction[3]}";
		}
		return SpirvOpInfo.HasResult(instruction.Op) ? $"Op{name} %{instruction[SpirvOpInfo.HasResultType(instruction.Op) ? 1 : 0]}" : $"Op{name}";
	}
}
