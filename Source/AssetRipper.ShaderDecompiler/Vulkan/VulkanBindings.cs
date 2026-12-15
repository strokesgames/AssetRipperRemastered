using AssetRipper.ShaderDecompiler.Blobs;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Maps the descriptor bindings of a Unity Vulkan program to the registers of the HLSL output, and rewrites Unity's
/// parameters to match.
/// </summary>
/// <remarks>
/// <para>
/// Unity records a Vulkan binding as one number: bits 0 to 15 the binding, bits 16 to 23 the descriptor set and the high byte
/// the stages that use it. Constant buffers, textures and samplers are renumbered from zero in (set, binding) order, each in
/// its own register space, because the HLSL writer orders and binds declarations by register. A combined image sampler gets a
/// texture register and a sampler register. Unordered access views (storage images and writable storage buffers) keep the u#
/// register Unity recorded for them from the source, which is the slot scripts bind them to; when it has none for one of them,
/// they get u# registers in binding order after the render targets, since a pixel shader shares those slots with them.
/// Unity records no sampler for a combined image sampler (SamplerIndex -1); the rewritten parameters give it one, so that it is
/// named after its texture.
/// </para>
/// <para>
/// Unity splits <c>$Globals</c> per stage on Vulkan (<c>VGlobals</c> for the vertex stage, <c>PGlobals</c> for the fragment
/// stage, each with a hash suffix). They are merged back into one <c>$Globals</c> buffer: the first keeps its offsets, members
/// of the others are placed after it, and a member that already exists keeps its first offset. Reads are redirected with
/// <see cref="TryGetConstantBuffer"/>.
/// </para>
/// </remarks>
internal sealed partial class VulkanBindings
{
	/// <summary>
	/// The name of the merged global buffer, as the HLSL writer expects it.
	/// </summary>
	public const string GlobalsName = "$Globals";

	/// <summary>
	/// The constant buffer Unity's shader library declares the multiview view index in.
	/// </summary>
	public const string MultiviewBufferName = "OVR_multiview";

	private readonly Dictionary<(uint Set, uint Binding), BufferMapping> buffers = [];
	private readonly Dictionary<(uint Set, uint Binding), int> textures = [];
	private readonly Dictionary<(uint Set, uint Binding), int> samplers = [];
	private int nextBuffer;
	private int nextTexture;
	private int nextSampler;
	private int nextUav = FirstUavRegister;
	private readonly Dictionary<(uint Set, uint Binding), int> uavs = [];

	/// <summary>
	/// The first u# register: a pixel shader shares the u# registers with its render targets, so u0 is never free.
	/// </summary>
	private const int FirstUavRegister = 1;

	/// <summary>
	/// The number of u# registers Direct3D 11.1 has.
	/// </summary>
	private const int UavRegisterCount = 64;

	private VulkanBindings(ShaderParameters parameters)
	{
		Parameters = parameters;
	}

	/// <summary>
	/// The parameters with HLSL registers and the merged <c>$Globals</c>, for naming and declaring.
	/// </summary>
	public ShaderParameters Parameters { get; }

	/// <summary>
	/// One constant buffer binding.
	/// </summary>
	/// <param name="Register">The b# register.</param>
	/// <param name="Ranges">The member ranges moved by merging, as (old offset, size, new offset); empty when nothing moved.</param>
	/// <param name="Shift">The shift of bytes outside every member range.</param>
	private sealed record class BufferMapping(int Register, List<(int Old, int Size, int New)> Ranges, int Shift);

	/// <summary>
	/// Decodes the descriptor set of a Unity Vulkan binding number.
	/// </summary>
	public static uint GetSet(int index)
	{
		return unchecked((uint)index >> 16) & 0xFF;
	}

	/// <summary>
	/// Decodes the binding of a Unity Vulkan binding number.
	/// </summary>
	public static uint GetBinding(int index)
	{
		return unchecked((uint)index) & 0xFFFF;
	}

