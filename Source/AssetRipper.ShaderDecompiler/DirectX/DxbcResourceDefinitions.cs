using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// The RDEF reflection chunk: resource bindings and constant buffer layouts as the compiler emitted them.
/// </summary>
/// <remarks>
/// Unity keeps its own parameter tables, so this is a cross-check and a fallback for names and return types.
/// Shader Model 5 variables carry four extra fields (40 bytes instead of 24).
/// </remarks>
internal sealed class DxbcResourceDefinitions
{
	private DxbcResourceDefinitions(int majorVersion, int minorVersion, IReadOnlyList<DxbcResourceBinding> bindings, IReadOnlyList<DxbcConstantBufferDescription> constantBuffers, string creator)
	{
		MajorVersion = majorVersion;
		MinorVersion = minorVersion;
		Bindings = bindings;
		ConstantBuffers = constantBuffers;
		Creator = creator;
	}

	/// <summary>
	/// The shader model major version the chunk describes.
	/// </summary>
	public int MajorVersion { get; }

	/// <summary>
	/// The shader model minor version the chunk describes.
	/// </summary>
	public int MinorVersion { get; }

	/// <summary>
	/// The bound resources: constant buffers, textures, samplers, buffers and UAVs.
	/// </summary>
	public IReadOnlyList<DxbcResourceBinding> Bindings { get; }

	/// <summary>
	/// The constant buffer layouts.
	/// </summary>
	public IReadOnlyList<DxbcConstantBufferDescription> ConstantBuffers { get; }

	/// <summary>
	/// The compiler identification string.
	/// </summary>
	public string Creator { get; }

	/// <summary>
	/// Parses an RDEF chunk, returning null when it is malformed.
	/// </summary>
	public static DxbcResourceDefinitions? TryParse(byte[] data)
	{
		try
		{
			return Parse(data);
		}
		catch (Exception ex) when (ex is DxbcException or ArgumentOutOfRangeException)
		{
			return null;
		}
	}

	/// <summary>
	/// Parses an RDEF chunk.
	/// </summary>
	public static DxbcResourceDefinitions Parse(byte[] data)
	{
		ReadOnlySpan<byte> span = data;
		int constantBufferCount = ReadInt(span, 0);
		int constantBufferOffset = ReadInt(span, 4);
		int bindingCount = ReadInt(span, 8);
		int bindingOffset = ReadInt(span, 12);
		int minorVersion = span[16];
		int majorVersion = span[17];
		int creatorOffset = ReadInt(span, 24);
		bool isShaderModel5 = majorVersion >= 5;

		List<DxbcResourceBinding> bindings = new(Math.Min(bindingCount, 1024));
		for (int i = 0; i < bindingCount; i++)
		{
			int offset = bindingOffset + i * 32;
			string name = DxbcSignature.ReadName(span, ReadInt(span, offset), "RDEF");
			bindings.Add(new DxbcResourceBinding(
				name,
				ReadInt(span, offset + 4),
				ReadInt(span, offset + 8),
				ReadInt(span, offset + 12),
				ReadInt(span, offset + 16),
				ReadInt(span, offset + 20),
				ReadInt(span, offset + 24),
				ReadInt(span, offset + 28)));
		}

		int variableSize = isShaderModel5 ? 40 : 24;
		List<DxbcConstantBufferDescription> constantBuffers = new(Math.Min(constantBufferCount, 1024));
		for (int i = 0; i < constantBufferCount; i++)
		{
			int offset = constantBufferOffset + i * 24;
			string name = DxbcSignature.ReadName(span, ReadInt(span, offset), "RDEF");
			int variableCount = ReadInt(span, offset + 4);
			int variableOffset = ReadInt(span, offset + 8);
			int size = ReadInt(span, offset + 12);
			int flags = ReadInt(span, offset + 16);
			int type = ReadInt(span, offset + 20);

			List<DxbcConstantBufferVariable> variables = new(Math.Min(variableCount, 4096));
			for (int j = 0; j < variableCount; j++)
			{
				int variable = variableOffset + j * variableSize;
				string variableName = DxbcSignature.ReadName(span, ReadInt(span, variable), "RDEF");
				int startOffset = ReadInt(span, variable + 4);
				int variableBytes = ReadInt(span, variable + 8);
				int variableFlags = ReadInt(span, variable + 12);
				int typeOffset = ReadInt(span, variable + 16);
				DxbcVariableType variableType = ReadType(span, typeOffset);
				variables.Add(new DxbcConstantBufferVariable(variableName, startOffset, variableBytes, variableFlags, variableType));
			}
			constantBuffers.Add(new DxbcConstantBufferDescription(name, size, flags, type, variables));
		}

		string creator = creatorOffset > 0 && creatorOffset < span.Length ? DxbcSignature.ReadName(span, creatorOffset, "RDEF") : string.Empty;
		return new DxbcResourceDefinitions(majorVersion, minorVersion, bindings, constantBuffers, creator);
	}

