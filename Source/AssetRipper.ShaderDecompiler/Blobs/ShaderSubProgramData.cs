using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// One sub-program entry of a shader blob: the compiled program, its keywords and vertex bindings.
/// </summary>
/// <remarks>
/// Before Unity 2021.2 the entry also carries the sub-program's parameters.
/// From 2021.2 the parameters live in a separate entry referenced by the serialized parameter blob index.
/// </remarks>
internal sealed class ShaderSubProgramData
{
	private ShaderSubProgramData(int blobVersion, int programType, IReadOnlyList<string> globalKeywords, IReadOnlyList<string> localKeywords, byte[] programData, IReadOnlyList<ShaderBindChannel> bindChannels, int sourceMap)
	{
		BlobVersion = blobVersion;
		ProgramType = programType;
		GlobalKeywords = globalKeywords;
		LocalKeywords = localKeywords;
		ProgramData = programData;
		BindChannels = bindChannels;
		SourceMap = sourceMap;
	}

	/// <summary>
	/// The blob version number stored at the start of the entry.
	/// </summary>
	public int BlobVersion { get; }

	/// <summary>
	/// The raw GPU program type, numbered as ShaderGpuProgramType53 or ShaderGpuProgramType55 depending on the Unity version.
	/// </summary>
	public int ProgramType { get; }

	/// <summary>
	/// The global keywords stored in the blob (all keywords from 2021.2).
	/// </summary>
	public IReadOnlyList<string> GlobalKeywords { get; }

	/// <summary>
	/// The local keywords stored in the blob (2019.1 to 2021.1 only).
	/// </summary>
	public IReadOnlyList<string> LocalKeywords { get; }

	/// <summary>
	/// The compiled program, including Unity's platform-specific header.
	/// </summary>
	public byte[] ProgramData { get; }

	/// <summary>
	/// The vertex channel bindings.
	/// </summary>
	public IReadOnlyList<ShaderBindChannel> BindChannels { get; }

	/// <summary>
	/// The mask of source channels the bindings use.
	/// </summary>
	public int SourceMap { get; }

	/// <summary>
	/// The parameters stored in the same entry, or null when they live in a separate parameter entry.
	/// </summary>
	public ShaderParameters? EmbeddedParameters { get; private set; }

	/// <summary>
	/// Reads a sub-program entry.
	/// </summary>
	/// <param name="reader">A reader positioned at the start of the entry and limited to it.</param>
	/// <param name="version">The Unity version of the shader.</param>
	public static ShaderSubProgramData Read(ShaderBlobReader reader, UnityVersion version)
	{
		int blobVersion = ReadAndCheckVersion(reader, version);

		int programType = reader.ReadInt32();
		reader.ReadInt32(); // ALU statistic
		reader.ReadInt32(); // texture statistic
		reader.ReadInt32(); // flow statistic
		if (ShaderBlobLayout.HasStatsTempRegister(version))
		{
			reader.ReadInt32();
		}

		string[] globalKeywords = reader.ReadAlignedStringArray();
		string[] localKeywords = ShaderBlobLayout.HasLocalKeywords(version) ? reader.ReadAlignedStringArray() : [];

		byte[] programData = reader.ReadByteArray();
		reader.Align();

		int sourceMap = reader.ReadInt32();
		int bindCount = reader.ReadCount(2 * sizeof(uint));
		ShaderBindChannel[] channels = new ShaderBindChannel[bindCount];
		for (int i = 0; i < bindCount; i++)
		{
			uint source = reader.ReadUInt32();
			VertexComponent target = (VertexComponent)reader.ReadUInt32();
			channels[i] = new ShaderBindChannel(source, target);
			if (source < 32)
			{
				sourceMap |= 1 << (int)source;
			}
		}

		ShaderSubProgramData result = new(blobVersion, programType, globalKeywords, localKeywords, programData, channels, sourceMap);
		if (reader.Remaining > 0)
		{
			result.EmbeddedParameters = ShaderParameterReader.Read(reader, version);
		}
		return result;
	}

	/// <summary>
	/// Reads the blob version at the start of an entry and checks it against the version this Unity version writes.
	/// </summary>
	/// <exception cref="ShaderBlobException">The version does not match, so the layout is unknown.</exception>
	public static int ReadAndCheckVersion(ShaderBlobReader reader, UnityVersion version)
	{
		int blobVersion = reader.ReadInt32();
		if (!ShaderBlobLayout.IsKnownProgramVersion(blobVersion, version))
		{
			int expected = ShaderBlobLayout.GetExpectedProgramVersion(version);
			throw new ShaderBlobException($"Sub-program blob version {blobVersion} does not match the version {expected} expected for Unity {version}.");
		}
		return blobVersion;
	}
}
