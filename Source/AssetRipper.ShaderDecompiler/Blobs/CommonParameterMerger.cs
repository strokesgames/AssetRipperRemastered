using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.BufferBindingParameter;
using AssetRipper.SourceGenerated.Subclasses.ConstantBuffer;
using AssetRipper.SourceGenerated.Subclasses.MatrixParameter;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgramParameters;
using AssetRipper.SourceGenerated.Subclasses.TextureParameter;
using AssetRipper.SourceGenerated.Subclasses.UAVParameter;
using AssetRipper.SourceGenerated.Subclasses.VectorParameter;
using ISamplerParameter = AssetRipper.SourceGenerated.Subclasses.SamplerParameter.ISamplerParameter;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// Combines a sub-program's parameters with the program's common parameters (m_CommonParameters, Unity 2021.2 and later).
/// </summary>
/// <remarks>
/// Unity moves parameters shared by every variant of a program into the serialized common parameters.
/// A common constant buffer marked partial adds members to the sub-program's buffer of the same name;
/// any other common buffer is a whole buffer the sub-program does not list itself.
/// The result is a new object, so cached sub-program parameters are never changed.
/// </remarks>
internal static class CommonParameterMerger
{
	/// <summary>
	/// Returns the merged parameters.
	/// </summary>
	/// <param name="parameters">The sub-program's own parameters.</param>
	/// <param name="common">The program's common parameters, or null.</param>
	/// <param name="nameTable">The pass's index-to-name table.</param>
	public static ShaderParameters Merge(ShaderParameters parameters, ISerializedProgramParameters? common, IReadOnlyDictionary<int, string> nameTable)
	{
		ShaderParameters result = new();
		result.LooseParameters = parameters.LooseParameters;
		foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
		{
			result.ConstantBuffers.Add(buffer.Clone());
		}
		result.ConstantBufferBindings.AddRange(parameters.ConstantBufferBindings);
		result.Textures.AddRange(parameters.Textures);
		result.Buffers.AddRange(parameters.Buffers);
		result.Uavs.AddRange(parameters.Uavs);
		result.Samplers.AddRange(parameters.Samplers);

		if (common is null)
		{
			return result;
		}
		if (common.Has_SpecializationConstantParams() && common.SpecializationConstantParams.Count > 0)
		{
			throw ShaderBindingParameterReader.CreateSpecializationConstantException(common.SpecializationConstantParams.Count);
		}

		foreach (IConstantBuffer commonBuffer in common.ConstantBuffers)
		{
			ConstantBuffer converted = Convert(commonBuffer, nameTable);
			ConstantBuffer? existing = result.FindConstantBuffer(converted.Name);
			if (existing is null)
			{
				result.ConstantBuffers.Add(converted);
			}
			else
			{
				foreach (ConstantBufferParameter parameter in converted.Parameters)
				{
					if (!existing.Parameters.Any(p => string.Equals(p.Name, parameter.Name, StringComparison.Ordinal)))
					{
						existing.Parameters.Add(parameter);
					}
				}
			}
		}

		foreach (IBufferBindingParameter binding in common.ConstantBufferBindings)
		{
			string name = Resolve(nameTable, binding.NameIndex);
			if (!result.ConstantBufferBindings.Any(b => string.Equals(b.Name, name, StringComparison.Ordinal)))
			{
				result.ConstantBufferBindings.Add(new BufferBinding(name, SerializedBindings.GetIndex(binding), binding.ArraySize));
			}
		}

		foreach (ITextureParameter texture in common.TextureParams)
		{
			string name = Resolve(nameTable, texture.NameIndex);
			if (!result.Textures.Any(t => string.Equals(t.Name, name, StringComparison.Ordinal)))
			{
				result.Textures.Add(new TextureParameter(name, SerializedBindings.GetIndex(texture), SerializedBindings.GetSamplerIndex(texture), texture.MultiSampled, texture.Dim));
			}
		}

		MergeBuffersAndViews(result, common, nameTable);
		return result;
	}

	/// <summary>
	/// Adds the structured and raw buffers, unordered access views and inline samplers that every variant shares, which
	/// Unity also moves into the common parameters. Without them, those resources would get placeholder names that Unity cannot bind.
	/// </summary>
	private static void MergeBuffersAndViews(ShaderParameters result, ISerializedProgramParameters common, IReadOnlyDictionary<int, string> nameTable)
	{
		foreach (IBufferBindingParameter buffer in common.BufferParams)
		{
			string name = Resolve(nameTable, buffer.NameIndex);
			if (!result.Buffers.Any(b => string.Equals(b.Name, name, StringComparison.Ordinal)))
			{
				result.Buffers.Add(new BufferBinding(name, SerializedBindings.GetIndex(buffer), buffer.ArraySize));
			}
		}
		foreach (IUAVParameter view in common.UAVParams)
		{
			string name = Resolve(nameTable, view.NameIndex);
			if (!result.Uavs.Any(u => string.Equals(u.Name, name, StringComparison.Ordinal)))
			{
				result.Uavs.Add(new UavParameter(name, SerializedBindings.GetIndex(view), SerializedBindings.GetOriginalIndex(view)));
			}
		}
		foreach (ISamplerParameter sampler in common.Samplers)
		{
			int bindPoint = SerializedBindings.GetBindPoint(sampler);
			if (!result.Samplers.Any(s => s.BindPoint == bindPoint))
			{
				result.Samplers.Add(new SamplerParameter(sampler.Sampler, bindPoint));
			}
		}
	}

	private static ConstantBuffer Convert(IConstantBuffer buffer, IReadOnlyDictionary<int, string> nameTable)
	{
		List<ConstantBufferParameter> parameters = [];
		foreach (IMatrixParameter matrix in buffer.MatrixParams)
		{
			int rows = matrix.RowCount;
			parameters.Add(new ConstantBufferParameter(Resolve(nameTable, matrix.NameIndex), (ShaderParamType)matrix.Type, rows, rows, true, matrix.ArraySize, matrix.OffsetInConstantBuffer));
		}
		foreach (IVectorParameter vector in buffer.VectorParams)
		{
			parameters.Add(new ConstantBufferParameter(Resolve(nameTable, vector.NameIndex), (ShaderParamType)vector.Type, 1, vector.Dim, false, vector.ArraySize, vector.OffsetInConstantBuffer));
		}
		parameters.Sort((a, b) => a.Index.CompareTo(b.Index));
		bool isPartial = buffer.Has_IsPartialCB() && buffer.IsPartialCB;
		return new ConstantBuffer(Resolve(nameTable, buffer.NameIndex), buffer.Size, isPartial, parameters, []);
	}

	private static string Resolve(IReadOnlyDictionary<int, string> nameTable, int index)
	{
		return nameTable.TryGetValue(index, out string? name) ? name : $"unknown_{index}";
	}
}
