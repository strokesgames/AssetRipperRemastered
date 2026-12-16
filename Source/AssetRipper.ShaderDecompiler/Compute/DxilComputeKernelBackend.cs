using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts Direct3D 11 and Direct3D 12 kernels compiled to DXIL (<c>#pragma use_dxc</c>).
/// </summary>
/// <remarks>
/// <para>
/// Unity stores DXIL kernels in the same variants as DXBC ones, so <see cref="DirectXComputeKernelBackend"/> passes the
/// kernels whose container holds DXIL to this backend. The kernel is converted by the same DXIL converter as shader
/// programs, with thread IDs, thread group shared memory and its atomics, and stores to raw and structured views.
/// </para>
/// <para>
/// The profile is <c>cs_5_0</c>, so that the kernel compiles with FXC like the DXBC kernels, unless the kernel uses Shader
/// Model 6 functions such as wave operations; it is then <c>cs_6_0</c>, and the compute shader is written with
/// <c>#pragma use_dxc</c> and the features it needs, as the original was.
/// </para>
/// </remarks>
internal sealed class DxilComputeKernelBackend : IComputeKernelBackend
{
	/// <inheritdoc/>
	public bool Supports(int renderer)
	{
		return renderer is ComputeRenderer.Direct3D11 or ComputeRenderer.Direct3D12;
	}

	/// <inheritdoc/>
	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program)
	{
		return Convert(DirectXComputeKernelBackend.GetContainer(program.Code), program);
	}

	/// <summary>
	/// Converts the DXIL container <paramref name="container"/> of <paramref name="program"/>.
	/// </summary>
	/// <exception cref="DxilException">The container is not a DXIL compute program or cannot be converted.</exception>
	public static ComputeConvertedKernel Convert(byte[] container, ComputeKernelProgram program)
	{
		DxilContainer parsed = DxilContainer.Parse(container);
		if (parsed.ShaderKind != DxilShaderKind.Compute)
		{
			throw new DxilException($"The kernel holds a DXIL {parsed.ShaderKind} program instead of a compute program.");
		}
		UShaderProgram usil = DxilProgramConverter.ConvertToUsil(parsed);
		UsilOptimizerApplier.Apply(usil, program.Parameters);
		string profile = usil.RequiredFeatures.Count > 0 ? "cs_6_0" : "cs_5_0";
		return new UsilComputeKernel(usil, program.Parameters, profile, container, [], false);
	}
}
