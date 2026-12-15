using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// Converts one Direct3D 11 sub-program to a USIL program with Unity's parameter names applied.
/// </summary>
internal static class Dx11ProgramConverter
{
	/// <summary>
	/// Parses the DXBC of <paramref name="subProgram"/>, converts it to USIL and runs the USIL passes.
	/// </summary>
	/// <exception cref="DxbcException">The program cannot be parsed or is a compute program.</exception>
	public static Dx11ConvertedProgram Convert(ShaderSubProgramData subProgram, ShaderParameters parameters, UnityVersion version)
	{
		ReadOnlySpan<byte> bytes = UnityDirectXProgram.GetContainer(subProgram.ProgramData, version, GPUPlatform.D3D11);
		if (Dxil.DxilContainer.IsDxil(bytes))
		{
			return Dxil.DxilProgramConverter.Convert(bytes, parameters);
		}
		DxbcContainer container = DxbcContainer.Parse(bytes);
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		if (converter.Shader.ShaderFunctionType == UShaderFunctionType.Unknown)
		{
			throw new DxbcException($"{container.Program.ProgramType} programs are not supported.");
		}
		UsilOptimizerApplier.Apply(converter.Shader, parameters);
		foreach (UsilHullPhase phase in converter.Shader.StageInfo?.Phases ?? [])
		{
			UsilOptimizerApplier.Apply(phase.Program, parameters);
		}
		return new Dx11ConvertedProgram(container, converter.Shader, parameters);
	}
}

/// <summary>
/// The result of converting one Direct3D 11 sub-program.
/// </summary>
/// <param name="Container">The parsed DXBC container, or null for a program converted from another format.</param>
/// <param name="Program">The USIL program.</param>
/// <param name="Parameters">The parameters used to name registers.</param>
internal sealed record class Dx11ConvertedProgram(DxbcContainer? Container, UShaderProgram Program, ShaderParameters Parameters);
