using AssetRipper.Assets.Generics;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderBuiltinSampler;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderCB;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderKernel;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderKernelParent;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderParam;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderResource;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderVariant;
using SerializedSamplerParameter = AssetRipper.SourceGenerated.Subclasses.SamplerParameter.SamplerParameter_6000_6_0_a3;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Reads the kernels of a compute shader asset and the binding metadata of their programs.
/// </summary>
/// <remarks>
/// <para>
/// A compute shader stores one variant per renderer. Since Unity 2020.1 each variant lists its kernels with their keyword
/// variants: a map from keyword set to program (and since 2022.1 a list of unique programs with a map from keyword set to
/// index). Earlier versions store one program per kernel and no keywords.
/// </para>
/// <para>
/// Each program records the constant buffers, textures, buffers, views and inline samplers it binds, by name and register.
/// The constant buffer layouts are stored once per variant, and a kernel refers to them by index, or by name before 2018.2.
/// They become the same <see cref="ShaderParameters"/> that shader programs use, so the HLSL writer names and declares
/// compute resources the same way.
/// </para>
/// </remarks>
internal static class ComputeShaderReader
{
	/// <summary>
	/// The renderers the shader has variants for, in storage order.
	/// </summary>
	public static List<int> GetRenderers(IComputeShader shader)
	{
		List<int> renderers = [];
		if (shader.Has_Variants())
		{
			foreach (IComputeShaderVariant variant in shader.Variants)
			{
				renderers.Add(variant.TargetRenderer);
			}
		}
		return renderers;
	}

	/// <summary>
	/// The variant of a renderer, or null.
	/// </summary>
	public static IComputeShaderVariant? GetVariant(IComputeShader shader, int renderer)
	{
		return shader.Has_Variants() ? shader.Variants.FirstOrDefault(v => v.TargetRenderer == renderer) : null;
	}

	/// <summary>
	/// Reads the kernels of one variant.
	/// </summary>
	public static List<ComputeKernelSource> ReadKernels(IComputeShaderVariant variant)
	{
		List<ComputeKernelSource> kernels = [];
		if (variant.Has_KernelParents())
		{
			for (int i = 0; i < variant.KernelParents.Count; i++)
			{
				kernels.Add(ReadKernelParent(variant, variant.KernelParents[i], i));
			}
		}
		else if (variant.Has_Kernels())
		{
			for (int i = 0; i < variant.Kernels.Count; i++)
			{
				IComputeShaderKernel kernel = variant.Kernels[i];
				ComputeKernelProgram program = CreateProgram(variant, kernel, [ShaderKeywordSet.Empty]);
				kernels.Add(new ComputeKernelSource(i, GetName(kernel), [program], new HashSet<string>(StringComparer.Ordinal), []));
			}
		}
		return kernels;
	}

