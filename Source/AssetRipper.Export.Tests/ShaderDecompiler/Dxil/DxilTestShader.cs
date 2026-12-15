using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Wraps a module built by <see cref="DxilModuleBuilder"/> into a DXBC container with a DXIL part and signature parts, and
/// writes the entry point metadata DXC emits.
/// </summary>
internal sealed class DxilTestShader
{
	private readonly List<int?> inputs = [];
	private readonly List<int?> outputs = [];
	private readonly List<int?> shaderResources = [];
	private readonly List<int?> views = [];
	private readonly List<int?> constantBuffers = [];
	private readonly List<int?> samplers = [];
	private readonly List<(string Name, int Index, int SystemValue, int ComponentType, int Register, byte Mask)> inputElements = [];
	private readonly List<(string Name, int Index, int SystemValue, int ComponentType, int Register, byte Mask)> outputElements = [];

	/// <summary>
	/// Creates a shader of <paramref name="kind"/> (0 pixel, 1 vertex) with an entry function named main.
	/// </summary>
	public DxilTestShader(int kind)
	{
		Kind = kind;
		Entry = Module.DefineEntry("main");
	}

	/// <summary>
	/// The module.
	/// </summary>
	public DxilModuleBuilder Module { get; } = new();

	/// <summary>
	/// The entry function.
	/// </summary>
	public DxilModuleBuilder.Value Entry { get; }

	/// <summary>
	/// The program kind: 0 pixel, 1 vertex.
	/// </summary>
	public int Kind { get; }

	/// <summary>
	/// Adds an input element with the next id; <paramref name="columns"/> components start at <paramref name="startColumn"/>.
	/// </summary>
	public void AddInput(string name, int index, int semanticKind, int systemValue, int columns, int row, int startColumn = 0, int interpolation = 2, int componentType = 9)
	{
		inputs.Add(SignatureElement(inputs.Count, name, index, semanticKind, columns, row, startColumn, interpolation, componentType));
		inputElements.Add((name, index, systemValue, componentType == 9 ? 3 : componentType == 5 ? 1 : 2, row, (byte)(((1 << columns) - 1) << startColumn)));
	}

	/// <summary>
	/// Adds an output element with the next id.
	/// </summary>
	public void AddOutput(string name, int index, int semanticKind, int systemValue, int columns, int row, int componentType = 9)
	{
		outputs.Add(SignatureElement(outputs.Count, name, index, semanticKind, columns, row, 0, 0, componentType));
		outputElements.Add((name, index, systemValue, componentType == 9 ? 3 : componentType == 5 ? 1 : 2, row, (byte)((1 << columns) - 1)));
	}

	private int SignatureElement(int id, string name, int index, int semanticKind, int columns, int row, int startColumn, int interpolation, int componentType)
	{
		DxilModuleBuilder m = Module;
		int indices = m.MetadataNode(m.MetadataInt(index));
		return m.MetadataNode(
			m.MetadataInt(id),
			m.MetadataString(name),
			m.MetadataValue(m.Int(componentType, m.Int8)),
			m.MetadataValue(m.Int(semanticKind, m.Int8)),
			indices,
			m.MetadataValue(m.Int(interpolation, m.Int8)),
			m.MetadataInt(1),
			m.MetadataValue(m.Int(columns, m.Int8)),
			m.MetadataInt(row),
			m.MetadataValue(m.Int(startColumn, m.Int8)),
			null);
	}

	/// <summary>
	/// Adds a texture of the given DXIL resource kind (2 = Texture2D) at register t<paramref name="register"/>.
	/// </summary>
	public void AddTexture(int register, int kind = 2)
	{
		DxilModuleBuilder m = Module;
		int extra = m.MetadataNode(m.MetadataInt(0), m.MetadataInt(9));
		shaderResources.Add(m.MetadataNode(m.MetadataInt(shaderResources.Count), null, m.MetadataString(string.Empty), m.MetadataInt(0), m.MetadataInt(register), m.MetadataInt(1), m.MetadataInt(kind), m.MetadataInt(0), extra));
	}

	/// <summary>
	/// Adds an unordered access view of the given DXIL resource kind (2 = Texture2D, 10 = typed buffer, 11 = raw buffer,
	/// 12 = structured buffer) at register u<paramref name="register"/>, with a component type (4 = I32, 5 = U32) or a
	/// structured stride.
	/// </summary>
	public void AddView(int register, int kind, int componentType = 5, int stride = 4)
	{
		DxilModuleBuilder m = Module;
		int extra = kind == 12
			? m.MetadataNode(m.MetadataInt(1), m.MetadataInt(stride))
			: m.MetadataNode(m.MetadataInt(0), m.MetadataInt(componentType));
		views.Add(m.MetadataNode(m.MetadataInt(views.Count), null, m.MetadataString(string.Empty), m.MetadataInt(0), m.MetadataInt(register), m.MetadataInt(1),
			m.MetadataInt(kind), m.MetadataInt(0), m.MetadataInt(0), m.MetadataInt(0), extra));
	}

