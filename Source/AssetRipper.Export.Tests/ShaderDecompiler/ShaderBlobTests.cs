using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using K4os.Compression.LZ4;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for reading sub-program and parameter entries from decompressed shader blobs.
/// </summary>
internal class ShaderBlobTests
{
	private static readonly UnityVersion Unity2022 = new(2022, 3, 62);

	[Test]
	public async Task SubProgramEntryIsReadWithItsKeywordsAndProgramData()
	{
		byte[] program = [1, 2, 3, 4, 5];
		byte[] segment = ShaderBlobBuilder.Segment(true, ShaderBlobBuilder.SubProgram2021(17, program, "_ALPHATEST_ON", "FOG_LINEAR"));
		ShaderPlatformBlob blob = new([segment], Unity2022);

		ShaderSubProgramData data = blob.GetSubProgram(0);

		using (Assert.Multiple())
		{
			await Assert.That(data.ProgramType).IsEqualTo(17);
			await Assert.That(data.GlobalKeywords).IsEquivalentTo(new string[] { "_ALPHATEST_ON", "FOG_LINEAR" });
			await Assert.That(data.ProgramData).IsEquivalentTo(program);
			await Assert.That(data.BindChannels.Count).IsEqualTo(1);
			await Assert.That(data.BindChannels[0].Target).IsEqualTo(VertexComponent.Vertex);
			await Assert.That(data.EmbeddedParameters).IsNull();
		}
	}

	[Test]
	public async Task LocalKeywordsAreReadBefore2021_2()
	{
		UnityVersion version = new(2020, 3, 0);
		byte[] entry = new ShaderBlobBuilder()
			.Int(201806140)
			.Int(17)
			.Int(1).Int(1).Int(1).Int(1)
			.Strings("GLOBAL_A")
			.Strings("_LOCAL_B")
			.ByteArray([9])
			.Int(0)
			.Int(0)
			// Before 2021.2 the parameters follow in the same entry: no groups and no bindings.
			.Int(0).Int(0)
			.ToArray();
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, entry)], version);

		ShaderSubProgramData data = blob.GetSubProgram(0);

		using (Assert.Multiple())
		{
			await Assert.That(data.GlobalKeywords).IsEquivalentTo(new string[] { "GLOBAL_A" });
			await Assert.That(data.LocalKeywords).IsEquivalentTo(new string[] { "_LOCAL_B" });
			await Assert.That(data.EmbeddedParameters).IsNotNull();
		}
	}

	[Test]
	public async Task ParameterEntryReadsConstantBuffersAndBindings()
	{
		byte[] parameters = new ShaderBlobBuilder()
			.Int(202012090)
			.Int(2)
			// The first group holds loose parameters.
			.String(string.Empty).Int(0).Int(0).Int(0)
			.String("UnityPerMaterial").Int(32).Int(2)
				.String("_BaseColor").Int((int)ShaderParamType.Float).Int(4).Int(1).Int(0).Int(0).Int(0)
				.String("_Cutoff").Int((int)ShaderParamType.Float).Int(1).Int(1).Int(0).Int(0).Int(16)
			.Int(0)
			.Int(3)
			.String("_BaseMap").Int(0).Int(2).Int(1).Int((2 << 1) | 0)
			.String("UnityPerMaterial").Int(1).Int(3).Int(0)
			.String("sampler_linear_clamp").Int(4).Int(5).Int(0x42)
			.ToArray();
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, parameters)], Unity2022);

		ShaderParameters result = blob.GetParameterEntry(0);

		using (Assert.Multiple())
		{
			await Assert.That(result.ConstantBuffers.Count).IsEqualTo(1);
			await Assert.That(result.ConstantBuffers[0].Name).IsEqualTo("UnityPerMaterial");
			await Assert.That(result.ConstantBuffers[0].Parameters[1].Index).IsEqualTo(16);
			await Assert.That(result.Textures[0]).IsEqualTo(new TextureParameter("_BaseMap", 2, 1, false, 2));
			await Assert.That(result.FindConstantBufferByRegister(3)?.Name).IsEqualTo("UnityPerMaterial");
			await Assert.That(result.Samplers[0]).IsEqualTo(new SamplerParameter(0x42, 5));
		}
	}

	[Test]
	public async Task EntryWithAnotherBlobVersionIsRejected()
	{
		byte[] entry = new ShaderBlobBuilder().Int(201806140).Int(17).ToArray();
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, entry)], Unity2022);

		await Assert.That(() => blob.GetSubProgram(0)).Throws<ShaderBlobException>();
	}

	[Test]
	public async Task TruncatedEntryThrowsABlobException()
	{
		byte[] full = ShaderBlobBuilder.SubProgram2021(17, [1, 2, 3, 4]);
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, full[..30])], Unity2022);

		await Assert.That(() => blob.GetSubProgram(0)).Throws<ShaderBlobException>();
	}

	[Test]
	public async Task BlobIndexOutsideTheTableThrowsABlobException()
	{
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, ShaderBlobBuilder.SubProgram2021(17, [1]))], Unity2022);

		await Assert.That(() => blob.GetSubProgram(5)).Throws<ShaderBlobException>();
	}

	[Test]
	public async Task EntriesAreReadFromTheSegmentTheTableNames()
	{
		byte[] entry = ShaderBlobBuilder.SubProgram2021(18, [7, 7]);
		byte[] table = new ShaderBlobBuilder().Int(1).Int(4).Int(entry.Length).Int(1).ToArray();
		byte[] second = new ShaderBlobBuilder().Int(0).Bytes(entry).ToArray();
		ShaderPlatformBlob blob = new([table, second], Unity2022);

		ShaderSubProgramData data = blob.GetSubProgram(0);

		await Assert.That(data.ProgramType).IsEqualTo(18);
	}

	[Test]
	public async Task SegmentDecompressesToItsDeclaredLength()
	{
		byte[] original = new byte[300];
		for (int i = 0; i < original.Length; i++)
		{
			original[i] = (byte)(i % 7);
		}
		byte[] compressed = Compress(original);

		byte[] result = ShaderPlatformBlob.DecompressSegment(compressed, 0, (uint)compressed.Length, (uint)original.Length);

		await Assert.That(result).IsEquivalentTo(original);
	}

	[Test]
	public async Task SegmentWithAWrongLengthIsRejected()
	{
		byte[] original = new byte[64];
		byte[] compressed = Compress(original);

		await Assert.That(() => ShaderPlatformBlob.DecompressSegment(compressed, 0, (uint)compressed.Length, 80)).Throws<ShaderBlobException>();
	}

	/// <summary>
	/// LZ4-compresses data as Unity stores shader blob segments.
	/// </summary>
	public static byte[] Compress(byte[] data)
	{
		byte[] buffer = new byte[LZ4Codec.MaximumOutputSize(data.Length)];
		int length = LZ4Codec.Encode(data, 0, data.Length, buffer, 0, buffer.Length);
		return buffer[..length];
	}
}
