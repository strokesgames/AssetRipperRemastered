using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// A parsed DXBC container: the signatures, resource definitions and tokenized program of one compiled D3D shader.
/// </summary>
/// <remarks>
/// Signatures are read from ISGN/OSGN and from the extended ISG1/OSG1/OSG5/PSG1 chunks that the compiler writes for
/// min-precision types and geometry streams. A container whose only program is DXIL (SM6) is rejected with a clear reason.
/// </remarks>
internal sealed class DxbcContainer
{
	/// <summary>
	/// The "DXBC" magic number.
	/// </summary>
	public const uint Magic = 0x43425844;

	private DxbcContainer(IReadOnlyList<DxbcChunk> chunks, DxbcSignature inputSignature, DxbcSignature outputSignature, DxbcSignature? patchConstantSignature, DxbcResourceDefinitions? resourceDefinitions, ShdrProgram program)
	{
		Chunks = chunks;
		InputSignature = inputSignature;
		OutputSignature = outputSignature;
		PatchConstantSignature = patchConstantSignature;
		ResourceDefinitions = resourceDefinitions;
		Program = program;
	}

	/// <summary>
	/// Every chunk in file order.
	/// </summary>
	public IReadOnlyList<DxbcChunk> Chunks { get; }

	/// <summary>
	/// The input signature. Empty when the container has none.
	/// </summary>
	public DxbcSignature InputSignature { get; }

	/// <summary>
	/// The output signature. Empty when the container has none.
	/// </summary>
	public DxbcSignature OutputSignature { get; }

	/// <summary>
	/// The patch constant signature of hull and domain shaders, or null.
	/// </summary>
	public DxbcSignature? PatchConstantSignature { get; }

	/// <summary>
	/// The RDEF reflection data, or null when it was stripped or could not be read.
	/// </summary>
	public DxbcResourceDefinitions? ResourceDefinitions { get; }

	/// <summary>
	/// The tokenized program from the SHDR or SHEX chunk.
	/// </summary>
	public ShdrProgram Program { get; }

	/// <summary>
	/// Parses a container.
	/// </summary>
	/// <exception cref="DxbcException">The data is not a DXBC container, has no DXBC program, or is malformed.</exception>
	public static DxbcContainer Parse(ReadOnlySpan<byte> data)
	{
		if (data.Length < 32)
		{
			throw new DxbcException("The data is too short to be a DXBC container.");
		}
		uint magic = BinaryPrimitives.ReadUInt32LittleEndian(data);
		if (magic != Magic)
		{
			throw new DxbcException($"Unknown container magic 0x{magic:X8}.");
		}

		int chunkCount = ReadCount(data, 28, data.Length / 8);
		List<DxbcChunk> chunks = new(chunkCount);
		for (int i = 0; i < chunkCount; i++)
		{
			int chunkOffset = ReadCount(data, 32 + i * 4, data.Length - 8);
			uint fourCC = BinaryPrimitives.ReadUInt32LittleEndian(data[chunkOffset..]);
			int size = ReadCount(data, chunkOffset + 4, data.Length - chunkOffset - 8);
			chunks.Add(new DxbcChunk(fourCC, data.Slice(chunkOffset + 8, size).ToArray()));
		}

		DxbcSignature? input = null;
		DxbcSignature? output = null;
		DxbcSignature? patch = null;
		DxbcResourceDefinitions? resources = null;
		ShdrProgram? program = null;
		bool hasDxil = false;
		foreach (DxbcChunk chunk in chunks)
		{
			switch (chunk.Name)
			{
				case "ISGN":
				case "ISG1":
					input ??= DxbcSignature.Parse(chunk.Data, chunk.Name);
					break;
				case "OSGN":
				case "OSG1":
				case "OSG5":
					output ??= DxbcSignature.Parse(chunk.Data, chunk.Name);
					break;
				case "PCSG":
				case "PSG1":
					patch ??= DxbcSignature.Parse(chunk.Data, chunk.Name);
					break;
				case "RDEF":
					resources = DxbcResourceDefinitions.TryParse(chunk.Data);
					break;
				case "SHDR":
				case "SHEX":
					program = ShdrProgram.Parse(chunk.Data);
					break;
				case "DXIL":
					hasDxil = true;
					break;
			}
		}

		if (program is null)
		{
			throw new DxbcException(hasDxil
				? "The container holds a DXIL (Shader Model 6) program, which is not supported."
				: "The container has no SHDR or SHEX program chunk.");
		}

		return new DxbcContainer(chunks, input ?? DxbcSignature.Empty, output ?? DxbcSignature.Empty, patch, resources, program);
	}

	private static int ReadCount(ReadOnlySpan<byte> data, int offset, int maximum)
	{
		if (offset < 0 || offset > data.Length - 4)
		{
			throw new DxbcException($"Offset {offset} is outside the {data.Length} byte container.");
		}
		uint value = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
		if (value > (uint)Math.Max(maximum, 0))
		{
			throw new DxbcException($"Value {value} at offset {offset} is out of range.");
		}
		return (int)value;
	}
}
