using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// Reads the parameter entries that Unity 6000.6 and later write, where registers are stored as bindings.
/// </summary>
/// <remarks>
/// <para>
/// An entry has the parameter groups, then one list per kind of resource: textures with their samplers, unordered access views,
/// constant buffer bindings, buffers and inline samplers. The entries of Unity 6000.6 begin with the group of the parameters
/// outside any constant buffer, like earlier versions, and their buffers end with a type. Later entries begin with the
/// specialization constants instead, their bindings have a third number, and the kind of a buffer is part of its binding.
/// </para>
/// <para>
/// The first layout reads all 14,879 parameter entries of a 6000.6.0f1 player to the last byte, none of which has unordered access
/// views. The second one reads all 1,562 entries of two 7000.0.0a23 players, and the registers are those of the same shaders built
/// with 6000.5.3f1. Both are recognized by the version number that starts the entry, not by the Unity version.
/// </para>
/// </remarks>
internal static class ShaderBindingParameterReader
{
	/// <summary>
	/// The smallest group: an empty name, a size and three empty lists.
	/// </summary>
	private const int MinimumGroupSize = 5 * sizeof(int);

	/// <summary>
	/// The smallest member: an empty name and three numbers.
	/// </summary>
	private const int MinimumMemberSize = 4 * sizeof(int);

	/// <summary>
	/// The smallest resource: an empty name and a binding.
	/// </summary>
	private const int MinimumResourceSize = 3 * sizeof(int);

	/// <summary>
	/// Reads the entry after its version number.
	/// </summary>
	public static ShaderParameters Read(ShaderBlobReader reader, int blobVersion)
	{
		bool hasSpecializationConstants = blobVersion >= ShaderBlobLayout.SpecializationConstantProgramVersion;
		bool hasExtraData = hasSpecializationConstants;
		bool hasBufferType = !hasSpecializationConstants;
		ShaderParameters result = new();

		if (hasSpecializationConstants)
		{
			int constantCount = reader.ReadInt32();
			if (constantCount != 0)
			{
				throw CreateSpecializationConstantException(constantCount);
			}
		}

		int groupCount = reader.ReadCount(MinimumGroupSize);
		for (int i = 0; i < groupCount; i++)
		{
			ConstantBuffer buffer = ReadGroup(reader);
			if (i == 0 && !hasSpecializationConstants)
			{
				result.LooseParameters = buffer;
			}
			else
			{
				result.ConstantBuffers.Add(buffer);
			}
		}

		int textureCount = reader.ReadCount(MinimumResourceSize);
		for (int i = 0; i < textureCount; i++)
		{
			string name = reader.ReadAlignedString();
			int index = ReadBinding(reader, hasExtraData);
			int samplerIndex = ReadBinding(reader, hasExtraData);
			uint kind = reader.ReadUInt32();
			result.Textures.Add(new TextureParameter(name, index, samplerIndex, (kind & 1) == 1, (int)(kind >> 1)));
		}

		int viewCount = reader.ReadCount(MinimumResourceSize);
		for (int i = 0; i < viewCount; i++)
		{
			string name = reader.ReadAlignedString();
			int index = ReadBinding(reader, hasExtraData);
			int originalIndex = ReadBinding(reader, hasExtraData);
			result.Uavs.Add(new UavParameter(name, index, originalIndex));
		}

		int constantBufferCount = reader.ReadCount(MinimumResourceSize);
		for (int i = 0; i < constantBufferCount; i++)
		{
			string name = reader.ReadAlignedString();
			result.ConstantBufferBindings.Add(new BufferBinding(name, ReadBinding(reader, hasExtraData), 0));
		}

		int bufferCount = reader.ReadCount(MinimumResourceSize);
		for (int i = 0; i < bufferCount; i++)
		{
			string name = reader.ReadAlignedString();
			int index = ReadBinding(reader, hasExtraData);
			int arraySize = reader.ReadInt32();
			if (hasBufferType)
			{
				reader.ReadInt32();
			}
			result.Buffers.Add(new BufferBinding(name, index, arraySize));
		}

		int samplerCount = reader.ReadCount(MinimumResourceSize);
		for (int i = 0; i < samplerCount; i++)
		{
			int bindPoint = ReadBinding(reader, hasExtraData);
			result.Samplers.Add(new SamplerParameter(reader.ReadUInt32(), bindPoint));
		}

		return result;
	}

	/// <summary>
	/// The reason why a program with specialization constants is not decompiled.
	/// </summary>
	/// <remarks>
	/// They stand for dynamic keywords, and a player sets them when it creates the program. The decompiled program would only have
	/// the default of each one, so it would be wrong without a sign of it.
	/// </remarks>
	public static ShaderBlobException CreateSpecializationConstantException(int count)
	{
		return new ShaderBlobException($"The program has {count} specialization constants, which are not supported.");
	}

	private static ConstantBuffer ReadGroup(ShaderBlobReader reader)
	{
		string name = reader.ReadAlignedString();
		int usedSize = reader.ReadInt32();
		List<ConstantBufferParameter> parameters = ReadMembers(reader, string.Empty);
		int structCount = reader.ReadCount(MinimumGroupSize);
		List<StructParameter> structs = new(structCount);
		for (int i = 0; i < structCount; i++)
		{
			string structName = reader.ReadAlignedString();
			int index = reader.ReadInt32();
			int arraySize = reader.ReadInt32();
			int structSize = reader.ReadInt32();
			structs.Add(new StructParameter(structName, index, arraySize, structSize, ReadMembers(reader, structName)));
		}
		return new ConstantBuffer(name, usedSize, false, parameters, structs);
	}

	/// <summary>
	/// Reads the vectors and then the matrices of a buffer or struct, and puts them in the order of their offsets.
	/// </summary>
	private static List<ConstantBufferParameter> ReadMembers(ShaderBlobReader reader, string structName)
	{
		List<ConstantBufferParameter> members = [];
		for (int kind = 0; kind < 2; kind++)
		{
			bool isMatrix = kind == 1;
			int count = reader.ReadCount(MinimumMemberSize);
			for (int i = 0; i < count; i++)
			{
				string name = reader.ReadAlignedString();
				if (structName.Length > 0)
				{
					name = $"{structName}.{name}";
				}
				// The number of components of a vector or rows of a matrix, and the type in the upper half.
				uint shape = reader.ReadUInt32();
				int size = (int)(shape & 0xFFFF);
				ShaderParamType type = (ShaderParamType)(shape >> 16);
				int arraySize = reader.ReadInt32();
				int index = reader.ReadInt32();
				members.Add(new ConstantBufferParameter(name, type, isMatrix ? size : 1, size, isMatrix, arraySize, index));
			}
		}
		members.Sort((a, b) => a.Index.CompareTo(b.Index));
		return members;
	}

	private static int ReadBinding(ShaderBlobReader reader, bool hasExtraData)
	{
		uint encodedData = reader.ReadUInt32();
		uint slot = reader.ReadUInt32();
		if (hasExtraData)
		{
			reader.ReadUInt32();
		}
		return SerializedBindings.GetIndex(encodedData, slot);
	}
}
