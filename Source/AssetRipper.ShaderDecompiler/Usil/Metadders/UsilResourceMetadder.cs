using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;

namespace AssetRipper.ShaderDecompiler.Usil.Metadders;

/// <summary>
/// Names resource and sampler operands from Unity's parameter metadata, see <see cref="ShaderResourceNames"/>.
/// </summary>
/// <remarks>
/// The texture is named from its own register, never from the sampler, because one sampler can serve several textures.
/// Samplers are named once per program, see <see cref="ShaderResourceNames.GetSamplerNames"/>, so that their uses match
/// the declarations. Resource operands also take the component type of the declared resource, so that loads from integer textures keep their bits.
/// </remarks>
internal sealed class UsilResourceMetadder : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		Dictionary<int, string> samplerNames = ShaderResourceNames.GetSamplerNames(shader, shaderParameters);
		foreach (UsilInstruction instruction in shader.Instructions)
		{
			if (instruction.DestOperand is not null)
			{
				Name(instruction.DestOperand, shader, shaderParameters, samplerNames);
			}
			foreach (UsilOperand operand in instruction.SrcOperands)
			{
				Name(operand, shader, shaderParameters, samplerNames);
			}
		}
		return true;
	}

	private static void Name(UsilOperand operand, UShaderProgram shader, ShaderParameters shaderParameters, Dictionary<int, string> samplerNames)
	{
		switch (operand.OperandType)
		{
			case UsilOperandType.ResourceRegister:
				operand.MetadataName = ShaderResourceNames.GetResourceName(shaderParameters, operand.RegisterIndex);
				operand.MetadataNameAssigned = true;
				if (shader.Resources.TryGetValue(operand.RegisterIndex, out UsilResource? resource))
				{
					operand.ValueKind = resource.ElementKind;
				}
				break;
			case UsilOperandType.SamplerRegister:
				operand.MetadataName = samplerNames[operand.RegisterIndex];
				operand.MetadataNameAssigned = true;
				break;
			case UsilOperandType.UavRegister:
				operand.MetadataName = ShaderResourceNames.GetUavName(shaderParameters, operand.RegisterIndex);
				operand.MetadataNameAssigned = true;
				if (shader.Uavs.TryGetValue(operand.RegisterIndex, out UsilResource? uav))
				{
					operand.ValueKind = uav.ElementKind;
				}
				break;
		}
	}
}
