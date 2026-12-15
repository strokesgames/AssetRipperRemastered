using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Names the resource, sampler and unordered access view registers of a program from Unity's parameter metadata.
/// </summary>
/// <remarks>
/// Unity binds resources by name, so the names must be the original ones: textures and buffers by their parameter name,
/// samplers as <c>sampler</c> followed by the name of the texture that owns them, or by their inline sampler state.
/// A texture, buffer or unordered access view Unity has no name for gets a placeholder name so that the output still
/// compiles. A sampler cannot, because Unity rejects sampler names it does not recognize, see <see cref="GetSamplerNames"/>.
/// </remarks>
internal static class ShaderResourceNames
{
	/// <summary>
	/// The sampler name used for a register that samples no named texture: a bilinear clamp inline sampler.
	/// </summary>
	/// <remarks>
	/// Unity rejects a sampler that is neither named after a declared texture nor an inline sampler state, so a placeholder
	/// such as <c>sampler_Register0</c> fails the import. The registers Unity has no name for are the samplers of global
	/// textures, which are mostly screen-sized render textures such as the camera depth or color texture. Clamping keeps
	/// screen-space reads from wrapping around at the edges, and render textures filter bilinearly by default.
	/// </remarks>
	public const string FallbackSamplerName = "sampler_linear_clamp";

	/// <summary>
	/// The comparison variant of <see cref="FallbackSamplerName"/>, for registers declared as comparison samplers.
	/// </summary>
	public const string FallbackComparisonSamplerName = "sampler_linear_clamp_compare";

	/// <summary>
	/// The name of the texture or buffer bound to t<paramref name="register"/>.
	/// </summary>
	public static string GetResourceName(ShaderParameters parameters, int register)
	{
		if (TryGetTextureName(parameters, register, out string? textureName))
		{
			return textureName;
		}
		foreach (BufferBinding buffer in parameters.Buffers)
		{
			if (buffer.Index == register)
			{
				return buffer.Name;
			}
		}
		return string.Create(CultureInfo.InvariantCulture, $"_Resource{register}");
	}

	/// <summary>
	/// The names of the sampler registers <paramref name="program"/> declares or uses, by register.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A register Unity recorded is named from the metadata: <c>sampler</c> followed by the texture that owns it, or its
	/// inline sampler state. Unity records neither for the sampler of a global texture, such as
	/// <c>sampler_CameraDepthTexture</c>, because only material properties get a sampler index. Such a register is named
	/// after the first texture, in instruction order, that it samples, since Unity accepts <c>sampler</c> followed by the
	/// name of any texture the program declares. A register that samples no named texture gets
	/// <see cref="FallbackSamplerName"/>.
	/// </para>
	/// <para>
	/// Every register gets its own name, so that no name is declared for two registers and the program keeps its number of
	/// samplers. The HLSL writer and the declaration builder both name samplers through this method, so uses and declarations
	/// agree.
	/// </para>
	/// </remarks>
	public static Dictionary<int, string> GetSamplerNames(UShaderProgram program, ShaderParameters parameters)
	{
		SortedSet<int> registers = [.. program.Samplers.Keys];
		Dictionary<int, List<string>> sampledTextures = [];
		foreach (UsilInstruction instruction in program.Instructions)
		{
			AddSampledTextures(instruction, parameters, registers, sampledTextures);
		}

		Dictionary<int, string> names = [];
		HashSet<string> usedNames = new(StringComparer.Ordinal);
		foreach (int register in registers)
		{
			if (TryGetSamplerName(parameters, register, out string? name))
			{
				names.Add(register, name);
				usedNames.Add(name);
			}
		}
		foreach (int register in registers)
		{
			if (names.ContainsKey(register))
			{
				continue;
			}
			string? name = null;
			if (sampledTextures.TryGetValue(register, out List<string>? textures))
			{
				name = textures.Select(t => $"sampler{t}").FirstOrDefault(n => !usedNames.Contains(n));
			}
			name ??= GetFallbackSamplerName(program.Samplers.GetValueOrDefault(register), register, usedNames);
			names.Add(register, name);
			usedNames.Add(name);
		}
		return names;
	}

	/// <summary>
	/// The name of the unordered access view bound to u<paramref name="register"/>.
	/// </summary>
	public static string GetUavName(ShaderParameters parameters, int register)
	{
		foreach (UavParameter uav in parameters.Uavs)
		{
			if (uav.Index == register)
			{
				return uav.Name;
			}
		}
		return string.Create(CultureInfo.InvariantCulture, $"_Uav{register}");
	}

	/// <summary>
	/// Records, for each sampler register of <paramref name="instruction"/>, the named textures it samples there.
	/// </summary>
	private static void AddSampledTextures(UsilInstruction instruction, ShaderParameters parameters, SortedSet<int> registers, Dictionary<int, List<string>> sampledTextures)
	{
		IEnumerable<UsilOperand> operands = instruction.DestOperand is null ? instruction.SrcOperands : instruction.SrcOperands.Append(instruction.DestOperand);
		foreach (UsilOperand sampler in operands.Where(o => o.OperandType == UsilOperandType.SamplerRegister))
		{
			registers.Add(sampler.RegisterIndex);
			foreach (UsilOperand resource in operands.Where(o => o.OperandType == UsilOperandType.ResourceRegister))
			{
				// A resource without a metadata name has a placeholder name, which Unity would not accept after "sampler".
				if (!TryGetTextureName(parameters, resource.RegisterIndex, out string? texture))
				{
					continue;
				}
				if (!sampledTextures.TryGetValue(sampler.RegisterIndex, out List<string>? textures))
				{
					textures = [];
					sampledTextures.Add(sampler.RegisterIndex, textures);
				}
				if (!textures.Contains(texture, StringComparer.Ordinal))
				{
					textures.Add(texture);
				}
			}
		}
	}

	private static string GetFallbackSamplerName(bool comparison, int register, HashSet<string> usedNames)
	{
		string name = comparison ? FallbackComparisonSamplerName : FallbackSamplerName;
		// A suffix without filter or wrap words keeps the name an inline sampler state of the same kind.
		return usedNames.Contains(name) ? string.Create(CultureInfo.InvariantCulture, $"{name}_s{register}") : name;
	}

	private static bool TryGetTextureName(ShaderParameters parameters, int register, [NotNullWhen(true)] out string? name)
	{
		foreach (TextureParameter texture in parameters.Textures)
		{
			if (texture.Index == register)
			{
				name = texture.Name;
				return true;
			}
		}
		name = null;
		return false;
	}

	/// <summary>
	/// Finds the name Unity's metadata gives the sampler bound to s<paramref name="register"/>.
	/// </summary>
	private static bool TryGetSamplerName(ShaderParameters parameters, int register, [NotNullWhen(true)] out string? name)
	{
		foreach (TextureParameter texture in parameters.Textures)
		{
			if (texture.SamplerIndex == register)
			{
				name = $"sampler{texture.Name}";
				return true;
			}
		}
		foreach (SamplerParameter sampler in parameters.Samplers)
		{
			if (sampler.BindPoint == register)
			{
				name = InlineSamplerNames.GetName(sampler.Sampler);
				return true;
			}
		}
		name = null;
		return false;
	}
}
