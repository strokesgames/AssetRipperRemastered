using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Converts a Direct3D sub-program compiled to DXIL (Shader Model 6, <c>#pragma use_dxc</c>) to USIL, so that it is written
/// by the same HLSL writer as DXBC programs.
/// </summary>
/// <remarks>
/// <para>
/// Unity stores DXIL programs in the d3d11 platform blob next to DXBC ones. The converted program is described by a
/// stand-in DXBC container that keeps the original signature parts and declares a Shader Model 5.0 program of the same
/// stage, so that the pass writer targets 5.0 and the output compiles with FXC for both D3D11 and D3D12. A program that
/// uses Shader Model 6 functions, such as wave operations, declares Shader Model 6.0 instead: it can only be compiled with
/// DXC, as its pass then is.
/// </para>
/// </remarks>
internal static class DxilProgramConverter
{
	private const int ProgramMajorVersion = 5;
	private const int ShaderModel6MajorVersion = 6;
	private const int ProgramMinorVersion = 0;

	/// <summary>
	/// Converts the DXIL container <paramref name="bytes"/> and runs the USIL passes with <paramref name="parameters"/>.
	/// </summary>
	/// <exception cref="DxilException">The program cannot be read or structured.</exception>
	public static Dx11ConvertedProgram Convert(ReadOnlySpan<byte> bytes, ShaderParameters parameters)
	{
		DxilContainer container = DxilContainer.Parse(bytes);
		UShaderProgram program = ConvertToUsil(container);
		if (program.ShaderFunctionType == UShaderFunctionType.Unknown)
		{
			throw new DxilException($"DXIL {container.ShaderKind} programs are not supported.");
		}
		UsilOptimizerApplier.Apply(program, parameters);
		foreach (UsilHullPhase phase in program.StageInfo?.Phases ?? [])
		{
			UsilOptimizerApplier.Apply(phase.Program, parameters);
		}
		int majorVersion = program.RequiredFeatures.Count > 0 ? ShaderModel6MajorVersion : ProgramMajorVersion;
		return new Dx11ConvertedProgram(DxbcContainer.Parse(CreateStandInContainer(container, majorVersion)), program, parameters);
	}

	/// <summary>
	/// Reads the module of <paramref name="container"/> and converts its entry function, without the USIL passes.
	/// </summary>
	public static UShaderProgram ConvertToUsil(DxilContainer container)
	{
		LlvmModule module = LlvmModuleReader.Read(container.Bitcode);
		DxilModuleInfo info = DxilModuleInfo.Read(module);
		DxilToUsil converter = new(container, info);
		converter.Convert();
		return converter.Shader;
	}

	/// <summary>
	/// Builds a DXBC container with the signature parts of <paramref name="container"/> and an empty program of the same
	/// stage for Shader Model <paramref name="majorVersion"/>.0.
	/// </summary>
	public static byte[] CreateStandInContainer(DxilContainer container, int majorVersion = ProgramMajorVersion)
	{
		List<(string Name, byte[] Data)> parts = [];
		foreach (DxbcChunk chunk in container.Chunks)
		{
			if (chunk.Name is "ISG1" or "OSG1" or "PSG1" or "ISGN" or "OSGN")
			{
				parts.Add((chunk.Name, chunk.Data));
			}
		}
		byte[] program = new byte[8];
		uint version = ((uint)container.ShaderKind << 16) | ((uint)majorVersion << 4) | ProgramMinorVersion;
		BinaryPrimitives.WriteUInt32LittleEndian(program, version);
		BinaryPrimitives.WriteUInt32LittleEndian(program.AsSpan(4), 2);
		parts.Add(("SHEX", program));

		int headerSize = 32 + parts.Count * 4;
		int size = headerSize + parts.Sum(p => 8 + p.Data.Length);
		byte[] result = new byte[size];
		BinaryPrimitives.WriteUInt32LittleEndian(result, DxbcContainer.Magic);
		BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(20), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(24), (uint)size);
		BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(28), (uint)parts.Count);
		int offset = headerSize;
		for (int i = 0; i < parts.Count; i++)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(32 + i * 4), (uint)offset);
			Encoding.ASCII.GetBytes(parts[i].Name, result.AsSpan(offset, 4));
			BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset + 4), (uint)parts[i].Data.Length);
			parts[i].Data.CopyTo(result.AsSpan(offset + 8));
			offset += 8 + parts[i].Data.Length;
		}
		return result;
	}
}
