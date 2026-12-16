using AssetRipper.ShaderDecompiler.Vulkan;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Builds small SPIR-V modules for tests, keeping the sections in the order the specification requires.
/// </summary>
internal sealed class SpirvBuilder
{
	private readonly List<uint> preamble = [];
	private readonly List<uint> debug = [];
	private readonly List<uint> annotations = [];
	private readonly List<uint> globals = [];
	private readonly List<uint> code = [];
	private readonly Dictionary<string, uint> cache = new(StringComparer.Ordinal);
	private uint next = 1;

	/// <summary>
	/// Starts a module with the Shader capability, the GLSL.std.450 import and the logical GLSL memory model.
	/// </summary>
	public SpirvBuilder()
	{
		Add(preamble, SpirvOp.Capability, 1);
		Glsl = NewId();
		Add(preamble, SpirvOp.ExtInstImport, [Glsl, .. Text("GLSL.std.450")]);
		Add(preamble, SpirvOp.MemoryModel, 0, 1);
	}

	/// <summary>
	/// The id of the GLSL.std.450 instruction set.
	/// </summary>
	public uint Glsl { get; }

	/// <summary>
	/// The generator word of the module header: 0 by default, <c>14 &lt;&lt; 16</c> for DXC.
	/// </summary>
	public uint Generator { get; set; }

	public uint Void => Type("void", SpirvOp.TypeVoid);

	public uint Bool => Type("bool", SpirvOp.TypeBool);

	public uint Float => Type("float", SpirvOp.TypeFloat, 32);

	public uint Int => Type("int", SpirvOp.TypeInt, 32, 1);

	public uint UInt => Type("uint", SpirvOp.TypeInt, 32, 0);

	public uint NewId()
	{
		return next++;
	}

	public uint Vector(uint component, int count)
	{
		return Type($"vec{component}x{count}", SpirvOp.TypeVector, component, (uint)count);
	}

	public uint Matrix(uint column, int count)
	{
		return Type($"mat{column}x{count}", SpirvOp.TypeMatrix, column, (uint)count);
	}

	public uint Pointer(SpirvStorageClass storage, uint type)
	{
		return Type($"ptr{storage}_{type}", SpirvOp.TypePointer, (uint)storage, type);
	}

	/// <summary>
	/// An array type; a stride decorates it for use in blocks.
	/// </summary>
	public uint Array(uint element, int length, int stride = 0)
	{
		uint array = Type($"array{element}x{length}s{stride}", SpirvOp.TypeArray, element, IntConstant(length));
		if (stride > 0 && cache.TryAdd($"stride{array}", array))
		{
			Decorate(array, SpirvDecoration.ArrayStride, (uint)stride);
		}
		return array;
	}

	/// <summary>
	/// Declares a type with an id allocated earlier, such as a runtime array.
	/// </summary>
	public void RawType(SpirvOp op, uint id, params uint[] operands)
	{
		Add(globals, op, [id, .. operands]);
	}

	/// <summary>
	/// A new struct type.
	/// </summary>
	public uint Struct(params uint[] members)
	{
		uint id = NewId();
		Add(globals, SpirvOp.TypeStruct, [id, .. members]);
		return id;
	}

	public uint Image(uint sampledType, SpirvDim dim, bool depth = false, bool arrayed = false, bool multisampled = false, uint sampled = 1)
	{
		return Type($"image{sampledType}_{dim}_{depth}_{arrayed}_{multisampled}_{sampled}", SpirvOp.TypeImage, sampledType, (uint)dim, depth ? 1u : 0u, arrayed ? 1u : 0u, multisampled ? 1u : 0u, sampled, 0);
	}

	public uint SampledImage(uint image)
	{
		return Type($"sampled{image}", SpirvOp.TypeSampledImage, image);
	}

	public uint Sampler()
	{
		return Type("sampler", SpirvOp.TypeSampler);
	}

	public uint FloatConstant(float value)
	{
		return Constant(Float, unchecked((uint)BitConverter.SingleToInt32Bits(value)));
	}

	public uint IntConstant(int value)
	{
		return Constant(Int, unchecked((uint)value));
	}

	public uint UIntConstant(uint value)
	{
		return Constant(UInt, value);
	}

	public uint Constant(uint type, uint bits)
	{
		string key = $"const{type}_{bits}";
		if (!cache.TryGetValue(key, out uint id))
		{
			id = NewId();
			Add(globals, SpirvOp.Constant, type, id, bits);
			cache.Add(key, id);
		}
		return id;
	}

