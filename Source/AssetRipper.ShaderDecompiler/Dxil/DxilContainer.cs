using AssetRipper.ShaderDecompiler.DirectX;
using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The parts of a DXBC container that holds a DXIL (Shader Model 6) program instead of tokenized DXBC.
/// </summary>
/// <remarks>
/// DXC writes the same container format as FXC, with a DXIL part holding the program header and LLVM bitcode, ISG1/OSG1
/// signatures, a PSV0 runtime part and usually no RDEF. The ILDB part of a debug build has the same layout as DXIL.
/// </remarks>
internal sealed class DxilContainer
{
	private const uint DxilMagic = 0x4C495844;

	private DxilContainer(IReadOnlyList<DxbcChunk> chunks, DxilShaderKind kind, int major, int minor, int dxilVersion, byte[] bitcode)
	{
		Chunks = chunks;
		ShaderKind = kind;
		MajorVersion = major;
		MinorVersion = minor;
		DxilVersion = dxilVersion;
		Bitcode = bitcode;
	}

	/// <summary>
	/// Every chunk in file order.
	/// </summary>
	public IReadOnlyList<DxbcChunk> Chunks { get; }

	/// <summary>
	/// The shader stage from the program header.
	/// </summary>
	public DxilShaderKind ShaderKind { get; }

	/// <summary>
	/// The shader model major version, such as 6.
	/// </summary>
	public int MajorVersion { get; }

	/// <summary>
	/// The shader model minor version.
	/// </summary>
	public int MinorVersion { get; }

	/// <summary>
	/// The DXIL version, major in the high byte.
	/// </summary>
	public int DxilVersion { get; }

	/// <summary>
	/// The LLVM bitcode of the program.
	/// </summary>
	public byte[] Bitcode { get; }

	/// <summary>
	/// Whether <paramref name="data"/> is a DXBC container with a DXIL part and no SHDR or SHEX part.
	/// </summary>
	public static bool IsDxil(ReadOnlySpan<byte> data)
	{
		try
		{
			List<DxbcChunk> chunks = ReadChunks(data);
			return chunks.Any(c => c.Name is "DXIL") && !chunks.Any(c => c.Name is "SHDR" or "SHEX");
		}
		catch (DxilException)
		{
			return false;
		}
	}

	/// <summary>
	/// Parses the container and the header of its DXIL part.
	/// </summary>
	/// <exception cref="DxilException">The container or the DXIL part is malformed.</exception>
	public static DxilContainer Parse(ReadOnlySpan<byte> data)
	{
		List<DxbcChunk> chunks = ReadChunks(data);
		DxbcChunk program = chunks.FirstOrDefault(c => c.Name == "DXIL") ?? throw new DxilException("The container has no DXIL part.");
		byte[] part = program.Data;
		if (part.Length < 24)
		{
			throw new DxilException("The DXIL part is too short.");
		}
		uint programVersion = BinaryPrimitives.ReadUInt32LittleEndian(part);
		uint magic = BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(8));
		if (magic != DxilMagic)
		{
			throw new DxilException($"The DXIL part has the magic 0x{magic:X8}.");
		}
		uint dxilVersion = BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(12));
		uint offset = BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(16));
		uint size = BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(20));
		// The bitcode offset counts from the start of the bitcode header, 8 bytes into the part.
		ulong start = 8UL + offset;
		if (start > (ulong)part.Length || size > (ulong)part.Length - start)
		{
			throw new DxilException("The DXIL bitcode lies outside its part.");
		}
		byte[] bitcode = part.AsSpan((int)start, (int)size).ToArray();
		DxilShaderKind kind = (DxilShaderKind)(programVersion >> 16);
		return new DxilContainer(chunks, kind, (int)((programVersion >> 4) & 0xF), (int)(programVersion & 0xF), (int)dxilVersion, bitcode);
	}

	/// <summary>
	/// The data of the first chunk named <paramref name="name"/>, or null.
	/// </summary>
	public byte[]? GetChunk(string name)
	{
		return Chunks.FirstOrDefault(c => c.Name == name)?.Data;
	}

	private static List<DxbcChunk> ReadChunks(ReadOnlySpan<byte> data)
	{
		if (data.Length < 32 || BinaryPrimitives.ReadUInt32LittleEndian(data) != DxbcContainer.Magic)
		{
			throw new DxilException("The data is not a DXBC container.");
		}
		uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[28..]);
		if (count > (uint)(data.Length - 32) / 4)
		{
			throw new DxilException("The container declares more parts than fit in it.");
		}
		List<DxbcChunk> chunks = new((int)count);
		for (int i = 0; i < (int)count; i++)
		{
			uint offset = BinaryPrimitives.ReadUInt32LittleEndian(data[(32 + i * 4)..]);
			if (offset > (uint)data.Length - 8)
			{
				throw new DxilException("A container part lies outside the container.");
			}
			uint fourCC = BinaryPrimitives.ReadUInt32LittleEndian(data[(int)offset..]);
			uint size = BinaryPrimitives.ReadUInt32LittleEndian(data[((int)offset + 4)..]);
			if (size > (uint)data.Length - offset - 8)
			{
				throw new DxilException("A container part is longer than the container.");
			}
			chunks.Add(new DxbcChunk(fourCC, data.Slice((int)offset + 8, (int)size).ToArray()));
		}
		return chunks;
	}
}

/// <summary>
/// The shader kinds of the DXIL program header.
/// </summary>
internal enum DxilShaderKind
{
	Pixel = 0,
	Vertex = 1,
	Geometry = 2,
	Hull = 3,
	Domain = 4,
	Compute = 5,
	Library = 6,
	RayGeneration = 7,
	Intersection = 8,
	AnyHit = 9,
	ClosestHit = 10,
	Miss = 11,
	Callable = 12,
	Mesh = 13,
	Amplification = 14,
	Node = 15,
}
