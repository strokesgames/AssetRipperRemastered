using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class VulkanBindings
{
	/// <summary>
	/// Builds the mapping for a compute kernel from Unity's parameters of the kernel, whose binding numbers
	/// <see cref="NormalizeComputeBinding"/> has turned into the (set, binding) form of shader programs.
	/// </summary>
	/// <remarks>
	/// <para>
	/// HLSLcc numbers the descriptor bindings of a kernel from its DXBC registers: textures and buffers in t# order, then the
	/// views in u# order, and the constant buffers in b# order in a set of their own. So the t# registers are given in binding
	/// order across textures and buffers together, which Direct3D numbers in one space, the b# registers in binding order, and
	/// the inline samplers their s# registers in binding order. Textures get no sampler: kernels sample with inline samplers or
	/// the sampler states they declare themselves.
	/// </para>
	/// <para>
	/// Views take the u# register of <see cref="UavParameter.OriginalIndex"/> when it is a valid register no other view has;
	/// the others are numbered in binding order from u0, since compute programs have no render targets. <c>CGlobals</c>, the
	/// kernel's part of <c>$Globals</c>, becomes <c>$Globals</c>.
	/// </para>
	/// </remarks>
	public static VulkanBindings CreateForCompute(ShaderParameters source)
	{
		ShaderParameters result = new();
		VulkanBindings bindings = new(result);
		bindings.nextUav = 0;
		result.LooseParameters = source.LooseParameters;

		List<ConstantBuffer> globals = source.ConstantBuffers.Where(b => IsStageGlobals(b.Name)).ToList();
		if (globals.Count > 0)
		{
			bindings.MergeGlobals(source, globals);
		}
		List<(BufferBinding Binding, ConstantBuffer Buffer)> others = [];
		foreach (ConstantBuffer buffer in source.ConstantBuffers)
		{
			if (IsStageGlobals(buffer.Name))
			{
				continue;
			}
			BufferBinding? binding = source.ConstantBufferBindings.FirstOrDefault(b => string.Equals(b.Name, buffer.Name, StringComparison.Ordinal));
			if (binding is not null)
			{
				others.Add((binding, buffer));
			}
			else
			{
				result.ConstantBuffers.Add(buffer.Clone());
			}
		}
		foreach ((BufferBinding binding, ConstantBuffer buffer) in others.OrderBy(o => GetSet(o.Binding.Index)).ThenBy(o => GetBinding(o.Binding.Index)))
		{
			int register = bindings.nextBuffer++;
			string name = GetSourceName(buffer.Name);
			result.ConstantBuffers.Add(new ConstantBuffer(name, buffer.Size, buffer.IsPartial, [.. buffer.Parameters], [.. buffer.Structs]));
			result.ConstantBufferBindings.Add(new BufferBinding(name, register, binding.ArraySize));
			bindings.buffers[(GetSet(binding.Index), GetBinding(binding.Index))] = new BufferMapping(register, [], 0);
		}

		IEnumerable<int> shaderResources = source.Textures.Select(t => t.Index).Concat(source.Buffers.Select(b => b.Index));
		foreach ((uint set, uint binding) in shaderResources.Select(i => (GetSet(i), GetBinding(i))).Distinct().Order())
		{
			bindings.textures[(set, binding)] = bindings.nextTexture++;
		}
		foreach (TextureParameter texture in source.Textures)
		{
			result.Textures.Add(texture with { Index = bindings.textures[(GetSet(texture.Index), GetBinding(texture.Index))], SamplerIndex = -1 });
		}
		foreach (BufferBinding buffer in source.Buffers)
		{
			result.Buffers.Add(buffer with { Index = bindings.textures[(GetSet(buffer.Index), GetBinding(buffer.Index))] });
		}
		foreach (SamplerParameter sampler in source.Samplers.OrderBy(s => GetSet(s.BindPoint)).ThenBy(s => GetBinding(s.BindPoint)))
		{
			result.Samplers.Add(sampler with { BindPoint = bindings.GetSamplerRegister(GetSet(sampler.BindPoint), GetBinding(sampler.BindPoint)) });
		}

		List<UavParameter> views = source.Uavs.OrderBy(u => GetSet(u.Index)).ThenBy(u => GetBinding(u.Index)).ToList();
		HashSet<int> claimed = [];
		foreach (UavParameter view in views)
		{
			(uint Set, uint Binding) key = (GetSet(view.Index), GetBinding(view.Index));
			if (view.OriginalIndex is >= 0 and < UavRegisterCount && !bindings.uavs.ContainsKey(key) && claimed.Add(view.OriginalIndex))
			{
				bindings.uavs.Add(key, view.OriginalIndex);
			}
		}
		foreach (UavParameter view in views)
		{
			(uint Set, uint Binding) key = (GetSet(view.Index), GetBinding(view.Index));
			if (!bindings.uavs.TryGetValue(key, out int register))
			{
				while (claimed.Contains(bindings.nextUav))
				{
					bindings.nextUav++;
				}
				register = bindings.nextUav++;
				claimed.Add(register);
				bindings.uavs.Add(key, register);
			}
			result.Uavs.Add(view with { Index = register });
		}
		// Views Unity did not record are numbered after the recorded ones.
		bindings.nextUav = claimed.Count > 0 ? claimed.Max() + 1 : 0;
		return bindings;
	}

	/// <summary>
	/// Turns the binding number Unity records for a resource of a Vulkan compute kernel into the (set, binding) form of shader
	/// programs: the binding in bits 0 to 15 and the descriptor set in bits 16 to 22. Bit 23 marks textures and images and the
	/// high byte the kind of resource; neither is part of the descriptor.
	/// </summary>
	public static int NormalizeComputeBinding(int index)
	{
		uint value = unchecked((uint)index);
		return unchecked((int)(((value >> 16) & 0x7F) << 16 | (value & 0xFFFF)));
	}
}
