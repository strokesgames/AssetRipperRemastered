using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// Strips the header Unity writes before the DXBC container of a Direct3D 11 sub-program.
/// </summary>
/// <remarks>
/// The header holds a version byte and the texture, constant buffer, sampler and UAV counts, plus the geometry shader
/// input primitive from Unity 5.4. Header version 2 and later append 32 more bytes.
/// </remarks>
internal static class UnityDirectXProgram
{
	/// <summary>
	/// Whether the platform's program data has Unity's header. Direct3D 9 programs do not.
	/// </summary>
	public static bool HasHeader(GPUPlatform platform)
	{
		return platform != GPUPlatform.D3D9;
	}

	/// <summary>
	/// The geometry shader input primitive byte exists from Unity 5.4.
	/// </summary>
	public static bool HasGeometryInputPrimitive(UnityVersion version)
	{
		return version.GreaterThanOrEquals(5, 4);
	}

	/// <summary>
	/// The offset of the DXBC container inside the program data.
	/// </summary>
	public static int GetDataOffset(UnityVersion version, GPUPlatform platform, byte headerVersion)
	{
		if (!HasHeader(platform))
		{
			return 0;
		}
		int offset = HasGeometryInputPrimitive(version) ? 6 : 5;
		if (headerVersion >= 2)
		{
			offset += 0x20;
		}
		return offset;
	}

	/// <summary>
	/// Returns the DXBC container inside <paramref name="programData"/>.
	/// </summary>
	/// <exception cref="DxbcException">No DXBC container was found.</exception>
	public static ReadOnlySpan<byte> GetContainer(byte[] programData, UnityVersion version, GPUPlatform platform)
	{
		if (programData.Length == 0)
		{
			throw new DxbcException("The sub-program has no program data.");
		}

		int offset = GetDataOffset(version, platform, programData[0]);
		if (IsContainerAt(programData, offset))
		{
			return programData.AsSpan(offset);
		}

		// Fall back to searching the start of the data, in case the header layout changed.
		int limit = Math.Min(programData.Length - 4, 128);
		for (int i = 0; i <= limit; i++)
		{
			if (IsContainerAt(programData, i))
			{
				return programData.AsSpan(i);
			}
		}
		throw new DxbcException("The sub-program data does not contain a DXBC container.");
	}

	private static bool IsContainerAt(byte[] data, int offset)
	{
		return offset >= 0 && offset <= data.Length - 4 && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset)) == DxbcContainer.Magic;
	}
}