	private static ComputeKernelSource ReadKernelParent(IComputeShaderVariant variant, IComputeShaderKernelParent parent, int index)
	{
		List<ComputeKernelProgram> programs = [];
		if (parent.Has_UniqueVariants() && parent.Has_VariantIndices())
		{
			Dictionary<long, List<ShaderKeywordSet>> setsByIndex = [];
			foreach (AssetPair<Utf8String, uint> pair in parent.VariantIndices)
			{
				long programIndex = pair.Value;
				if (!setsByIndex.TryGetValue(programIndex, out List<ShaderKeywordSet>? sets))
				{
					sets = [];
					setsByIndex.Add(programIndex, sets);
				}
				sets.Add(ParseKeywords(pair.Key.String));
			}
			for (int i = 0; i < parent.UniqueVariants.Count; i++)
			{
				List<ShaderKeywordSet> sets = setsByIndex.GetValueOrDefault(i) ?? [ShaderKeywordSet.Empty];
				programs.Add(CreateProgram(variant, parent.UniqueVariants[i], sets));
			}
		}
		else if (parent.Has_VariantMap())
		{
			// Before 2022.1 every keyword set has its own copy of the program; equal programs share one branch.
			List<(IComputeShaderKernel Kernel, List<ShaderKeywordSet> Sets)> unique = [];
			foreach (AccessPairBase<Utf8String, IComputeShaderKernel> pair in parent.VariantMap)
			{
				IComputeShaderKernel kernel = pair.Value;
				ShaderKeywordSet keywords = ParseKeywords(pair.Key.String);
				int existing = unique.FindIndex(u => u.Kernel.Code.AsSpan().SequenceEqual(kernel.Code));
				if (existing >= 0)
				{
					unique[existing].Sets.Add(keywords);
				}
				else
				{
					unique.Add((kernel, [keywords]));
				}
			}
			foreach ((IComputeShaderKernel kernel, List<ShaderKeywordSet> sets) in unique)
			{
				programs.Add(CreateProgram(variant, kernel, sets));
			}
		}

		HashSet<string> local = new(StringComparer.Ordinal);
		List<string> order = [];
		if (parent.Has_GlobalKeywords())
		{
			order.AddRange(parent.GlobalKeywords.Select(k => k.String));
		}
		if (parent.Has_LocalKeywords())
		{
			foreach (string keyword in parent.LocalKeywords.Select(k => k.String))
			{
				local.Add(keyword);
				order.Add(keyword);
			}
		}
		return new ComputeKernelSource(index, parent.Name_R.String, programs, local, order);
	}

	/// <summary>
	/// Parses a keyword set key: keyword names separated by spaces.
	/// </summary>
	public static ShaderKeywordSet ParseKeywords(string key)
	{
		return new ShaderKeywordSet(key.Split(' ', StringSplitOptions.RemoveEmptyEntries));
	}

	private static ComputeKernelProgram CreateProgram(IComputeShaderVariant variant, IComputeShaderKernel kernel, IReadOnlyList<ShaderKeywordSet> keywordSets)
	{
		int[] threadGroupSize = kernel.Has_ThreadGroupSize() ? kernel.ThreadGroupSize.Select(s => unchecked((int)s)).ToArray() : [];
		return new ComputeKernelProgram(kernel.Code, CreateParameters(variant, kernel), keywordSets, threadGroupSize);
	}

	/// <summary>
	/// Builds the parameters of one program from the kernel's bindings and the variant's constant buffer layouts.
	/// </summary>
	public static ShaderParameters CreateParameters(IComputeShaderVariant variant, IComputeShaderKernel kernel)
	{
		ShaderParameters parameters = new();
		for (int i = 0; i < kernel.Cbs.Count; i++)
		{
			IComputeShaderResource binding = kernel.Cbs[i];
			string name = GetName(binding);
			IComputeShaderCB? layout = null;
			if (kernel.Has_CbVariantIndices() && i < kernel.CbVariantIndices.Count && kernel.CbVariantIndices[i] < (uint)variant.ConstantBuffers.Count)
			{
				layout = variant.ConstantBuffers[unchecked((int)kernel.CbVariantIndices[i])];
			}
			layout ??= variant.ConstantBuffers.FirstOrDefault(c => string.Equals(GetName(c), name, StringComparison.Ordinal));
			parameters.ConstantBufferBindings.Add(new BufferBinding(name, SerializedBindings.GetBindPoint(binding), 0));
			if (layout is not null)
			{
				List<ConstantBufferParameter> members = [];
				foreach (IComputeShaderParam parameter in layout.Params)
				{
					members.Add(CreateParameter(parameter));
				}
				parameters.ConstantBuffers.Add(new ConstantBuffer(name, layout.ByteSize, false, members, []));
			}
		}
		foreach (IComputeShaderResource texture in kernel.Textures)
		{
			parameters.Textures.Add(new TextureParameter(GetName(texture), SerializedBindings.GetBindPoint(texture), SerializedBindings.GetSamplerBindPoint(texture), false, texture.Has_TexDimension() ? texture.TexDimension : 2));
		}
		foreach (IComputeShaderResource buffer in kernel.InBuffers)
		{
			parameters.Buffers.Add(new BufferBinding(GetName(buffer), SerializedBindings.GetBindPoint(buffer), 0));
		}
		foreach (IComputeShaderResource view in kernel.OutBuffers)
		{
			int register = SerializedBindings.GetBindPoint(view);
			parameters.Uavs.Add(new UavParameter(GetName(view), register, register));
		}
		foreach ((uint state, int bindPoint) in GetBuiltinSamplers(kernel))
		{
			parameters.Samplers.Add(new SamplerParameter(state, bindPoint));
		}
		return parameters;
	}

