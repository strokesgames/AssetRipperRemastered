using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Converts one stage of a Unity Vulkan sub-program to USIL for the Shader Graph reconstruction, so that graphs of builds
/// without Direct3D 11 programs (Android, for example) can be rebuilt.
/// </summary>
/// <remarks>
/// This is the conversion <see cref="VulkanProgramConverter"/> does for the decompiler, without the passes that prepare the
/// program for the HLSL writer: <see cref="Expressions.ProgramInterpreter"/> names constant buffer reads itself and needs them
/// in register form, so only the resource names are applied. The bindings are mapped as for the decompiler, unordered access
/// views after the fragment stage's render targets included, so a register means the same resource in both. The converter
/// removes Unity's clip space flip at the end of the vertex program, so the position transform has the same shape as in a
/// Direct3D 11 program.
/// </remarks>
internal static class VulkanGraphPrograms
{
	/// <summary>
	/// Converts <paramref name="stage"/> of <paramref name="subProgram"/>.
	/// </summary>
	/// <param name="subProgram">The sub-program, which holds every stage.</param>
	/// <param name="parameters">Unity's parameters of the sub-program.</param>
	/// <param name="version">The Unity version.</param>
	/// <param name="stage">The vertex or fragment stage.</param>
	/// <returns>The program and the parameters its registers refer to.</returns>
	/// <exception cref="SpirvException">The program cannot be read or converted.</exception>
	public static (UShaderProgram Program, ShaderParameters Parameters) Convert(ShaderSubProgramData subProgram, ShaderParameters parameters, UnityVersion version, ShaderType stage)
	{
		UnityVulkanProgram program = UnityVulkanProgram.Read(subProgram.ProgramData, version);
		SpirvModule? vertex = program.HasStage(ShaderType.Vertex) ? SpirvModule.Parse(program.GetSpirv(ShaderType.Vertex)) : null;
		SpirvModule? fragment = program.HasStage(ShaderType.Fragment) ? SpirvModule.Parse(program.GetSpirv(ShaderType.Fragment)) : null;
		(SpirvModule? module, SpirvExecutionModel model) = stage switch
		{
			ShaderType.Vertex => (vertex, SpirvExecutionModel.Vertex),
			ShaderType.Fragment => (fragment, SpirvExecutionModel.Fragment),
			_ => throw new SpirvException($"{stage} programs are not read."),
		};
		if (module is null)
		{
			throw new SpirvException($"The Vulkan program has no {stage} stage.");
		}
		SpirvEntryPoint entryPoint = module.EntryPoints.FirstOrDefault(e => e.Model == model)
			?? throw new SpirvException($"The {stage} module has no {model} entry point.");

		VulkanBindings bindings = VulkanBindings.Create(parameters, VulkanProgramConverter.CountRenderTargets(fragment));
		VulkanInterface stageInterface = VulkanInterface.Create(subProgram.BindChannels, vertex, fragment);
		SpirvToUsil converter = new(module, entryPoint, bindings, stageInterface);
		converter.Convert();
		new UsilResourceMetadder().Run(converter.Program, bindings.Parameters);
		return (converter.Program, bindings.Parameters);
	}
}
