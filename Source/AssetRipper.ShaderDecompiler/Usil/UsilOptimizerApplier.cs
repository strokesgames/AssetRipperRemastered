using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Usil.Optimizers;
using AssetRipper.ShaderDecompiler.Usil.Readability;

namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Runs the USIL passes in order: metadata first, then optimizers.
/// </summary>
/// <remarks>
/// Inputs and outputs keep their register form; the HLSL writer unpacks the signature into register variables, which
/// handles elements packed into one register. <see cref="UsilRegisterStorageAnalyzer"/> decides which register components
/// hold integers. The for-loop, matrix multiply and AND optimizers are not run. The for-loop
/// rebuild ignores the break polarity and can delete unrelated additions, so loops are written as <c>while (true)</c>
/// with explicit breaks instead. Matrix multiplications, the other expanded functions and nested expressions come from
/// <see cref="UsilReadableForms"/>, which checks every value it moves.
/// </remarks>
internal static class UsilOptimizerApplier
{
	/// <summary>
	/// Applies every pass to <paramref name="shader"/>.
	/// </summary>
	/// <remarks>
	/// The passes are created per call because some keep state while they run, and programs are converted in parallel.
	/// </remarks>
	/// <param name="shader">The program.</param>
	/// <param name="shaderParameters">The parameters that name its registers.</param>
	/// <param name="readableForms">Whether to rebuild the HLSL functions the compiler expanded and to write values that
	/// are read once as expressions, see <see cref="UsilReadableForms"/>.</param>
	public static void Apply(UShaderProgram shader, ShaderParameters shaderParameters, bool readableForms = true)
	{
		IUsilOptimizer[] optimizers =
		[
			// The resource names and types come first because the storage analysis needs the texel types, and the storage
			// analysis comes before the constant buffer names because those embed the relative indices.
			new UsilResourceMetadder(),
			new UsilRegisterStorageAnalyzer(),
			// The readable forms need the register storage and every relative index, which the constant buffer names hide.
			.. readableForms ? UsilReadableForms.Create() : [],
			new UsilCBufferMetadder(),

			new UsilCompareOrderOptimizer(),
			new UsilAddNegativeOptimizer(),
		];
		foreach (IUsilOptimizer optimizer in optimizers)
		{
			optimizer.Run(shader, shaderParameters);
		}
	}
}