	public uint True()
	{
		if (!cache.TryGetValue("true", out uint id))
		{
			id = NewId();
			Add(globals, SpirvOp.ConstantTrue, Bool, id);
			cache.Add("true", id);
		}
		return id;
	}

	public uint Composite(uint type, params uint[] parts)
	{
		uint id = NewId();
		Add(globals, SpirvOp.ConstantComposite, [type, id, .. parts]);
		return id;
	}

	/// <summary>
	/// A global variable of <paramref name="type"/> (the pointee type).
	/// </summary>
	public uint Variable(SpirvStorageClass storage, uint type, uint? initializer = null)
	{
		uint id = NewId();
		uint pointer = Pointer(storage, type);
		if (initializer is { } value)
		{
			Add(globals, SpirvOp.Variable, pointer, id, (uint)storage, value);
		}
		else
		{
			Add(globals, SpirvOp.Variable, pointer, id, (uint)storage);
		}
		return id;
	}

	/// <summary>
	/// An input or output at a location.
	/// </summary>
	public uint Location(SpirvStorageClass storage, uint type, uint location, string? name = null)
	{
		uint id = Variable(storage, type);
		Decorate(id, SpirvDecoration.Location, location);
		if (name is not null)
		{
			Name(id, name);
		}
		return id;
	}

	/// <summary>
	/// A built-in input or output.
	/// </summary>
	public uint BuiltIn(SpirvStorageClass storage, uint type, SpirvBuiltIn builtIn)
	{
		uint id = Variable(storage, type);
		Decorate(id, SpirvDecoration.BuiltIn, (uint)builtIn);
		return id;
	}

	/// <summary>
	/// A uniform block of 16-byte vectors at the given offsets, in a descriptor set and binding.
	/// </summary>
	public (uint Variable, uint Type) UniformBlock(uint set, uint binding, params (uint Type, int Offset)[] members)
	{
		uint block = Struct(members.Select(m => m.Type).ToArray());
		Decorate(block, SpirvDecoration.Block);
		for (int i = 0; i < members.Length; i++)
		{
			MemberDecorate(block, i, SpirvDecoration.Offset, (uint)members[i].Offset);
		}
		uint variable = Variable(SpirvStorageClass.Uniform, block);
		Decorate(variable, SpirvDecoration.DescriptorSet, set);
		Decorate(variable, SpirvDecoration.Binding, binding);
		return (variable, block);
	}

	/// <summary>
	/// A texture, sampler or combined image sampler in a descriptor set and binding, or a buffer of another storage class.
	/// </summary>
	public uint Resource(uint type, uint set, uint binding, SpirvStorageClass storage = SpirvStorageClass.UniformConstant)
	{
		uint variable = Variable(storage, type);
		Decorate(variable, SpirvDecoration.DescriptorSet, set);
		Decorate(variable, SpirvDecoration.Binding, binding);
		return variable;
	}

	public void Decorate(uint id, SpirvDecoration decoration, params uint[] literals)
	{
		Add(annotations, SpirvOp.Decorate, [id, (uint)decoration, .. literals]);
	}

	public void MemberDecorate(uint structType, int member, SpirvDecoration decoration, params uint[] literals)
	{
		Add(annotations, SpirvOp.MemberDecorate, [structType, (uint)member, (uint)decoration, .. literals]);
	}

	public void Name(uint id, string name)
	{
		Add(debug, SpirvOp.Name, [id, .. Text(name)]);
	}

	/// <summary>
	/// An execution mode of an entry point, after the ones <see cref="EntryPoint"/> declares.
	/// </summary>
	public void ExecutionMode(uint function, uint mode, params uint[] literals)
	{
		Add(preamble, SpirvOp.ExecutionMode, [function, mode, .. literals]);
	}

	public void EntryPoint(SpirvExecutionModel model, uint function, params uint[] interfaceIds)
	{
		Add(preamble, SpirvOp.EntryPoint, [(uint)model, function, .. Text("main"), .. interfaceIds]);
		if (model == SpirvExecutionModel.Fragment)
		{
			// OriginUpperLeft, which Vulkan requires.
			Add(preamble, SpirvOp.ExecutionMode, function, 7);
		}
	}