	/// <summary>
	/// Whether a buffer name is one of Unity's per-stage global buffers.
	/// </summary>
	public static bool IsStageGlobals(string name)
	{
		return string.Equals(name, GlobalsName, StringComparison.Ordinal) || StageGlobalsRegex().IsMatch(name);
	}

	/// <summary>
	/// Builds the mapping from Unity's parameters of a Vulkan sub-program.
	/// </summary>
	/// <param name="source">Unity's parameters.</param>
	/// <param name="renderTargets">The number of render targets the fragment stage writes. Its u# registers start after them,
	/// since a pixel shader's unordered access views share their slots with the render targets.</param>
	public static VulkanBindings Create(ShaderParameters source, int renderTargets = FirstUavRegister)
	{
		ShaderParameters result = new();
		VulkanBindings bindings = new(result);
		bindings.nextUav = Math.Max(FirstUavRegister, renderTargets);
		result.LooseParameters = source.LooseParameters;

		// Globals first, in vertex, fragment, other order, so the vertex stage keeps its offsets.
		List<ConstantBuffer> globals = source.ConstantBuffers.Where(b => IsStageGlobals(b.Name)).OrderBy(b => GetStageOrder(b.Name)).ThenBy(b => b.Name, StringComparer.Ordinal).ToList();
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

		// Textures in binding order. Samplers are numbered separately, also in binding order: a combined image sampler at its
		// texture's binding (SamplerIndex -1), a separate sampler at its own.
		foreach (TextureParameter texture in source.Textures.OrderBy(t => GetSet(t.Index)).ThenBy(t => GetBinding(t.Index)))
		{
			int register = bindings.nextTexture++;
			bindings.textures[(GetSet(texture.Index), GetBinding(texture.Index))] = register;
		}
		SortedSet<(uint Set, uint Binding)> samplerBindings = [];
		foreach (TextureParameter texture in source.Textures)
		{
			int samplerIndex = texture.SamplerIndex >= 0 ? texture.SamplerIndex : texture.Index;
			samplerBindings.Add((GetSet(samplerIndex), GetBinding(samplerIndex)));
		}
		foreach (SamplerParameter sampler in source.Samplers)
		{
			samplerBindings.Add((GetSet(sampler.BindPoint), GetBinding(sampler.BindPoint)));
		}
		foreach ((uint set, uint binding) in samplerBindings)
		{
			bindings.GetSamplerRegister(set, binding);
		}
		foreach (TextureParameter texture in source.Textures)
		{
			int register = bindings.textures[(GetSet(texture.Index), GetBinding(texture.Index))];
			int samplerIndex = texture.SamplerIndex >= 0 ? texture.SamplerIndex : texture.Index;
			int sampler = bindings.GetSamplerRegister(GetSet(samplerIndex), GetBinding(samplerIndex));
			result.Textures.Add(texture with { Index = register, SamplerIndex = sampler });
		}
		foreach (SamplerParameter sampler in source.Samplers)
		{
			int register = bindings.GetSamplerRegister(GetSet(sampler.BindPoint), GetBinding(sampler.BindPoint));
			result.Samplers.Add(sampler with { BindPoint = register });
		}
		List<UavParameter> views = source.Uavs.OrderBy(u => GetSet(u.Index)).ThenBy(u => GetBinding(u.Index)).ToList();
		if (HasSourceRegisters(views, bindings.nextUav))
		{
			foreach (UavParameter view in views)
			{
				bindings.uavs.TryAdd((GetSet(view.Index), GetBinding(view.Index)), view.OriginalIndex);
			}
			// Views Unity did not record are numbered after the recorded ones.
			bindings.nextUav = Math.Max(bindings.nextUav, views.Max(v => v.OriginalIndex) + 1);
		}
		foreach (UavParameter uav in views)
		{
			result.Uavs.Add(uav with { Index = bindings.GetUavRegister(GetSet(uav.Index), GetBinding(uav.Index)) });
		}
		foreach (BufferBinding buffer in source.Buffers.OrderBy(b => GetSet(b.Index)).ThenBy(b => GetBinding(b.Index)))
		{
			int register = bindings.nextTexture++;
			bindings.textures[(GetSet(buffer.Index), GetBinding(buffer.Index))] = register;
			result.Buffers.Add(buffer with { Index = register });
		}
		return bindings;
	}

