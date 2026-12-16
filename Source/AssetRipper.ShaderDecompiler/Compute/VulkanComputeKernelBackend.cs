using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.ShaderDecompiler.Vulkan;
using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts Vulkan kernels: the SPIR-V of each kernel is converted to USIL by <see cref="SpirvToUsil"/>, the converter of
/// Vulkan shader programs, and written like a DXBC kernel.
/// </summary>
/// <remarks>
/// <para>
/// Unity stores a Vulkan kernel as one SPIR-V module, plain or compressed with SMOL-V, without the stage table of shader
/// programs. Its binding metadata records each resource's descriptor binding (see
/// <see cref="VulkanBindings.NormalizeComputeBinding"/>), which <see cref="VulkanBindings.CreateForCompute"/> turns into the
/// Direct3D registers the kernel was compiled with.
/// </para>
/// <para>
/// HLSLcc renames the views it binds with the DXBC register in the name, such as <c>_Result_origX1X</c> for u1, so a view
/// keeps that register. The hidden counter of a structured buffer is a separate storage buffer on Vulkan, which Unity lists
/// as a view of its own; it is no view in Direct3D, so it is left out.
/// </para>
/// </remarks>
internal sealed partial class VulkanComputeKernelBackend : IComputeKernelBackend
{
	/// <inheritdoc/>
	public bool Supports(int renderer)
	{
		return renderer == ComputeRenderer.Vulkan;
	}