	/// <summary>
	/// Starts a function returning <paramref name="returnType"/> with parameters of the given types, and its first block.
	/// </summary>
	/// <returns>The function id and the parameter ids.</returns>
	public (uint Function, uint[] Parameters) BeginFunction(uint returnType, params uint[] parameterTypes)
	{
		uint functionType = Type($"fn{returnType}_{string.Join('_', parameterTypes)}", SpirvOp.TypeFunction, [returnType, .. parameterTypes]);
		uint function = NewId();
		Add(code, SpirvOp.Function, returnType, function, 0, functionType);
		uint[] parameters = new uint[parameterTypes.Length];
		for (int i = 0; i < parameters.Length; i++)
		{
			parameters[i] = NewId();
			Add(code, SpirvOp.FunctionParameter, parameterTypes[i], parameters[i]);
		}
		Label();
		return (function, parameters);
	}

	/// <summary>
	/// Starts a block, with a new label or the one given.
	/// </summary>
	public uint Label(uint? label = null)
	{
		uint id = label ?? NewId();
		Add(code, SpirvOp.Label, id);
		LastLabel = id;
		return id;
	}

	/// <summary>
	/// The label of the block started last.
	/// </summary>
	public uint LastLabel { get; private set; }

	/// <summary>
	/// A function variable; it must come first in the entry block.
	/// </summary>
	public uint LocalVariable(uint type)
	{
		uint id = NewId();
		Add(code, SpirvOp.Variable, Pointer(SpirvStorageClass.Function, type), id, (uint)SpirvStorageClass.Function);
		return id;
	}

	/// <summary>
	/// An instruction with a result type and a result id.
	/// </summary>
	public uint Op(SpirvOp op, uint resultType, params uint[] operands)
	{
		uint id = NewId();
		Add(code, op, [resultType, id, .. operands]);
		return id;
	}

	/// <summary>
	/// An instruction with a result type and a result id allocated earlier, for values a phi refers to before they are defined.
	/// </summary>
	public void OpWithId(SpirvOp op, uint resultType, uint id, params uint[] operands)
	{
		Add(code, op, [resultType, id, .. operands]);
	}

	/// <summary>
	/// A GLSL.std.450 instruction.
	/// </summary>
	public uint Ext(GlslStd450 function, uint resultType, params uint[] operands)
	{
		return Op(SpirvOp.ExtInst, resultType, [Glsl, (uint)function, .. operands]);
	}

	/// <summary>
	/// An instruction without a result.
	/// </summary>
	public void Do(SpirvOp op, params uint[] operands)
	{
		Add(code, op, operands);
	}

	public uint Load(uint type, uint pointer)
	{
		return Op(SpirvOp.Load, type, pointer);
	}

	public void Store(uint pointer, uint value)
	{
		Do(SpirvOp.Store, pointer, value);
	}

	public uint Chain(SpirvStorageClass storage, uint type, uint basePointer, params uint[] indices)
	{
		return Op(SpirvOp.AccessChain, Pointer(storage, type), [basePointer, .. indices]);
	}

	public void EndFunction()
	{
		Do(SpirvOp.FunctionEnd);
	}

	/// <summary>
	/// The module words.
	/// </summary>
	public uint[] Build()
	{
		return [0x07230203, 0x00010000, Generator, next, 0, .. preamble, .. debug, .. annotations, .. globals, .. code];
	}

	/// <summary>
	/// The module as little-endian bytes.
	/// </summary>
	public byte[] BuildBytes()
	{
		uint[] words = Build();
		byte[] bytes = new byte[words.Length * 4];
		for (int i = 0; i < words.Length; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
		}
		return bytes;
	}

	private uint Type(string key, SpirvOp op, params uint[] operands)
	{
		if (!cache.TryGetValue(key, out uint id))
		{
			id = NewId();
			Add(globals, op, [id, .. operands]);
			cache.Add(key, id);
		}
		return id;
	}

	private static void Add(List<uint> section, SpirvOp op, params uint[] operands)
	{
		section.Add((uint)((operands.Length + 1) << 16) | (uint)op);
		section.AddRange(operands);
	}

	/// <summary>
	/// A null-terminated literal string in words.
	/// </summary>
	public static uint[] Text(string text)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(text);
		uint[] words = new uint[bytes.Length / 4 + 1];
		for (int i = 0; i < bytes.Length; i++)
		{
			words[i / 4] |= (uint)bytes[i] << (8 * (i % 4));
		}
		return words;
	}
}