	/// <summary>
	/// Whether Unity recorded a usable source register for every view: one per binding, each binding its own, none below
	/// <paramref name="first"/>, the first register the render targets leave free.
	/// </summary>
	/// <remarks>
	/// Unity keeps the u# register a view had in the source as its original index; Graphics.SetRandomWriteTarget binds by it.
	/// </remarks>
	private static bool HasSourceRegisters(List<UavParameter> views, int first)
	{
		if (views.Count == 0)
		{
			return false;
		}
		Dictionary<(uint Set, uint Binding), int> registers = [];
		HashSet<int> used = [];
		foreach (UavParameter view in views)
		{
			if (view.OriginalIndex < first || view.OriginalIndex >= UavRegisterCount)
			{
				return false;
			}
			(uint Set, uint Binding) key = (GetSet(view.Index), GetBinding(view.Index));
			if (registers.TryGetValue(key, out int register))
			{
				if (register != view.OriginalIndex)
				{
					return false;
				}
			}
			else if (!used.Add(view.OriginalIndex))
			{
				return false;
			}
			else
			{
				registers.Add(key, view.OriginalIndex);
			}
		}
		return true;
	}

	/// <summary>
	/// The register and the moved offset of a byte in the constant buffer at (<paramref name="set"/>, <paramref name="binding"/>).
	/// </summary>
	/// <param name="set">The descriptor set.</param>
	/// <param name="binding">The binding.</param>
	/// <param name="offset">The byte offset in the SPIR-V block.</param>
	/// <param name="register">The b# register.</param>
	/// <param name="newOffset">The byte offset in the HLSL buffer.</param>
	/// <returns>False when Unity recorded no buffer at that binding.</returns>
	public bool TryGetConstantBuffer(uint set, uint binding, int offset, out int register, out int newOffset)
	{
		if (!buffers.TryGetValue((set, binding), out BufferMapping? mapping))
		{
			register = -1;
			newOffset = offset;
			return false;
		}
		register = mapping.Register;
		newOffset = offset + mapping.Shift;
		foreach ((int old, int size, int moved) in mapping.Ranges)
		{
			if (offset >= old && offset < old + size)
			{
				newOffset = moved + (offset - old);
				break;
			}
		}
		return true;
	}

	/// <summary>
	/// Adds a constant buffer the program reads that Unity's parameters do not list, or finds the one with its name.
	/// </summary>
	/// <returns>Its b# register.</returns>
	public int AddConstantBuffer(ConstantBuffer buffer)
	{
		if (Parameters.ConstantBufferBindings.FirstOrDefault(b => string.Equals(b.Name, buffer.Name, StringComparison.Ordinal)) is { } existing)
		{
			return existing.Index;
		}
		int register = nextBuffer++;
		Parameters.ConstantBuffers.Add(buffer);
		Parameters.ConstantBufferBindings.Add(new BufferBinding(buffer.Name, register, 0));
		return register;
	}

	/// <summary>
	/// The register of a constant buffer Unity has no record of, allocated on first use.
	/// </summary>
	public int GetUnnamedBufferRegister(uint set, uint binding)
	{
		if (!buffers.TryGetValue((set, binding), out BufferMapping? mapping))
		{
			mapping = new BufferMapping(nextBuffer++, [], 0);
			buffers.Add((set, binding), mapping);
		}
		return mapping.Register;
	}

	/// <summary>
	/// The t# register of the texture or buffer at a binding, allocated on first use when Unity has no record of it.
	/// </summary>
	public int GetTextureRegister(uint set, uint binding)
	{
		if (!textures.TryGetValue((set, binding), out int register))
		{
			register = nextTexture++;
			textures.Add((set, binding), register);
		}
		return register;
	}

	/// <summary>
	/// The u# register of the storage image at a binding, allocated on first use.
	/// </summary>
	public int GetUavRegister(uint set, uint binding)
	{
		if (!uavs.TryGetValue((set, binding), out int register))
		{
			register = nextUav++;
			uavs.Add((set, binding), register);
		}
		return register;
	}

