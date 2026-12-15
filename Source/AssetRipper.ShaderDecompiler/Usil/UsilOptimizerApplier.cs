using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Usil.Optimizers;

namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Runs the USIL passes in order: metadata first, then fixers, then optimizers.
/// </summary>
/// <remarks>
/// The for-loop, matrix multiply and AND optimizers are not run. The for-loop rebuild ignores the break polarity and
/// can delete unrelated additions, so loops are written as <c>while (true)</c> with explicit breaks instead.
/// </remarks>
internal static class UsilOptimizerApplier
{
	private static readonly IUsilOptimizer[] Optimizers =
	[
		new UsilCBufferMetadder(),
		new UsilSamplerMetadder(),
		new UsilInputOutputMetadder(),

		new UsilSamplerTypeFixer(),
		new UsilGetDimensionsFixer(),

		new UsilCompareOrderOptimizer(),
		new UsilAddNegativeOptimizer(),

		new UsilObviousUIntFixer(),
	];

	/// <summary>
	/// Applies every pass to <paramref name="shader"/>.
	/// </summary>
	public static void Apply(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		foreach (IUsilOptimizer optimizer in Optimizers)
		{
			optimizer.Run(shader, shaderParameters);
		}
	}
}
