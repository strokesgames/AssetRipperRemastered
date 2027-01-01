using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgramParameters;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// The parameter entries of shader blobs since Unity 6000.6, where registers are stored as bindings.
/// </summary>
internal class ShaderBindingParameterTests
{
	private const int Unity6000_6BlobVersion = 202605290;
	private const int Unity7BlobVersion = 202609280;
	private const int NoRegister = -1;

	private static readonly UnityVersion Unity6000_5 = UnityVersion.Parse("6000.5.3f1");
	private static readonly UnityVersion Unity6000_6 = UnityVersion.Parse("6000.6.0f1");
	private static readonly UnityVersion Unity7 = UnityVersion.Parse("7000.0.0a23");

	[Test]
	public async Task Unity6000_6EntryHasTheRegistersOfEarlierVersions()
	{
		byte[] entry = new ShaderBlobBuilder()
			.Int(Unity6000_6BlobVersion)
			.Int(2)
			// The parameters outside any constant buffer.
			.String(string.Empty).Int(0).Int(0).Int(0).Int(0)
			.String("Lights").Int(256)
				.Int(2)
					.String("_Count").Int(1 | (int)ShaderParamType.UInt << 16).Int(0).Int(240)
					.String("_Color").Int(4).Int(3).Int(16)
				.Int(1)
					.String("_Matrix").Int(4).Int(0).Int(128)
				.Int(1)
					.String("_Items").Int(192).Int(2).Int(16)
						.Int(1)
							.String("position").Int(3).Int(0).Int(0)
						.Int(0)
			.Int(2)
				.String("_MainTex").Int(0).Int(0x08000003).Int(0).Int(NoRegister).Int(2 << 1)
				.String("_Samples").Int(0).Int(4).Int(0).Int(5).Int((int)(2 << 1 | 1))
			.Int(1)
				.String("_Image").Int(0).Int(0x08000006).Int(0).Int(4)
			.Int(1)
				.String("Lights").Int(0).Int(0x04010001)
			.Int(1)
				.String("_Values").Int(0).Int(7).Int(1).Int(1)
			.Int(1)
				.Int(0).Int(8).Int(0x55)
			.ToArray();

		ShaderParameters parameters = Read(entry, Unity6000_6);

		ConstantBuffer buffer = parameters.ConstantBuffers.Single();
		using (Assert.Multiple())
		{
			await Assert.That(parameters.LooseParameters?.Name).IsEqualTo(string.Empty);
			await Assert.That(buffer.Name).IsEqualTo("Lights");
			await Assert.That(buffer.Size).IsEqualTo(256);
			await Assert.That(buffer.Parameters.Select(Describe).ToArray()).IsEquivalentTo(new string[] { "_Color Float 1x4[3] @16", "_Matrix Float 4x4[0] @128", "_Count UInt 1x1[0] @240" });
			await Assert.That(buffer.Structs.Single().Index).IsEqualTo(192);
			await Assert.That(buffer.Structs.Single().ArraySize).IsEqualTo(2);
			await Assert.That(buffer.Structs.Single().Size).IsEqualTo(16);
			await Assert.That(Describe(buffer.Structs.Single().Parameters.Single())).IsEqualTo("_Items.position Float 1x3[0] @0");
			await Assert.That(parameters.Textures.ToArray()).IsEquivalentTo(new TextureParameter[] { new("_MainTex", 0x08000003, -1, false, 2), new("_Samples", 4, 5, true, 2) });
			await Assert.That(parameters.Uavs.Single()).IsEqualTo(new UavParameter("_Image", 0x08000006, 4));
			await Assert.That(parameters.ConstantBufferBindings.Single()).IsEqualTo(new BufferBinding("Lights", 0x04010001, 0));
			await Assert.That(parameters.Buffers.Single()).IsEqualTo(new BufferBinding("_Values", 7, 1));
			await Assert.That(parameters.Samplers.Single()).IsEqualTo(new SamplerParameter(0x55, 8));
		}
	}

