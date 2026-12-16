using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Usil;
using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts Direct3D 11 and Direct3D 12 kernels compiled to DXBC.
/// </summary>
/// <remarks>
/// Unity stores a compute kernel's DXBC container without the header it puts before shader programs, and with its reflection
/// chunk stripped; the kernel's binding metadata replaces it. Kernels compiled with DXC hold DXIL in the same container
/// format; they are converted by <see cref="DxilComputeKernelBackend"/>.
/// </remarks>
internal sealed class DirectXComputeKernelBackend : IComputeKernelBackend
{
	/// <inheritdoc/>
	public bool Supports(int renderer)
	{
		return renderer is ComputeRenderer.Direct3D11 or ComputeRenderer.Direct3D12;
	}

	/// <inheritdoc/>
	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program)
	{
		byte[] container = GetContainer(program.Code);
		if (Dxil.DxilContainer.IsDxil(container))
		{
			return DxilComputeKernelBackend.Convert(container, program);
		}
		DxbcContainer parsed = DxbcContainer.Parse(container);
		DirectXProgramToUsil converter = new(parsed);
		converter.Convert();
		if (converter.Shader.ShaderFunctionType != UShaderFunctionType.Compute)
		{
			throw new DxbcException($"The kernel holds a {parsed.Program.ProgramType} program instead of a compute program.");
		}
		UsilOptimizerApplier.Apply(converter.Shader, program.Parameters);
		return new UsilComputeKernel(converter.Shader, program.Parameters, PassProgramWriter.GetProfile(parsed.Program), container, [], false);
	}

	/// <summary>
	/// The DXBC container of a kernel: the code itself, or the container after a header.
	/// </summary>
	internal static byte[] GetContainer(byte[] code)
	{
		if (code.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(code) == DxbcContainer.Magic)
		{
			return code;
		}
		int limit = Math.Min(code.Length - 4, 128);
		for (int i = 0; i <= limit; i++)
		{
			if (BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(i)) == DxbcContainer.Magic)
			{
				return code[i..];
			}
		}
		throw new DxbcException("The kernel's code does not contain a DXBC container.");
	}
}