	private static IEnumerable<(uint State, int BindPoint)> GetBuiltinSamplers(IComputeShaderKernel kernel)
	{
		IEnumerable<IComputeShaderBuiltinSampler> samplers = kernel.Has_BuiltinSamplers_AssetList_ComputeShaderBuiltinSampler_2017()
			? kernel.BuiltinSamplers_AssetList_ComputeShaderBuiltinSampler_2017
			: kernel.Has_BuiltinSamplers_AssetList_ComputeShaderBuiltinSampler_4()
				? kernel.BuiltinSamplers_AssetList_ComputeShaderBuiltinSampler_4
				: [];
		foreach (IComputeShaderBuiltinSampler sampler in samplers)
		{
			uint state = sampler.Has_Sampler_UInt32() ? sampler.Sampler_UInt32 : unchecked((uint)sampler.Sampler_Int32);
			yield return (state, unchecked((int)sampler.BindPoint));
		}
		if (kernel.Has_BuiltinSamplers_AssetList_SamplerParameter_6000_6_0_a3())
		{
			foreach (SerializedSamplerParameter sampler in kernel.BuiltinSamplers_AssetList_SamplerParameter_6000_6_0_a3)
			{
				yield return (sampler.Sampler, SerializedBindings.GetBindPoint(sampler));
			}
		}
	}

	private static ConstantBufferParameter CreateParameter(IComputeShaderParam parameter)
	{
		int rows = parameter.Has_RowCount_UInt32() ? unchecked((int)parameter.RowCount_UInt32) : parameter.RowCount_Int32;
		int columns = parameter.Has_ColCount_UInt32() ? unchecked((int)parameter.ColCount_UInt32) : parameter.ColCount_Int32;
		int arraySize = parameter.Has_ArraySize_UInt32() ? unchecked((int)parameter.ArraySize_UInt32) : parameter.ArraySize_Int32;
		int offset = parameter.Has_Offset_UInt32() ? unchecked((int)parameter.Offset_UInt32) : parameter.Offset_Int32;
		bool isMatrix = rows > 1;
		return new ConstantBufferParameter(GetName(parameter), (ShaderParamType)parameter.Type, isMatrix ? rows : 1, columns, isMatrix, arraySize, offset);
	}

	/// <summary>
	/// The name of a kernel program, as stored before Unity 2020.1.
	/// </summary>
	public static string GetName(IComputeShaderKernel kernel)
	{
		if (kernel.Has_Name_R_Utf8String())
		{
			return kernel.Name_R_Utf8String.String;
		}
		return kernel.Has_Name_R_FastPropertyName() ? kernel.Name_R_FastPropertyName.Name.String : string.Empty;
	}

	private static string GetName(IComputeShaderResource resource)
	{
		if (resource.Has_Name_R_Utf8String())
		{
			return resource.Name_R_Utf8String.String;
		}
		return resource.Has_Name_R_FastPropertyName() ? resource.Name_R_FastPropertyName.Name.String : string.Empty;
	}

	private static string GetName(IComputeShaderCB buffer)
	{
		if (buffer.Has_Name_R_Utf8String())
		{
			return buffer.Name_R_Utf8String.String;
		}
		return buffer.Has_Name_R_FastPropertyName() ? buffer.Name_R_FastPropertyName.Name.String : string.Empty;
	}

	private static string GetName(IComputeShaderParam parameter)
	{
		if (parameter.Has_Name_R_Utf8String())
		{
			return parameter.Name_R_Utf8String.String;
		}
		return parameter.Has_Name_R_FastPropertyName() ? parameter.Name_R_FastPropertyName.Name.String : string.Empty;
	}
}
