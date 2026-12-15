using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Metadders;

/// <summary>
/// Names sampler and resource registers after the Unity texture bound to them and records the texture dimension.
/// </summary>
internal sealed class UsilSamplerMetadder : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		foreach (UsilInstruction instruction in shader.Instructions)
		{
			foreach (UsilOperand operand in instruction.SrcOperands)
			{
				if (operand.OperandType == UsilOperandType.SamplerRegister)
				{
					TextureParameter? texture = shaderParameters.Textures.FirstOrDefault(p => p.SamplerIndex == operand.RegisterIndex)
						?? shaderParameters.Textures.FirstOrDefault(p => p.SamplerIndex == -1);
					if (texture is null)
					{
						operand.OperandType = UsilOperandType.Sampler2D;
						continue;
					}

					operand.OperandType = texture.Dimension switch
					{
						3 => UsilOperandType.Sampler3D,
						4 => UsilOperandType.SamplerCube,
						5 => UsilOperandType.Sampler2DArray,
						6 => UsilOperandType.SamplerCubeArray,
						_ => UsilOperandType.Sampler2D,
					};
					operand.MetadataName = texture.Name;
					operand.MetadataNameAssigned = true;
				}
				else if (operand.OperandType == UsilOperandType.ResourceRegister)
				{
					TextureParameter? texture = shaderParameters.Textures.FirstOrDefault(p => p.Index == operand.RegisterIndex);
					if (texture is not null)
					{
						operand.MetadataName = texture.Name;
						operand.MetadataNameAssigned = true;
					}
					else if (shaderParameters.Buffers.FirstOrDefault(p => p.Index == operand.RegisterIndex) is { } buffer)
					{
						operand.MetadataName = buffer.Name;
						operand.MetadataNameAssigned = true;
					}
				}
			}
		}
		return true;
	}
}
