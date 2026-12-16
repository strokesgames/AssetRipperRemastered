namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// The passes that make the decompiled HLSL read like source without changing what it computes.
/// </summary>
/// <remarks>
/// <para>
/// Copy propagation removes the copies between registers that converters from SSA programs write, and output forwarding
/// writes values copied to an output to the output directly. The idiom
/// passes then rebuild the HLSL functions the compiler expanded into instruction sequences (<c>mul</c> of a matrix
/// and a vector in both orders, <c>normalize</c>, <c>length</c>, <c>lerp</c>, <c>pow</c>, <c>reflect</c>), each only in the exact form
/// the compiler produces for it, so the call compiles back to the same instructions. The expression folder then marks the
/// values read exactly once, which the HLSL writer writes as nested expressions.
/// </para>
/// <para>
/// They run on the register form, after the register storage analysis and before the constant buffer names, which hide
/// relative indices in their text; every pass reads the program through <see cref="UsilDefUse"/> and leaves a program it
/// cannot analyze unchanged. None of them changes code inside an <c>if</c> the compiler may flatten (see
/// <see cref="UsilDefUse.IsInCompilerChosenBranch"/>), because the compiler decides that from the branch's statements.
/// </para>
/// </remarks>
internal static class UsilReadableForms
{
	/// <summary>
	/// Creates the passes in the order they run.
	/// </summary>
	public static IUsilOptimizer[] Create()
	{
		return
		[
			new UsilCopyPropagation(),
			new UsilOutputForwarding(),
			new UsilMatrixVectorIdiom(),
			new UsilVectorMatrixIdiom(),
			new UsilFunctionIdioms(),
			new UsilExpressionFolder(),
		];
	}
}
