using AssetRipper.SourceGenerated.Subclasses.Binding;
using AssetRipper.SourceGenerated.Subclasses.BufferBindingParameter;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderResource;
using AssetRipper.SourceGenerated.Subclasses.TextureParameter;
using AssetRipper.SourceGenerated.Subclasses.UAVParameter;
using ISamplerParameter = AssetRipper.SourceGenerated.Subclasses.SamplerParameter.ISamplerParameter;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// Reads the registers of the parameters that are serialized with a shader asset.
/// </summary>
/// <remarks>
/// Until Unity 6000.5 every parameter stores its register as a plain number. Since 6000.6 (and 6000.7 for compute shaders) it
/// stores a <c>Binding</c>. The old fields are missing there and read as 0, so they must never be used without this class.
/// </remarks>
internal static class SerializedBindings
{
	/// <summary>
	/// The register of a constant buffer or a structured or raw buffer.
	/// </summary>
	public static int GetIndex(IBufferBindingParameter buffer)
	{
		return buffer.Has_Binding() ? GetSlot(buffer.Binding) : buffer.Index;
	}

	/// <summary>
	/// The register of a texture.
	/// </summary>
	public static int GetIndex(ITextureParameter texture)
	{
		return texture.Has_Binding() ? GetSlot(texture.Binding) : texture.Index;
	}

	/// <summary>
	/// The register of the sampler that belongs to a texture, or -1.
	/// </summary>
	public static int GetSamplerIndex(ITextureParameter texture)
	{
		return texture.Has_SamplerBinding() ? GetSlot(texture.SamplerBinding) : texture.SamplerIndex;
	}

	/// <summary>
	/// The register of an unordered access view.
	/// </summary>
	public static int GetIndex(IUAVParameter view)
	{
		return view.Has_Binding() ? GetSlot(view.Binding) : view.Index;
	}

	/// <summary>
	/// The register an unordered access view has in the shader's source.
	/// </summary>
	public static int GetOriginalIndex(IUAVParameter view)
	{
		return view.Has_OriginalBinding() ? GetSlot(view.OriginalBinding) : view.OriginalIndex;
	}

	/// <summary>
	/// The register of an inline sampler.
	/// </summary>
	public static int GetBindPoint(ISamplerParameter sampler)
	{
		return sampler.Has_Binding() ? GetSlot(sampler.Binding) : sampler.BindPoint;
	}

	/// <summary>
	/// The register of a compute shader's constant buffer, texture, buffer or view.
	/// </summary>
	public static int GetBindPoint(IComputeShaderResource resource)
	{
		return resource.Has_Binding() ? GetSlot(resource.Binding) : resource.BindPoint;
	}

	/// <summary>
	/// The register of the sampler that belongs to a compute shader's texture, or -1.
	/// </summary>
	public static int GetSamplerBindPoint(IComputeShaderResource resource)
	{
		if (resource.Has_SamplerBinding())
		{
			return GetSlot(resource.SamplerBinding);
		}
		return resource.Has_SamplerBindPoint() ? resource.SamplerBindPoint : -1;
	}

	/// <summary>
	/// The number that earlier versions stored for a binding, or -1 for no register.
	/// </summary>
	/// <remarks>
	/// The slot of a 6000.6 player still is that number, and the rest of the binding is 0. On Vulkan it packs the binding, the
	/// descriptor set and the stages. Unity 7 stores only the binding in the slot. The descriptor set is the lowest byte of the
	/// encoded data, next to the stages, the number of bindings and the kind of resource, which are not needed.
	/// </remarks>
	public static int GetIndex(uint encodedData, uint slot)
	{
		return slot == uint.MaxValue ? -1 : unchecked((int)(slot | (encodedData & 0xFF) << 16));
	}

	private static int GetSlot(IBinding binding)
	{
		return GetIndex(binding.EncodedData, binding.Slot);
	}
}
