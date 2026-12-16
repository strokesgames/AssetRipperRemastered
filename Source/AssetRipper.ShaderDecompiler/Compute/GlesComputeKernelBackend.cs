namespace AssetRipper.ShaderDecompiler.Compute;

internal sealed class GlesComputeKernelBackend : IComputeKernelBackend
{
	public bool Supports(int renderer)
	{
		return false;
	}

	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program)
	{
		throw new NotSupportedException();
	}
}