	/// <summary>
	/// Adds a constant buffer of <paramref name="size"/> bytes at register b<paramref name="register"/>.
	/// </summary>
	public void AddConstantBuffer(int register, int size)
	{
		DxilModuleBuilder m = Module;
		constantBuffers.Add(m.MetadataNode(m.MetadataInt(constantBuffers.Count), null, m.MetadataString(string.Empty), m.MetadataInt(0), m.MetadataInt(register), m.MetadataInt(1), m.MetadataInt(size), null));
	}

	/// <summary>
	/// Adds a sampler at register s<paramref name="register"/>.
	/// </summary>
	public void AddSampler(int register, bool comparison = false)
	{
		DxilModuleBuilder m = Module;
		samplers.Add(m.MetadataNode(m.MetadataInt(samplers.Count), null, m.MetadataString(string.Empty), m.MetadataInt(0), m.MetadataInt(register), m.MetadataInt(1), m.MetadataInt(comparison ? 1 : 0), null));
	}

	/// <summary>
	/// Writes the metadata and builds the container.
	/// </summary>
	public byte[] Build()
	{
		DxilModuleBuilder m = Module;
		int? signatures = m.MetadataNode(List(inputs), List(outputs), null);
		int resources = m.MetadataNode(List(shaderResources), List(views), List(constantBuffers), List(samplers));
		int entry = m.MetadataNode(m.MetadataValue(Entry), m.MetadataString("main"), signatures, resources, null);
		m.NamedMetadata("dx.entryPoints", entry);
		m.NamedMetadata("dx.shaderModel", m.MetadataNode(m.MetadataString(Kind == 0 ? "ps" : "vs"), m.MetadataInt(6), m.MetadataInt(0)));
		byte[] bitcode = m.Build();
		return Container(Kind, bitcode, Signature(inputElements), Signature(outputElements));

		int? List(List<int?> items)
		{
			return items.Count == 0 ? null : m.MetadataNode([.. items]);
		}
	}

	/// <summary>
	/// Builds a DXBC container with ISG1, OSG1 and DXIL parts.
	/// </summary>
	public static byte[] Container(int kind, byte[] bitcode, byte[] inputSignature, byte[] outputSignature)
	{
		byte[] program = new byte[24 + bitcode.Length];
		BinaryPrimitives.WriteUInt32LittleEndian(program, ((uint)kind << 16) | 0x60);
		BinaryPrimitives.WriteUInt32LittleEndian(program.AsSpan(4), (uint)(program.Length / 4));
		Encoding.ASCII.GetBytes("DXIL", program.AsSpan(8));
		BinaryPrimitives.WriteUInt32LittleEndian(program.AsSpan(12), 0x100);
		BinaryPrimitives.WriteUInt32LittleEndian(program.AsSpan(16), 16);
		BinaryPrimitives.WriteUInt32LittleEndian(program.AsSpan(20), (uint)bitcode.Length);
		bitcode.CopyTo(program, 24);
		return Parts(("ISG1", inputSignature), ("OSG1", outputSignature), ("DXIL", program));
	}

	/// <summary>
	/// Builds a DXBC container from named parts.
	/// </summary>
	public static byte[] Parts(params (string Name, byte[] Data)[] parts)
	{
		int headerSize = 32 + parts.Length * 4;
		int size = headerSize + parts.Sum(p => 8 + p.Data.Length);
		byte[] result = new byte[size];
		Encoding.ASCII.GetBytes("DXBC", result);
		BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(20), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(24), (uint)size);
		BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(28), (uint)parts.Length);
		int offset = headerSize;
		for (int i = 0; i < parts.Length; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(32 + i * 4), (uint)offset);
			Encoding.ASCII.GetBytes(parts[i].Name, result.AsSpan(offset));
			BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset + 4), (uint)parts[i].Data.Length);
			parts[i].Data.CopyTo(result, offset + 8);
			offset += 8 + parts[i].Data.Length;
		}
		return result;
	}

	/// <summary>
	/// Writes an ISG1/OSG1 signature part.
	/// </summary>
	public static byte[] Signature(List<(string Name, int Index, int SystemValue, int ComponentType, int Register, byte Mask)> elements)
	{
		const int ElementSize = 32;
		int namesStart = 8 + elements.Count * ElementSize;
		List<byte> names = [];
		byte[] data = new byte[namesStart];
		BinaryPrimitives.WriteInt32LittleEndian(data, elements.Count);
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 8);
		for (int i = 0; i < elements.Count; i++)
		{
			(string name, int index, int systemValue, int componentType, int register, byte mask) = elements[i];
			Span<byte> element = data.AsSpan(8 + i * ElementSize);
			BinaryPrimitives.WriteInt32LittleEndian(element[4..], namesStart + names.Count);
			BinaryPrimitives.WriteInt32LittleEndian(element[8..], index);
			BinaryPrimitives.WriteInt32LittleEndian(element[12..], systemValue);
			BinaryPrimitives.WriteInt32LittleEndian(element[16..], componentType);
			BinaryPrimitives.WriteInt32LittleEndian(element[20..], register);
			element[24] = mask;
			element[25] = mask;
			names.AddRange(Encoding.ASCII.GetBytes(name));
			names.Add(0);
		}
		return [.. data, .. names];
	}
}