	/// <summary>
	/// The numbers are from a shader built with 7000.0.0a23 for Vulkan. Built with 6000.5.3f1, it has the registers in the comments.
	/// </summary>
	[Test]
	public async Task Unity7EntryKeepsTheDescriptorSetOutsideTheSlot()
	{
		byte[] entry = new ShaderBlobBuilder()
			.Int(Unity7BlobVersion)
			.Int(0)
			.Int(1)
			.String("PGlobals").Int(96).Int(0).Int(0).Int(0)
			.Int(2)
				.String("_Mask").Int(0x30010200).Int(1).Int(0).Int(unchecked((int)0x90000000)).Int(NoRegister).Int(0).Int(4) // 0x08000001 and none
				.String("_Volume").Int(0x40010200).Int(2).Int(0).Int(0x50010200).Int(8).Int(0).Int(6) // 0x08000002 and 0x08000008
			.Int(1)
				.String("_Image").Int(0x30030200).Int(3).Int(0).Int(0x30030200).Int(4).Int(0) // 0x08000003 and 4
			.Int(1)
				.String("PGlobals").Int(0x00010201).Int(0).Int(0) // 0x08010000
			.Int(1)
				.String("_Colors").Int(0x10010200).Int(4).Int(0).Int(1) // 0x08000004
			.Int(1)
				.Int(0x50010200).Int(7).Int(0).Int(0x55) // 0x08000007
			.ToArray();

		ShaderParameters parameters = Read(entry, Unity7);

		using (Assert.Multiple())
		{
			await Assert.That(parameters.ConstantBuffers.Single().Name).IsEqualTo("PGlobals").Because("this layout has no group for the parameters outside any constant buffer");
			await Assert.That(parameters.ConstantBufferBindings.Single().Index).IsEqualTo(0x010000).Because("binding 0 of descriptor set 1 is not binding 0 of set 0");
			await Assert.That(parameters.Textures.ToArray()).IsEquivalentTo(new TextureParameter[] { new("_Mask", 1, -1, false, 2), new("_Volume", 2, 8, false, 3) });
			await Assert.That(parameters.Uavs.Single()).IsEqualTo(new UavParameter("_Image", 3, 4));
			await Assert.That(parameters.Buffers.Single()).IsEqualTo(new BufferBinding("_Colors", 4, 1));
			await Assert.That(parameters.Samplers.Single()).IsEqualTo(new SamplerParameter(0x55, 7));
		}
	}

	[Test]
	[Arguments(Unity6000_6BlobVersion, "6000.6.0f1", true)]
	[Arguments(Unity7BlobVersion, "7000.0.0a23", true)]
	[Arguments(202012090, "6000.6.0a2", true)]
	[Arguments(202012090, "6000.5.3f1", true)]
	[Arguments(Unity6000_6BlobVersion, "6000.5.3f1", false)]
	[Arguments(Unity7BlobVersion + 1, "7000.0.0a23", false)]
	public async Task ProgramsAreReadWhenTheirBlobVersionIsKnown(int blobVersion, string version, bool isKnown)
	{
		byte[] entry = ShaderBlobBuilder.SubProgram2021(17, [1, 2, 3]);
		new ShaderBlobBuilder().Int(blobVersion).ToArray().CopyTo(entry, 0);
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, entry)], UnityVersion.Parse(version));

		if (isKnown)
		{
			await Assert.That(blob.GetSubProgram(0).ProgramData).IsEquivalentTo(new byte[] { 1, 2, 3 });
		}
		else
		{
			await Assert.That(() => blob.GetSubProgram(0)).Throws<ShaderBlobException>().Because("the layout may be another one");
		}
	}

	[Test]
	public async Task SpecializationConstantsAreReportedInsteadOfIgnored()
	{
		byte[] entry = new ShaderBlobBuilder().Int(Unity7BlobVersion).Int(2).Int(0).Int(0).Int(0).Int(0).Int(0).Int(0).ToArray();
		ISerializedProgramParameters common = SerializedProgramParameters.Create(UnityVersion.Parse("6000.7.0a4"));
		common.SpecializationConstantParams!.AddNew();

		using (Assert.Multiple())
		{
			await Assert.That(() => Read(entry, Unity7)).Throws<ShaderBlobException>().WithMessageContaining("2 specialization constants");
			await Assert.That(() => CommonParameterMerger.Merge(new ShaderParameters(), common, new Dictionary<int, string>())).Throws<ShaderBlobException>().WithMessageContaining("1 specialization constants");
		}
	}

	[Test]
	public async Task EntryWithoutBindingsIsStillReadInUnity6000_5()
	{
		byte[] entry = new ShaderBlobBuilder().Int(202012090)
			.Int(1).String(string.Empty).Int(0).Int(0).Int(0)
			.Int(1).String("_MainTex").Int(0).Int(3).Int(2).Int(2 << 1)
			.ToArray();

		await Assert.That(Read(entry, Unity6000_5).Textures.Single()).IsEqualTo(new TextureParameter("_MainTex", 3, 2, false, 2));
	}

	private static ShaderParameters Read(byte[] entry, UnityVersion version)
	{
		return new ShaderPlatformBlob([ShaderBlobBuilder.Segment(true, entry)], version).GetParameterEntry(0);
	}

	private static string Describe(ConstantBufferParameter parameter)
	{
		return $"{parameter.Name} {parameter.Type} {parameter.Rows}x{parameter.Columns}[{parameter.ArraySize}] @{parameter.Index}";
	}
}
