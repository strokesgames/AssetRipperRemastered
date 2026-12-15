using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Converts one stage of a Unity Vulkan sub-program to a USIL program with Unity's parameter names applied.
/// </summary>
/// <remarks>
/// One Vulkan sub-program holds every stage of a pass, so the vertex and fragment stages are converted from the same data.
/// Both modules are read for each stage, because the semantics of the values passed between them are matched by location.
/// The result goes through the same USIL passes and HLSL writer as Direct3D 11 programs.
/// </remarks>
internal static class VulkanProgramConverter
{
	/// <summary>
	/// Converts <paramref name="stage"/> of <paramref name="subProgram"/> and fills the stage report's profile, entry point
	/// and notes.
	/// </summary>
	/// <exception cref="SpirvException">The program cannot be read or converted.</exception>
	public static Dx11ConvertedProgram Convert(ShaderSubProgramData subProgram, ShaderParameters parameters, UnityVersion version, ShaderType stage, StageReport report)
	{
		UnityVulkanProgram program = UnityVulkanProgram.Read(subProgram.ProgramData, version);
		SpirvModule? vertex = program.HasStage(ShaderType.Vertex) ? SpirvModule.Parse(program.GetSpirv(ShaderType.Vertex)) : null;
		SpirvModule? fragment = program.HasStage(ShaderType.Fragment) ? SpirvModule.Parse(program.GetSpirv(ShaderType.Fragment)) : null;
		(SpirvModule? module, SpirvExecutionModel model) = stage switch
		{
			ShaderType.Vertex => (vertex, SpirvExecutionModel.Vertex),
			ShaderType.Fragment => (fragment, SpirvExecutionModel.Fragment),
			_ => throw new SpirvException($"{stage} programs are not decompiled."),
		};
		if (module is null)
		{
			throw new SpirvException($"The Vulkan program has no {stage} stage.");
		}
		SpirvEntryPoint entryPoint = module.EntryPoints.FirstOrDefault(e => e.Model == model)
			?? throw new SpirvException($"The {stage} module has no {model} entry point.");

		VulkanBindings bindings = VulkanBindings.Create(parameters);
		VulkanInterface stageInterface = VulkanInterface.Create(subProgram.BindChannels, vertex, fragment);
		SpirvToUsil converter = new(module, entryPoint, bindings, stageInterface);
		converter.Convert();
		UsilOptimizerApplier.Apply(converter.Program, bindings.Parameters);

		string prefix = stage == ShaderType.Vertex ? "vs" : "ps";
		report.Profile = converter.NeedsShaderModel5 ? $"{prefix}_5_0" : $"{prefix}_4_0";
		report.EntryPoint = stage == ShaderType.Vertex ? HlslVariantWriter.VertexFunctionName : HlslVariantWriter.FragmentFunctionName;
		foreach (string note in converter.Notes.Distinct(StringComparer.Ordinal))
		{
			report.Reasons.Add(note);
			report.Status = DecompilationStatus.Partial;
		}
		if (stage == ShaderType.Vertex && !converter.RemovedPositionFlip && WritesPosition(converter.Program))
		{
			// The flip stays in the code, which Direct3D then applies a second time.
			report.Reasons.Add("Unity's clip-space Y flip was not found at the end of the vertex program; the output may be upside down.");
			report.Status = DecompilationStatus.Partial;
		}
		return new Dx11ConvertedProgram(null, converter.Program, bindings.Parameters);
	}

	private static bool WritesPosition(UShaderProgram program)
	{
		return program.Outputs.Any(o => string.Equals(o.SemanticName, "SV_POSITION", StringComparison.OrdinalIgnoreCase));
	}
}
