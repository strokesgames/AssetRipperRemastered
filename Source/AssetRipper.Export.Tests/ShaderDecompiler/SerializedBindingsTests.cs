using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.SourceGenerated.Subclasses.Binding;
using AssetRipper.SourceGenerated.Subclasses.BufferBindingParameter;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderKernel;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderResource;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderVariant;
using AssetRipper.SourceGenerated.Subclasses.SamplerParameter;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgramParameters;
using AssetRipper.SourceGenerated.Subclasses.TextureParameter;
using AssetRipper.SourceGenerated.Subclasses.UAVParameter;
using ISamplerParameter = AssetRipper.SourceGenerated.Subclasses.SamplerParameter.ISamplerParameter;
using SamplerParameter = AssetRipper.ShaderDecompiler.Blobs.SamplerParameter;
using TextureParameter = AssetRipper.ShaderDecompiler.Blobs.TextureParameter;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// The registers of the parameters stored with a shader asset, which Unity 6000.6 moved from plain numbers into bindings.
/// </summary>
internal class SerializedBindingsTests
{
	/// <summary>
	/// The number of a Vulkan binding: binding 1 of descriptor set 1, used by the vertex stage. A real 6000.6 player stores it in the slot.
	/// </summary>
	private const int VulkanBinding = 0x04010001;

	private static readonly Dictionary<int, string> Names = new()
	{
		[1] = "UnityPerMaterial",
		[2] = "_MainTex",
		[3] = "_DetailTex",
		[4] = "_Colors",
		[5] = "_Output",
	};

	[Test]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.5.3f1")]
	[Arguments("6000.6.0f1")]
	[Arguments("6000.7.0a4")]
	public async Task CommonParametersKeepTheirRegisters(string version)
	{
		ISerializedProgramParameters common = SerializedProgramParameters.Create(UnityVersion.Parse(version));
		IBufferBindingParameter constantBuffer = common.ConstantBufferBindings.AddNew();
		constantBuffer.NameIndex = 1;
		Set(constantBuffer, VulkanBinding);
		AddTexture(common, 2, 3, 2);
		AddTexture(common, 3, 5, -1);
		IBufferBindingParameter buffer = common.BufferParams.AddNew();
		buffer.NameIndex = 4;
		Set(buffer, 7);
		IUAVParameter view = common.UAVParams.AddNew();
		view.NameIndex = 5;
		if (view.Has_Binding() && view.Has_OriginalBinding())
		{
			view.Binding.Slot = 9;
			view.OriginalBinding.Slot = 4;
		}
		else
		{
			view.Index = 9;
			view.OriginalIndex = 4;
		}
		AddSampler(common, 0x54, 6);
		AddSampler(common, 0x55, 8);

		ShaderParameters merged = CommonParameterMerger.Merge(new ShaderParameters(), common, Names);

		using (Assert.Multiple())
		{
			await Assert.That(merged.ConstantBufferBindings.Single().Index).IsEqualTo(VulkanBinding);
			await Assert.That(merged.Textures.Select(t => $"{t.Name} {t.Index} {t.SamplerIndex}").ToArray()).IsEquivalentTo(new string[] { "_MainTex 3 2", "_DetailTex 5 -1" });
			await Assert.That(merged.Buffers.Single().Index).IsEqualTo(7);
			await Assert.That(merged.Uavs.Single()).IsEqualTo(new UavParameter("_Output", 9, 4));
			await Assert.That(merged.Samplers.ToArray()).IsEquivalentTo(new SamplerParameter[] { new(0x54, 6), new(0x55, 8) })
				.Because("samplers are told apart by their register");
		}
	}

	[Test]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.6.0f1")]
	[Arguments("6000.7.0a4")]
	public async Task KernelResourcesKeepTheirRegisters(string version)
	{
		IComputeShaderVariant variant = ComputeShaderVariant.Create(UnityVersion.Parse(version));
		IComputeShaderKernel kernel = variant.KernelParents!.AddNew().UniqueVariants!.AddNew();
		AddResource(kernel.Cbs, "Params", 2, -1);
		AddResource(kernel.Textures, "_Source", 3, 1);
		AddResource(kernel.Textures, "_Other", 4, -1);
		AddResource(kernel.InBuffers, "_Input", 5, -1);
		AddResource(kernel.OutBuffers, "_Target", 6, -1);
		if (kernel.Has_BuiltinSamplers_AssetList_SamplerParameter_6000_6_0_a3())
		{
			SamplerParameter_6000_6_0_a3 sampler = kernel.BuiltinSamplers_AssetList_SamplerParameter_6000_6_0_a3.AddNew();
			sampler.Sampler = 0x54;
			sampler.Binding!.Slot = 7;
		}
		else
		{
			kernel.BuiltinSamplers_AssetList_ComputeShaderBuiltinSampler_2017!.AddNew().SetValues(7, 0, 0x54);
		}

		ShaderParameters parameters = ComputeShaderReader.CreateParameters(variant, kernel);

		using (Assert.Multiple())
		{
			await Assert.That(parameters.ConstantBufferBindings.Single().Index).IsEqualTo(2);
			await Assert.That(parameters.Textures.Select(t => $"{t.Name} {t.Index} {t.SamplerIndex}").ToArray()).IsEquivalentTo(new string[] { "_Source 3 1", "_Other 4 -1" });
			await Assert.That(parameters.Buffers.Single().Index).IsEqualTo(5);
			await Assert.That(parameters.Uavs.Single()).IsEqualTo(new UavParameter("_Target", 6, 6));
			await Assert.That(parameters.Samplers.Single()).IsEqualTo(new SamplerParameter(0x54, 7));
		}
	}

	private static void AddTexture(ISerializedProgramParameters common, int name, int register, int samplerRegister)
	{
		ITextureParameter texture = common.TextureParams.AddNew();
		texture.NameIndex = name;
		if (texture.Has_Binding() && texture.Has_SamplerBinding())
		{
			Set(texture.Binding, register);
			Set(texture.SamplerBinding, samplerRegister);
		}
		else
		{
			texture.Index = register;
			texture.SamplerIndex = samplerRegister;
		}
	}

	private static void AddSampler(ISerializedProgramParameters common, uint state, int register)
	{
		ISamplerParameter sampler = common.Samplers.AddNew();
		sampler.Sampler = state;
		if (sampler.Has_Binding())
		{
			Set(sampler.Binding, register);
		}
		else
		{
			sampler.BindPoint = register;
		}
	}

	private static void AddResource(AssetRipper.Assets.Generics.AccessListBase<IComputeShaderResource> resources, string name, int register, int samplerRegister)
	{
		IComputeShaderResource resource = resources.AddNew();
		resource.Name_R_Utf8String = name;
		if (resource.Has_Binding() && resource.Has_SamplerBinding())
		{
			Set(resource.Binding, register);
			Set(resource.SamplerBinding, samplerRegister);
		}
		else
		{
			resource.BindPoint = register;
			resource.SamplerBindPoint = samplerRegister;
		}
	}

	private static void Set(IBufferBindingParameter buffer, int register)
	{
		if (buffer.Has_Binding())
		{
			Set(buffer.Binding, register);
		}
		else
		{
			buffer.Index = register;
		}
	}

	private static void Set(IBinding binding, int register)
	{
		binding.Slot = unchecked((uint)register);
	}
}
