using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Marks samples of Unity's built-in textures that use a separate sampler state, such as the lightmap.
/// </summary>
/// <remarks>
/// Those textures are declared with UNITY_DECLARE_TEX2D_NOSAMPLER and sampled with another texture's sampler,
/// so the writer must use the macro form. Sampler type 1 in the instruction's last operand selects it.
/// </remarks>
internal sealed class UsilSamplerTypeFixer : IUsilOptimizer
{
	/// <summary>
	/// The built-in textures sampled through a shared sampler.
	/// </summary>
	public static readonly HashSet<string> BuiltinSamplerTextureNames =
	[
		with(StringComparer.Ordinal),
		"unity_Lightmap",
		"unity_ShadowMask",
		"unity_DynamicLightmap",
		"unity_SpecCube0",
		"unity_ProbeVolumeSH",
	];

	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		bool changes = false;
		foreach (UsilInstruction instruction in shader.Instructions)
		{
			if (!instruction.IsSampleType())
			{
				continue;
			}

			UsilOperand sampleOperand = instruction.SrcOperands[2];

			// Unresolved samplers are skipped; later samples may still need the fix.
			if (sampleOperand.OperandType == UsilOperandType.SamplerRegister || !sampleOperand.MetadataNameAssigned)
			{
				continue;
			}

			if (sampleOperand.MetadataName is not null && BuiltinSamplerTextureNames.Contains(sampleOperand.MetadataName))
			{
				int samplerTypeIndex = GetSamplerTypeIndex(instruction.InstructionType);
				if (samplerTypeIndex != -1 && samplerTypeIndex < instruction.SrcOperands.Count)
				{
					instruction.SrcOperands[samplerTypeIndex] = new UsilOperand(1);
					changes = true;
				}
			}
		}
		return changes;
	}

	private static int GetSamplerTypeIndex(UsilInstructionType type)
	{
		return type switch
		{
			UsilInstructionType.Sample => 3,
			UsilInstructionType.SampleLODBias => 4,
			UsilInstructionType.SampleComparison => 4,
			UsilInstructionType.SampleComparisonLODZero => 4,
			UsilInstructionType.SampleLOD => 4,
			_ => -1,
		};
	}
}
