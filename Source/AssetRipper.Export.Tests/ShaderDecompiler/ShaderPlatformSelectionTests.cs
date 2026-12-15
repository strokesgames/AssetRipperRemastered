using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for choosing a platform, reading that platform's blob, and pairing stages into variants.
/// </summary>
internal class ShaderPlatformSelectionTests
{
	[Test]
	public async Task Direct3D11IsPreferredWhenNoPlatformIsRequested()
	{
		bool found = ShaderPlatformSelector.TrySelect([GPUPlatform.Vulkan, GPUPlatform.D3D11, GPUPlatform.Gles3x], null, out GPUPlatform platform, out int index);

		using (Assert.Multiple())
		{
			await Assert.That(found).IsTrue();
			await Assert.That(platform).IsEqualTo(GPUPlatform.D3D11);
			await Assert.That(index).IsEqualTo(1);
		}
	}

	[Test]
	public async Task RequestedPlatformThatTheShaderLacksIsNotSelected()
	{
		bool found = ShaderPlatformSelector.TrySelect([GPUPlatform.D3D11], GPUPlatform.Vulkan, out _, out int index);

		using (Assert.Multiple())
		{
			await Assert.That(found).IsFalse();
			await Assert.That(index).IsEqualTo(-1);
		}
	}

	[Test]
	public async Task BlobOfThePlatformAtTheSelectedIndexIsDecompressed()
	{
		UnityVersion version = new(2022, 3, 62);
		IShader shader = AssetCreator.CreateCollection(version).CreateShader();
		byte[] vulkanSegment = ShaderBlobBuilder.Segment(true, ShaderBlobBuilder.SubProgram2021((int)ShaderGpuProgramType55.SPIRV, [1]));
		byte[] direct3DSegment = ShaderBlobBuilder.Segment(true, ShaderBlobBuilder.SubProgram2021((int)ShaderGpuProgramType55.DX11PixelSM50, [2, 2]), ShaderBlobBuilder.SubProgram2021((int)ShaderGpuProgramType55.DX11VertexSM50, [3]));
		byte[] vulkanCompressed = ShaderBlobTests.Compress(vulkanSegment);
		byte[] direct3DCompressed = ShaderBlobTests.Compress(direct3DSegment);

		shader.CompressedBlob = [.. vulkanCompressed, .. direct3DCompressed];
		shader.Platforms!.Add((uint)GPUPlatform.Vulkan);
		shader.Platforms.Add((uint)GPUPlatform.D3D11);
		AddSegment(shader, 0, (uint)vulkanCompressed.Length, (uint)vulkanSegment.Length);
		AddSegment(shader, (uint)vulkanCompressed.Length, (uint)direct3DCompressed.Length, (uint)direct3DSegment.Length);

		IReadOnlyList<GPUPlatform> platforms = ShaderPlatformSelector.GetPlatforms(shader);
		ShaderPlatformSelector.TrySelect(platforms, null, out _, out int index);
		ShaderPlatformBlob blob = ShaderPlatformBlob.Decompress(shader, index);

		using (Assert.Multiple())
		{
			await Assert.That(index).IsEqualTo(1);
			await Assert.That(blob.Entries.Count).IsEqualTo(2);
			await Assert.That(blob.GetSubProgram(0).ProgramType).IsEqualTo((int)ShaderGpuProgramType55.DX11PixelSM50);
			await Assert.That(blob.GetSubProgram(1).ProgramData).IsEquivalentTo(new byte[] { 3 });
		}
	}

	[Test]
	public async Task StagesArePairedByKeywordSet()
	{
		ShaderSubProgramReference vertexPlain = Reference(ShaderType.Vertex, 0);
		ShaderSubProgramReference vertexFog = Reference(ShaderType.Vertex, 1);
		ShaderSubProgramReference fragmentPlain = Reference(ShaderType.Fragment, 2);
		ShaderSubProgramReference fragmentFog = Reference(ShaderType.Fragment, 3);

		List<ShaderPassVariant> variants = ShaderVariantCollector.BuildVariants(
		[
			(vertexPlain, ShaderKeywordSet.Empty),
			(vertexFog, new ShaderKeywordSet(["FOG_LINEAR"])),
			(fragmentPlain, ShaderKeywordSet.Empty),
			(fragmentFog, new ShaderKeywordSet(["FOG_LINEAR"])),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(variants.Count).IsEqualTo(2);
			await Assert.That(variants[1].GetStage(ShaderType.Vertex)).IsSameReferenceAs(vertexFog);
			await Assert.That(variants[1].GetStage(ShaderType.Fragment)).IsSameReferenceAs(fragmentFog);
			await Assert.That(variants[0].GetStage(ShaderType.Fragment)).IsSameReferenceAs(fragmentPlain);
		}
	}

	[Test]
	public async Task FragmentOnlyKeywordUsesTheClosestVertexProgram()
	{
		ShaderSubProgramReference vertex = Reference(ShaderType.Vertex, 0);
		ShaderSubProgramReference fragmentShadows = Reference(ShaderType.Fragment, 1);

		List<ShaderPassVariant> variants = ShaderVariantCollector.BuildVariants(
		[
			(vertex, new ShaderKeywordSet(["FOG_LINEAR"])),
			(fragmentShadows, new ShaderKeywordSet(["FOG_LINEAR", "_SHADOWS_SOFT"])),
		]);

		ShaderPassVariant soft = variants.Single(v => v.Keywords.Contains("_SHADOWS_SOFT"));
		await Assert.That(soft.GetStage(ShaderType.Vertex)).IsSameReferenceAs(vertex);
	}

	[Test]
	public async Task KeywordSetsIgnoreOrderAndDuplicates()
	{
		ShaderKeywordSet first = new(["B", "A", "A"]);
		ShaderKeywordSet second = new(["A", "B"]);

		using (Assert.Multiple())
		{
			await Assert.That(first).IsEqualTo(second);
			await Assert.That(first.Keywords).IsEquivalentTo(new string[] { "A", "B" });
		}
	}

	private static ShaderSubProgramReference Reference(ShaderType stage, uint blobIndex)
	{
		ShaderGpuProgramType type = stage == ShaderType.Vertex ? ShaderGpuProgramType.DX11VertexSM50 : ShaderGpuProgramType.DX11PixelSM50;
		return new ShaderSubProgramReference(stage, type, blobIndex, null, 0, null);
	}

	private static void AddSegment(IShader shader, uint offset, uint compressedLength, uint decompressedLength)
	{
		shader.Offsets_AssetList_AssetList_UInt32!.AddNew().Add(offset);
		shader.CompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add(compressedLength);
		shader.DecompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add(decompressedLength);
	}
}
