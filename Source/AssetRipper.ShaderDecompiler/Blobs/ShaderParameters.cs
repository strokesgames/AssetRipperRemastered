namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// The resources a sub-program uses: constant buffers and their bindings, textures, samplers, buffers and UAVs.
/// </summary>
internal sealed class ShaderParameters
{
	/// <summary>
	/// The parameters outside any constant buffer (the first parameter group), used by platforms without constant buffers.
	/// </summary>
	public ConstantBuffer? LooseParameters { get; set; }

	/// <summary>
	/// The constant buffers, including <c>$Globals</c>.
	/// </summary>
	public List<ConstantBuffer> ConstantBuffers { get; } = [];

	/// <summary>
	/// The constant buffer register bindings (b#).
	/// </summary>
	public List<BufferBinding> ConstantBufferBindings { get; } = [];

	/// <summary>
	/// The textures.
	/// </summary>
	public List<TextureParameter> Textures { get; } = [];

	/// <summary>
	/// The structured and raw buffers.
	/// </summary>
	public List<BufferBinding> Buffers { get; } = [];

	/// <summary>
	/// The unordered access views.
	/// </summary>
	public List<UavParameter> Uavs { get; } = [];

	/// <summary>
	/// The inline sampler states.
	/// </summary>
	public List<SamplerParameter> Samplers { get; } = [];

	/// <summary>
	/// Finds the constant buffer bound to register <paramref name="register"/>.
	/// </summary>
	/// <returns>The buffer, or null when no binding or no buffer of that name exists.</returns>
	public ConstantBuffer? FindConstantBufferByRegister(int register)
	{
		foreach (BufferBinding binding in ConstantBufferBindings)
		{
			if (binding.Index == register)
			{
				return FindConstantBuffer(binding.Name);
			}
		}
		return null;
	}

	/// <summary>
	/// Finds a constant buffer by name.
	/// </summary>
	public ConstantBuffer? FindConstantBuffer(string name)
	{
		foreach (ConstantBuffer buffer in ConstantBuffers)
		{
			if (string.Equals(buffer.Name, name, StringComparison.Ordinal))
			{
				return buffer;
			}
		}
		return null;
	}
}
