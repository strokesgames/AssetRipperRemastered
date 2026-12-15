namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// How closely a recompiled program matches the original one.
/// </summary>
/// <param name="InputSignatureMatches">Whether the input signatures list the same elements in the same registers.</param>
/// <param name="OutputSignatureMatches">Whether the output signatures list the same elements in the same registers.</param>
/// <param name="OriginalInstructionCount">The number of executable instructions in the original program.</param>
/// <param name="RecompiledInstructionCount">The number of executable instructions in the recompiled program.</param>
/// <param name="OpcodeSimilarity">1 minus the share of opcodes that differ between the two opcode histograms; 1 means the same opcodes.</param>
/// <param name="ConstantBufferVariables">The number of Unity constant buffer parameters that were checked.</param>
/// <param name="ConstantBufferVariablesMatched">How many of them are at the same offset of the same buffer in the recompiled program.</param>
/// <param name="ConstantBufferSizesMatch">Whether every Unity constant buffer has the same size in the recompiled program.</param>
/// <param name="Bindings">The number of Unity resource bindings (constant buffers, textures, samplers, buffers) that were checked.</param>
/// <param name="BindingsMatched">How many of them are bound to the same register in the recompiled program.</param>
/// <param name="Mismatches">Short descriptions of the differences, at most a few per category.</param>
/// <param name="OpcodeDifferences">For each opcode whose count differs, the recompiled count minus the original count.</param>
/// <param name="PatchConstantSignatureMatches">Whether the patch constant signatures of hull and domain programs list the same elements in the same registers; true for other stages.</param>
/// <param name="StageDeclarationsMatch">Whether geometry, hull and domain programs declare the same primitives, counts and tessellator settings, see <see cref="StageDeclarationComparer"/>; true for other stages.</param>
public sealed record class ProgramMatch(
	bool InputSignatureMatches,
	bool OutputSignatureMatches,
	int OriginalInstructionCount,
	int RecompiledInstructionCount,
	double OpcodeSimilarity,
	int ConstantBufferVariables,
	int ConstantBufferVariablesMatched,
	bool ConstantBufferSizesMatch,
	int Bindings,
	int BindingsMatched,
	IReadOnlyList<string> Mismatches,
	IReadOnlyDictionary<string, int> OpcodeDifferences,
	bool PatchConstantSignatureMatches = true,
	bool StageDeclarationsMatch = true)
{
	/// <summary>
	/// Whether the signatures, stage declarations, constant buffer layouts and bindings all match.
	/// </summary>
	public bool InterfaceMatches => InputSignatureMatches && OutputSignatureMatches && PatchConstantSignatureMatches && StageDeclarationsMatch && ConstantBufferSizesMatch
		&& ConstantBufferVariablesMatched == ConstantBufferVariables && BindingsMatched == Bindings;
}
