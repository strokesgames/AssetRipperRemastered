using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Tests for mapping Unity's Vulkan bindings and vertex channels to HLSL registers and semantics.
/// </summary>
internal class VulkanBindingTests
{
	[Test]
	public async Task UnityBindingNumbersHoldTheSetAndTheBinding()
	{
		int index = VulkanTestPrograms.VertexBinding(1, 3) | (0x08 << 24);

		using (Assert.Multiple())
		{
			await Assert.That(VulkanBindings.GetSet(index)).IsEqualTo(1u);
			await Assert.That(VulkanBindings.GetBinding(index)).IsEqualTo(3u);
		}
	}

	[Test]
	public async Task PerStageGlobalsAreMergedIntoOneGlobalsBuffer()
	{
		ShaderParameters parameters = VulkanTestPrograms.UnlitParameters();
		parameters.ConstantBuffers[1].Parameters.Add(new ConstantBufferParameter("_MainTex_ST", ShaderParamType.Float, 1, 4, false, 0, 16));

		VulkanBindings bindings = VulkanBindings.Create(parameters);
		ConstantBuffer globals = bindings.Parameters.ConstantBuffers.Single();

		using (Assert.Multiple())
		{
			await Assert.That(globals.Name).IsEqualTo("$Globals");
			await Assert.That(globals.Parameters.Single(p => p.Name == "_Color").Index).IsEqualTo(144).Because("fragment members follow the vertex buffer");
			await Assert.That(bindings.TryGetConstantBuffer(1, 0, 0, out int register, out int offset)).IsTrue();
			await Assert.That(offset).IsEqualTo(144);
			await Assert.That(bindings.TryGetConstantBuffer(1, 0, 20, out _, out int sharedOffset)).IsTrue();
			await Assert.That(sharedOffset).IsEqualTo(132).Because("a member both stages have keeps the vertex offset");
			await Assert.That(bindings.TryGetConstantBuffer(1, 1, 64, out int vertexRegister, out int vertexOffset)).IsTrue();
			await Assert.That(vertexOffset).IsEqualTo(64);
			await Assert.That(vertexRegister).IsEqualTo(register);
		}
	}

	[Test]
	public async Task HashSuffixesAreRemovedFromBufferNames()
	{
		using (Assert.Multiple())
		{
			await Assert.That(VulkanBindings.GetSourceName("UnityStereoGlobals3395759431")).IsEqualTo("UnityStereoGlobals");
			await Assert.That(VulkanBindings.GetSourceName("UnityInstancing_PerDraw0")).IsEqualTo("UnityInstancing_PerDraw0");
			await Assert.That(VulkanBindings.IsStageGlobals("VGlobals1823259984")).IsTrue();
			await Assert.That(VulkanBindings.IsStageGlobals("UnityPerMaterial")).IsFalse();
		}
	}

	[Test]
	public async Task TexturesAndSamplersAreNumberedInBindingOrder()
	{
		// Unity 2021 style: a separate sampler at binding 0 and its texture at binding 1; a combined image sampler at binding 2.
		ShaderParameters parameters = new();
		parameters.Textures.Add(new TextureParameter("_Second", VulkanTestPrograms.FragmentBinding(0, 2), -1, false, 2));
		parameters.Textures.Add(new TextureParameter("_MainTex", VulkanTestPrograms.FragmentBinding(0, 1), VulkanTestPrograms.FragmentBinding(0, 0), false, 2));

		VulkanBindings bindings = VulkanBindings.Create(parameters);
		TextureParameter main = bindings.Parameters.Textures.Single(t => t.Name == "_MainTex");
		TextureParameter second = bindings.Parameters.Textures.Single(t => t.Name == "_Second");

		using (Assert.Multiple())
		{
			await Assert.That(main.Index).IsEqualTo(0);
			await Assert.That(second.Index).IsEqualTo(1);
			await Assert.That(main.SamplerIndex).IsEqualTo(0);
			await Assert.That(second.SamplerIndex).IsEqualTo(1);
			await Assert.That(bindings.GetSamplerRegister(0, 0)).IsEqualTo(0);
			await Assert.That(bindings.GetCombinedSamplerRegister(0, 2)).IsEqualTo(1);
			await Assert.That(bindings.GetUavRegister(2, 0)).IsEqualTo(1).Because("u0 is taken by the render target in a pixel shader");
		}
	}

	[Test]
	public async Task CombinedSamplerAfterASharedSamplerKeepsItsTextureRegister()
	{
		// A separate sampler at binding 0 serves the textures at bindings 1 and 2; binding 3 is a combined image sampler.
		ShaderParameters parameters = SharedSamplerParameters();

		VulkanBindings bindings = VulkanBindings.Create(parameters);
		TextureParameter mask = bindings.Parameters.Textures.Single(t => t.Name == "_Mask");
		TextureParameter detail = bindings.Parameters.Textures.Single(t => t.Name == "_DetailTex");

		using (Assert.Multiple())
		{
			await Assert.That(detail.Index).IsEqualTo(1);
			await Assert.That(detail.SamplerIndex).IsEqualTo(0);
			await Assert.That(mask.Index).IsEqualTo(2);
			await Assert.That(mask.SamplerIndex).IsEqualTo(1);
			await Assert.That(bindings.GetTextureRegister(0, 3)).IsEqualTo(2);
			await Assert.That(bindings.GetCombinedSamplerRegister(0, 3)).IsEqualTo(1).Because("the samplers are numbered apart from the textures");
		}
	}