	/// <inheritdoc/>
	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program)
	{
		return Convert(kernel, program, new HashSet<string>(StringComparer.Ordinal));
	}

	/// <inheritdoc/>
	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program, IReadOnlySet<string> plainCounterViews)
	{
		SpirvModule module = SpirvModule.Parse(ReadSpirv(program.Code));
		SpirvEntryPoint entryPoint = module.EntryPoints.FirstOrDefault(e => e.Model == SpirvExecutionModel.GLCompute)
			?? throw new SpirvException("The kernel has no compute entry point.");
		VulkanBindings bindings = VulkanBindings.CreateForCompute(CreateSourceParameters(program.Parameters, module));
		SpirvToUsil converter = new(module, entryPoint, bindings, VulkanInterface.Create([], null, null));
		converter.Convert();
		UsilConditionalJumpFixer.Apply(converter.Program);
		UsilRawLoadMerger.Apply(converter.Program);
		UsilDeadIntegerArithmeticRemover.Apply(converter.Program);
		UsilCounterBufferResolver.Resolve(converter.Program, bindings.Parameters.Uavs.Where(u => plainCounterViews.Contains(u.Name)).Select(u => u.Index).ToHashSet());
		UsilOptimizerApplier.Apply(converter.Program, bindings.Parameters);
		string profile = converter.Program.RequiredFeatures.Count > 0 ? "cs_6_0" : "cs_5_0";
		return new UsilComputeKernel(converter.Program, bindings.Parameters, profile, null, [.. converter.Notes.Distinct(StringComparer.Ordinal)], true);
	}

	/// <summary>
	/// The SPIR-V words of a kernel, decoding SMOL-V when needed.
	/// </summary>
	/// <exception cref="SpirvException">The code is neither SPIR-V nor SMOL-V.</exception>
	public static uint[] ReadSpirv(byte[] code)
	{
		if (SmolvDecoder.IsSmolv(code))
		{
			return SmolvDecoder.Decode(code);
		}
		if (code.Length < 20 || (code.Length & 3) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(code) != SmolvDecoder.SpirvMagic)
		{
			throw new SpirvException("The kernel's code is neither SPIR-V nor SMOL-V.");
		}
		uint[] words = new uint[code.Length / 4];
		for (int i = 0; i < words.Length; i++)
		{
			words[i] = BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(i * 4));
		}
		return words;
	}

	/// <summary>
	/// Unity's parameters of a kernel with the binding numbers of shader programs, the u# registers HLSLcc's view names record,
	/// and without the counter buffers.
	/// </summary>
	public static ShaderParameters CreateSourceParameters(ShaderParameters parameters, SpirvModule module)
	{
		Dictionary<int, int> viewRegisters = FindViewRegisters(module);
		HashSet<int> counters = FindCounterBindings(module);
		ShaderParameters result = new();
		result.LooseParameters = parameters.LooseParameters;
		result.ConstantBuffers.AddRange(parameters.ConstantBuffers);
		foreach (BufferBinding binding in parameters.ConstantBufferBindings)
		{
			result.ConstantBufferBindings.Add(binding with { Index = VulkanBindings.NormalizeComputeBinding(binding.Index) });
		}
		foreach (TextureParameter texture in parameters.Textures)
		{
			result.Textures.Add(texture with { Index = VulkanBindings.NormalizeComputeBinding(texture.Index), SamplerIndex = -1 });
		}
		foreach (BufferBinding buffer in parameters.Buffers)
		{
			result.Buffers.Add(buffer with { Index = VulkanBindings.NormalizeComputeBinding(buffer.Index) });
		}
		foreach (UavParameter view in parameters.Uavs)
		{
			int index = VulkanBindings.NormalizeComputeBinding(view.Index);
			if (counters.Contains(index) || IsCounterName(view.Name))
			{
				continue;
			}
			result.Uavs.Add(new UavParameter(view.Name, index, viewRegisters.GetValueOrDefault(index, -1)));
		}
		foreach (SamplerParameter sampler in parameters.Samplers)
		{
			result.Samplers.Add(sampler with { BindPoint = VulkanBindings.NormalizeComputeBinding(sampler.BindPoint) });
		}
		return result;
	}

	/// <summary>
	/// The u# register HLSLcc's name records for the view at each binding, keyed like the normalized binding numbers.
	/// </summary>
	private static Dictionary<int, int> FindViewRegisters(SpirvModule module)
	{
		Dictionary<int, int> registers = [];
		foreach (SpirvInstruction definition in module.GlobalVariables)
		{
			uint id = definition[1];
			if (module.GetDecorationValue(id, SpirvDecoration.Binding) is not { } binding)
			{
				continue;
			}
			uint set = module.GetDecorationValue(id, SpirvDecoration.DescriptorSet) ?? 0;
			string name = module.GetName(id) is { Length: > 0 } variableName ? variableName : module.GetName(module.GetType(definition[0]).ElementType) ?? string.Empty;
			Match match = OriginalRegister().Match(name);
			if (match.Success && !name.EndsWith("_counterBuf", StringComparison.Ordinal)
				&& int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int register))
			{
				registers[unchecked((int)((set & 0x7F) << 16 | (binding & 0xFFFF)))] = register;
			}
		}
		return registers;
	}

	/// <summary>
	/// The normalized binding numbers of the counter buffers of structured buffers.
	/// </summary>
	private static HashSet<int> FindCounterBindings(SpirvModule module)
	{
		HashSet<int> bindings = [];
		foreach (SpirvInstruction definition in module.GlobalVariables)
		{
			uint id = definition[1];
			string variableName = module.GetName(id) ?? string.Empty;
			string typeName = module.GetName(module.GetType(definition[0]).ElementType) ?? string.Empty;
			if ((IsCounterName(variableName) || IsCounterName(typeName)) && module.GetDecorationValue(id, SpirvDecoration.Binding) is { } binding)
			{
				uint set = module.GetDecorationValue(id, SpirvDecoration.DescriptorSet) ?? 0;
				bindings.Add(unchecked((int)((set & 0x7F) << 16 | (binding & 0xFFFF))));
			}
		}
		return bindings;
	}

	/// <summary>
	/// Whether a name is HLSLcc's or DXC's name of a counter buffer.
	/// </summary>
	private static bool IsCounterName(string name)
	{
		return name.EndsWith("_counterBuf", StringComparison.Ordinal) || name.StartsWith("counter.var.", StringComparison.Ordinal);
	}

	[GeneratedRegex(@"_origX(\d+)X", RegexOptions.CultureInvariant)]
	private static partial Regex OriginalRegister();
}
