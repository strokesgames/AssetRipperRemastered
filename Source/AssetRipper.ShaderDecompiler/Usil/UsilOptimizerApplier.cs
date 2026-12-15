using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Usil.Optimizers;

namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Runs the USIL passes in order: metadata first, then optimizers.
/// </summary>
/// <remarks>
/// Inputs and outputs keep their register form; the HLSL writer unpacks the signature into register variables, which
/// handles elements packed into one register. <see cref="UsilRegisterStorageAnalyzer"/> decides which register components
/// hold integers. The for-loop, matrix multiply and AND optimizers are not run. The for-loop
/// rebuild ignores the break polarity and can delete unrelated additions, so loops are written as <c>while (true)</c>
/// with explicit breaks instead.
/// </remarks>
internal static class UsilOptimizerApplier
{
	/// <summary>
	/// Applies every pass to <paramref name="shader"/>.
	/// </summary>
	/// <remarks>
	/// The passes are created per call because some keep state while they run, and programs are converted in parallel.
	/// </remarks>
	public static void Apply(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		IUsilOptimizer[] optimizers =
		[
			// The resource names and types come first because the storage analysis needs the texel types, and the storage
			// analysis comes before the constant buffer names because those embed the relative indices.
			new UsilResourceMetadder(),
			new UsilRegisterStorageAnalyzer(),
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
