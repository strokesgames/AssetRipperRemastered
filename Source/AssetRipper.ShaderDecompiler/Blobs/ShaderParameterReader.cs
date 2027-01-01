using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// Reads the parameter section of a sub-program or parameter blob entry.
/// </summary>
internal static class ShaderParameterReader
{
	private const int TextureType = 0;
	private const int ConstantBufferBindingType = 1;
	private const int BufferType = 2;
	private const int UavType = 3;
	private const int SamplerType = 4;

	/// <summary>
	/// Reads a separate parameter entry (Unity 2021.2 and later), which starts with its own blob version.
	/// </summary>
	public static ShaderParameters ReadParameterEntry(ShaderBlobReader reader, UnityVersion version)
	{
		int blobVersion = ShaderSubProgramData.ReadAndCheckVersion(reader, version);
		return blobVersion >= ShaderBlobLayout.BindingProgramVersion ? ShaderBindingParameterReader.Read(reader, blobVersion) : Read(reader, version);
	}

	/// <summary>
	/// Reads the parameter groups and the resource bindings.
	/// </summary>
	public static ShaderParameters Read(ShaderBlobReader reader, UnityVersion version)
	{
		ShaderParameters result = new();

		int groupCount = reader.ReadCount(3 * sizeof(int));
		for (int i = 0; i < groupCount; i++)
		{
			ConstantBuffer buffer = ReadGroup(reader, version);
			if (i == 0)
			{
				// The first group holds the parameters outside any constant buffer.
				result.LooseParameters = buffer;
			}
			else
			{
				result.ConstantBuffers.Add(buffer);
			}
		}

		int bindingCount = reader.ReadCount(4 * sizeof(int));
		for (int i = 0; i < bindingCount; i++)
		{
			string name = reader.ReadAlignedString();
			int type = reader.ReadInt32();
			int index = reader.ReadInt32();
			int extraValue = reader.ReadInt32();

			switch (type)
			{
				case TextureType:
					result.Textures.Add(ReadTexture(reader, version, name, index, extraValue));
					break;
				case ConstantBufferBindingType:
					result.ConstantBufferBindings.Add(new BufferBinding(name, index, extraValue));
					break;
				case BufferType:
					result.Buffers.Add(new BufferBinding(name, index, extraValue));
					break;
				case UavType when ShaderBlobLayout.HasUavParameters(version):
					result.Uavs.Add(new UavParameter(name, index, extraValue));
					break;
				case SamplerType when ShaderBlobLayout.HasSamplerParameters(version):
					result.Samplers.Add(new SamplerParameter(unchecked((uint)extraValue), index));
					break;
				default:
					throw new ShaderBlobException($"Unsupported shader parameter type {type} for '{name}'.");
			}
		}

		return result;
	}

	private static ConstantBuffer ReadGroup(ShaderBlobReader reader, UnityVersion version)
	{
		string name = reader.ReadAlignedString();
		int usedSize = reader.ReadInt32();
		int parameterCount = reader.ReadCount(7 * sizeof(int));
		List<ConstantBufferParameter> parameters = new(parameterCount);
		for (int i = 0; i < parameterCount; i++)
		{
			parameters.Add(ReadNumericParameter(reader, string.Empty));
		}

		List<StructParameter> structs = [];
		if (ShaderBlobLayout.HasStructParameters(version))
		{
			int structCount = reader.ReadCount(5 * sizeof(int));
			for (int i = 0; i < structCount; i++)
			{
				string structName = reader.ReadAlignedString();
				int index = reader.ReadInt32();
				int arraySize = reader.ReadInt32();
				int structSize = reader.ReadInt32();
				int memberCount = reader.ReadCount(7 * sizeof(int));
				List<ConstantBufferParameter> members = new(memberCount);
				for (int j = 0; j < memberCount; j++)
				{
					members.Add(ReadNumericParameter(reader, structName));
				}
				structs.Add(new StructParameter(structName, index, arraySize, structSize, members));
			}
		}

		return new ConstantBuffer(name, usedSize, false, parameters, structs);
	}

	private static ConstantBufferParameter ReadNumericParameter(ShaderBlobReader reader, string structName)
	{
		string name = reader.ReadAlignedString();
		if (structName.Length > 0)
		{
			name = $"{structName}.{name}";
		}
		ShaderParamType type = (ShaderParamType)reader.ReadInt32();
		int rows = reader.ReadInt32();
		int columns = reader.ReadInt32();
		bool isMatrix = reader.ReadInt32() > 0;
		int arraySize = reader.ReadInt32();
		int index = reader.ReadInt32();
		return new ConstantBufferParameter(name, type, rows, columns, isMatrix, arraySize, index);
	}

	private static TextureParameter ReadTexture(ShaderBlobReader reader, UnityVersion version, string name, int index, int extraValue)
	{
		if (ShaderBlobLayout.HasNewTextureParameters(version))
		{
			uint textureExtraValue = reader.ReadUInt32();
			bool isMultisampled = (textureExtraValue & 1) == 1;
			int dimension = (int)(textureExtraValue >> 1);
			return new TextureParameter(name, index, extraValue, isMultisampled, dimension);
		}

		bool legacyMultisampled = false;
		if (ShaderBlobLayout.HasMultisampled(version))
		{
			legacyMultisampled = reader.ReadUInt32() == 1;
		}
		int legacyDimension = extraValue & 0xFF;
		int samplerIndex = extraValue >> 8;
		if (samplerIndex == 0xFFFFFF)
		{
			samplerIndex = -1;
		}
		return new TextureParameter(name, index, samplerIndex, legacyMultisampled, legacyDimension);
	}
}