	/// <summary>
	/// The s# register of the sampler at a binding, allocated on first use.
	/// </summary>
	public int GetSamplerRegister(uint set, uint binding)
	{
		if (!samplers.TryGetValue((set, binding), out int register))
		{
			register = nextSampler++;
			samplers.Add((set, binding), register);
		}
		return register;
	}

	/// <summary>
	/// The s# register of a combined image sampler, numbered with the samplers by the binding it shares with its texture.
	/// </summary>
	public int GetCombinedSamplerRegister(uint set, uint binding)
	{
		return GetSamplerRegister(set, binding);
	}

	/// <summary>
	/// The name of a constant buffer without the hash Unity appends to some buffer names on Vulkan, such as
	/// <c>UnityStereoGlobals3395759431</c>.
	/// </summary>
	public static string GetSourceName(string name)
	{
		int end = name.Length;
		while (end > 0 && char.IsAsciiDigit(name[end - 1]))
		{
			end--;
		}
		return name.Length - end >= 8 && end > 0 ? name[..end] : name;
	}

	private void MergeGlobals(ShaderParameters source, List<ConstantBuffer> globals)
	{
		List<ConstantBufferParameter> merged = [];
		Dictionary<string, ConstantBufferParameter> byName = new(StringComparer.Ordinal);
		List<StructParameter> structs = [];
		int end = 0;
		int register = nextBuffer++;
		foreach (ConstantBuffer buffer in globals)
		{
			int baseOffset = (end + 15) & ~15;
			List<(int Old, int Size, int New)> ranges = [];
			foreach (ConstantBufferParameter parameter in buffer.Parameters.OrderBy(p => p.Index))
			{
				int size = GetSize(parameter);
				if (byName.TryGetValue(parameter.Name, out ConstantBufferParameter? existing))
				{
					ranges.Add((parameter.Index, size, existing.Index));
					continue;
				}
				int index = parameter.Index + baseOffset;
				ConstantBufferParameter moved = new(parameter.Name, parameter.Type, parameter.Rows, parameter.Columns, parameter.IsMatrix, parameter.ArraySize, index);
				merged.Add(moved);
				byName.Add(parameter.Name, moved);
				ranges.Add((parameter.Index, size, index));
			}
			structs.AddRange(buffer.Structs);
			end = Math.Max(end, baseOffset + buffer.Size);
			BufferBinding? binding = source.ConstantBufferBindings.FirstOrDefault(b => string.Equals(b.Name, buffer.Name, StringComparison.Ordinal));
			if (binding is not null)
			{
				buffers[(GetSet(binding.Index), GetBinding(binding.Index))] = new BufferMapping(register, ranges, baseOffset);
			}
		}
		ConstantBuffer result = new(GlobalsName, (end + 15) & ~15, false, merged, structs);
		Parameters.ConstantBuffers.Add(result);
		Parameters.ConstantBufferBindings.Add(new BufferBinding(GlobalsName, register, 0));
	}

	/// <summary>
	/// The number of bytes a parameter occupies, with every array element and matrix column starting a new 16-byte row.
	/// </summary>
	public static int GetSize(ConstantBufferParameter parameter)
	{
		int elements = Math.Max(parameter.ArraySize, 1);
		if (parameter.IsMatrix)
		{
			return elements * Math.Max(parameter.Rows, parameter.Columns) * 16;
		}
		int elementSize = Math.Max(parameter.Rows, 1) * Math.Max(parameter.Columns, 1) * 4;
		return (elements - 1) * 16 + elementSize;
	}

	private static int GetStageOrder(string name)
	{
		return name.Length > 0 ? name[0] switch
		{
			'V' => 0,
			'P' => 1,
			_ => 2,
		} : 2;
	}

	[GeneratedRegex("^[A-Z]Globals[0-9]*$", RegexOptions.CultureInvariant)]
	private static partial Regex StageGlobalsRegex();
}