	[Test]
	public async Task UnorderedAccessViewsKeepTheRegistersOfTheSource()
	{
		// DXC's order: the texture at binding 0 was register(u2) in the source, the counters at binding 1 register(u1).
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_PixelLog", VulkanTestPrograms.FragmentBinding(0, 0), 2));
		parameters.Uavs.Add(new UavParameter("_PixelCounters", VulkanTestPrograms.FragmentBinding(0, 1), 1));

		VulkanBindings bindings = VulkanBindings.Create(parameters);

		using (Assert.Multiple())
		{
			await Assert.That(bindings.Parameters.Uavs.Single(u => u.Name == "_PixelLog").Index).IsEqualTo(2);
			await Assert.That(bindings.Parameters.Uavs.Single(u => u.Name == "_PixelCounters").Index).IsEqualTo(1);
			await Assert.That(bindings.GetUavRegister(0, 0)).IsEqualTo(2);
			await Assert.That(bindings.GetUavRegister(0, 1)).IsEqualTo(1);
			await Assert.That(bindings.GetUavRegister(0, 5)).IsEqualTo(3).Because("a view Unity did not record comes after the recorded ones");
		}
	}

	[Test]
	[Arguments(1, 1, 1, "two views cannot share a register")]
	[Arguments(0, 2, 1, "u0 belongs to the render target")]
	[Arguments(1, 3, 2, "the second render target takes u1")]
	public async Task UnorderedAccessViewsWithoutUsableSourceRegistersAreNumberedInBindingOrder(int first, int second, int renderTargets, string reason)
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Second", VulkanTestPrograms.FragmentBinding(0, 1), second));
		parameters.Uavs.Add(new UavParameter("_First", VulkanTestPrograms.FragmentBinding(0, 0), first));

		VulkanBindings bindings = VulkanBindings.Create(parameters, renderTargets);
		int start = Math.Max(1, renderTargets);

		using (Assert.Multiple())
		{
			await Assert.That(bindings.Parameters.Uavs.Single(u => u.Name == "_First").Index).IsEqualTo(start).Because(reason);
			await Assert.That(bindings.Parameters.Uavs.Single(u => u.Name == "_Second").Index).IsEqualTo(start + 1).Because(reason);
		}
	}

	/// <summary>
	/// Unity's parameters for a separate sampler at binding 0 that the textures at bindings 1 and 2 share, and a combined image
	/// sampler at binding 3.
	/// </summary>
	public static ShaderParameters SharedSamplerParameters()
	{
		ShaderParameters parameters = new();
		parameters.Textures.Add(new TextureParameter("_MainTex", VulkanTestPrograms.FragmentBinding(0, 1), VulkanTestPrograms.FragmentBinding(0, 0), false, 2));
		parameters.Textures.Add(new TextureParameter("_DetailTex", VulkanTestPrograms.FragmentBinding(0, 2), VulkanTestPrograms.FragmentBinding(0, 0), false, 2));
		parameters.Textures.Add(new TextureParameter("_Mask", VulkanTestPrograms.FragmentBinding(0, 3), -1, false, 2));
		return parameters;
	}

	[Test]
	public async Task BindChannelAttributesMapToTheLocationBefore()
	{
		SpirvModule vertex = SpirvModule.Parse(VulkanTestPrograms.PassThroughVertex());

		VulkanInterface stageInterface = VulkanInterface.Create(
			[new ShaderBindChannel(0, VertexComponent.Attrib1), new ShaderBindChannel(5, VertexComponent.Attrib2)], vertex, null);

		using (Assert.Multiple())
		{
			await Assert.That(stageInterface.VertexInputs[0]).IsEqualTo(("POSITION", 0));
			await Assert.That(stageInterface.VertexInputs[1]).IsEqualTo(("TEXCOORD", 1));
		}
	}

	[Test]
	public async Task VaryingsKeepTheirDebugNamesAndOthersGetFreeTexcoords()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint named = b.Location(SpirvStorageClass.Output, float4, 1, "vs_TEXCOORD0");
		uint color = b.Location(SpirvStorageClass.Output, float4, 0);
		uint other = b.Location(SpirvStorageClass.Output, float4, 2);
		(uint main, _) = b.BeginFunction(b.Void);
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Vertex, main, named, color, other);

		VulkanInterface stageInterface = VulkanInterface.Create([], SpirvModule.Parse(b.Build()), null);

		using (Assert.Multiple())
		{
			await Assert.That(stageInterface.Varyings[(1, 0)]).IsEqualTo(("TEXCOORD", 0));
			await Assert.That(stageInterface.Varyings[(0, 0)]).IsEqualTo(("TEXCOORD", 1));
			await Assert.That(stageInterface.Varyings[(2, 0)]).IsEqualTo(("TEXCOORD", 2));
		}
	}

	[Test]
	[Arguments("vs_TEXCOORD3", "TEXCOORD", 3)]
	[Arguments("in_POSITION0", "POSITION", 0)]
	[Arguments("vs_COLOR0", "COLOR", 0)]
	[Arguments("vs_SV_InstanceID0", "SV_INSTANCEID", 0)]
	public async Task SemanticsAreReadFromHlslccNames(string name, string semantic, int index)
	{
		bool parsed = VulkanInterface.TryParseSemantic(name, out string actualSemantic, out int actualIndex);

		using (Assert.Multiple())
		{
			await Assert.That(parsed).IsTrue();
			await Assert.That(actualSemantic).IsEqualTo(semantic);
			await Assert.That(actualIndex).IsEqualTo(index);
		}
	}
}
