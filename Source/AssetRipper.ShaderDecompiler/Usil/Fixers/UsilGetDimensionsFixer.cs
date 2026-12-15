using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Merges a sample count query into the preceding dimension query of the same resource,
/// and declares the dummy local that GetDimensions needs when the mip count is not used.
/// </summary>
internal sealed class UsilGetDimensionsFixer : IUsilOptimizer
{
	/// <summary>
	/// The local that receives unused GetDimensions results.
	/// </summary>
	public const string ExtraLocalName = "resinfo_extra";

	private static readonly UsilInstructionType[] Pattern =
	[
		UsilInstructionType.ResourceDimensionInfo,
		UsilInstructionType.SampleCountInfo,
	];

	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		bool changes = false;
		List<UsilInstruction> instructions = shader.Instructions;
		for (int i = 0; i < instructions.Count; i++)
		{
			if (!UsilOptimizerUtil.DoOpcodesMatch(instructions, i, Pattern))
			{
				if (instructions[i].InstructionType == UsilInstructionType.ResourceDimensionInfo
					&& !shader.Locals.Any(l => string.Equals(l.Name, ExtraLocalName, StringComparison.Ordinal)))
				{
					shader.Locals.Add(new UsilLocal("float", ExtraLocalName, UsilLocalType.Scalar));
					changes = true;
				}
				continue;
			}

			UsilInstruction resinfoInst = instructions[i];
			UsilInstruction sampleinfoInst = instructions[i + 1];

			// Only merge when both query the same resource.
			if (resinfoInst.SrcOperands[0].RegisterIndex != sampleinfoInst.SrcOperands[0].RegisterIndex || sampleinfoInst.DestOperand is null)
			{
				continue;
			}

			resinfoInst.SrcOperands[5] = sampleinfoInst.DestOperand;
			instructions.RemoveAt(i + 1);
			changes = true;
		}
		return changes;
	}
}