	private static DxbcVariableType ReadType(ReadOnlySpan<byte> span, int offset)
	{
		if (offset < 0 || offset > span.Length - 12)
		{
			throw new DxbcException($"RDEF type offset {offset} is outside the chunk.");
		}
		return new DxbcVariableType(
			BinaryPrimitives.ReadUInt16LittleEndian(span[offset..]),
			BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 2)..]),
			BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 4)..]),
			BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 6)..]),
			BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 8)..]),
			BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 10)..]));
	}

	private static int ReadInt(ReadOnlySpan<byte> span, int offset)
	{
		if (offset < 0 || offset > span.Length - 4)
		{
			throw new DxbcException($"RDEF offset {offset} is outside the {span.Length} byte chunk.");
		}
		return BinaryPrimitives.ReadInt32LittleEndian(span[offset..]);
	}
}

/// <summary>
/// A resource binding described by RDEF.
/// </summary>
/// <param name="Name">The resource name.</param>
/// <param name="InputType">D3D_SHADER_INPUT_TYPE (0 = cbuffer, 2 = texture, 3 = sampler, ...).</param>
/// <param name="ReturnType">D3D_RESOURCE_RETURN_TYPE (1 = unorm ... 5 = float).</param>
/// <param name="Dimension">D3D_SRV_DIMENSION.</param>
/// <param name="SampleCount">The sample count, or -1.</param>
/// <param name="BindPoint">The first register.</param>
/// <param name="BindCount">The number of registers.</param>
/// <param name="Flags">D3D_SHADER_INPUT_FLAGS.</param>
internal sealed record class DxbcResourceBinding(string Name, int InputType, int ReturnType, int Dimension, int SampleCount, int BindPoint, int BindCount, int Flags);

/// <summary>
/// A constant buffer layout described by RDEF.
/// </summary>
/// <param name="Name">The buffer name.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Flags">D3D_SHADER_CBUFFER_FLAGS.</param>
/// <param name="Type">D3D_CBUFFER_TYPE.</param>
/// <param name="Variables">The variables.</param>
internal sealed record class DxbcConstantBufferDescription(string Name, int Size, int Flags, int Type, IReadOnlyList<DxbcConstantBufferVariable> Variables);

/// <summary>
/// A constant buffer variable described by RDEF.
/// </summary>
/// <param name="Name">The variable name.</param>
/// <param name="StartOffset">The byte offset in the buffer.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Flags">D3D_SHADER_VARIABLE_FLAGS (2 = used).</param>
/// <param name="Type">The variable type.</param>
internal sealed record class DxbcConstantBufferVariable(string Name, int StartOffset, int Size, int Flags, DxbcVariableType Type);

/// <summary>
/// A variable type described by RDEF.
/// </summary>
/// <param name="Class">D3D_SHADER_VARIABLE_CLASS (0 = scalar, 1 = vector, 2 = row-major matrix, 3 = column-major matrix, 5 = struct).</param>
/// <param name="Type">D3D_SHADER_VARIABLE_TYPE (1 = bool, 2 = int, 3 = float, 19 = uint).</param>
/// <param name="Rows">The row count.</param>
/// <param name="Columns">The column count.</param>
/// <param name="Elements">The array length, 0 when not an array.</param>
/// <param name="Members">The struct member count.</param>
internal sealed record class DxbcVariableType(int Class, int Type, int Rows, int Columns, int Elements, int Members);
