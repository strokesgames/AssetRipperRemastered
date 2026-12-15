namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts the compiled kernel programs of one kind of renderer to USIL.
/// </summary>
/// <remarks>
/// <see cref="ComputeShaderDecompilation"/> picks the first renderer in <see cref="ComputeRenderer.Preference"/> that the
/// shader has and a backend supports, so a backend for another graphics API only has to be added to
/// <see cref="ComputeKernelBackends.All"/> and its renderer to the preference.
/// </remarks>
internal interface IComputeKernelBackend
{
	/// <summary>
	/// Whether the backend converts the programs of <paramref name="renderer"/>.
	/// </summary>
	bool Supports(int renderer);

	/// <summary>
	/// Converts one program and runs the USIL passes.
	/// </summary>
	/// <exception cref="Exception">The program cannot be converted; the message is the reason.</exception>
	ComputeConvertedKernel Convert(ComputeKernelProgram program);
}

/// <summary>
/// A converted kernel program.
/// </summary>
/// <param name="Program">The USIL program, a compute function.</param>
/// <param name="Profile">The compile profile of the original program, such as cs_5_0.</param>
/// <param name="OriginalContainer">The original DXBC container, for comparisons with the recompiled program, or null.</param>
internal sealed record class ComputeConvertedKernel(Usil.UShaderProgram Program, string Profile, byte[]? OriginalContainer);

/// <summary>
/// The compute kernel backends.
/// </summary>
internal static class ComputeKernelBackends
{
	/// <summary>
	/// Every backend.
	/// </summary>
	public static IReadOnlyList<IComputeKernelBackend> All { get; } = [new DirectXComputeKernelBackend()];

	/// <summary>
	/// The backend of a renderer, or null.
	/// </summary>
	public static IComputeKernelBackend? Find(int renderer)
	{
		return All.FirstOrDefault(b => b.Supports(renderer));
	}
}
