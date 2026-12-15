using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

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
	/// The textures whose samples are converted to the RGB form the Vulkan programs of <paramref name="buildTarget"/> read: the
	/// ones the properties of <paramref name="shader"/> mark as normal maps ([Normal]) on Android and Magic Leap, none on
	/// other targets.
	/// </summary>
	/// <remarks>
	/// Unity compiles the programs of Android builds (and of Magic Leap's, which runs Android) with UNITY_NO_DXT5nm, because
	/// mobile normal maps keep x, y and z, or with UNITY_ASTC_NORMALMAP_ENCODING, which reads x from alpha, when the Normal
	/// Map Encoding player setting is DXT5nm-style; the helper suits both. Desktop Vulkan programs already read the
	/// two-channel form an editor on a desktop platform uses.
	/// </remarks>
	public static List<string> GetNormalMapTextures(ISerializedShader shader, BuildTarget buildTarget)
	{
		return NormalMapSamples.IsMobile(buildTarget) ? NormalMapSamples.GetTextures(shader) : [];
	}

	/// <summary>
	/// Converts <paramref name="stage"/> of <paramref name="subProgram"/> and fills the stage report's profile, entry point
	/// and notes.
	/// </summary>
	/// <param name="subProgram">The sub-program, which holds every stage.</param>
	/// <param name="parameters">Unity's parameters of the sub-program.</param>
	/// <param name="version">The Unity version.</param>
	/// <param name="stage">The stage to convert.</param>
	/// <param name="report">The report of the stage.</param>
	/// <param name="normalMapTextures">The textures whose samples are converted from the two-channel normal map form an editor
	/// on a desktop platform uses to the RGB form the program reads (see <see cref="NormalMapUnpacking"/>), or null for
	/// none.</param>
	/// <exception cref="SpirvException">The program cannot be read or converted.</exception>
	public static Dx11ConvertedProgram Convert(ShaderSubProgramData subProgram, ShaderParameters parameters, UnityVersion version, ShaderType stage, StageReport report, IReadOnlyCollection<string>? normalMapTextures = null)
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

		VulkanBindings bindings = VulkanBindings.Create(parameters, CountRenderTargets(fragment));
		VulkanInterface stageInterface = VulkanInterface.Create(subProgram.BindChannels, vertex, fragment);
		SpirvToUsil converter = new(module, entryPoint, bindings, stageInterface);
		if (normalMapTextures is not null)
		{
			foreach (TextureParameter texture in bindings.Parameters.Textures)
			{
				if (normalMapTextures.Contains(texture.Name, StringComparer.Ordinal))
				{
					converter.NormalMapTextures.Add(texture.Index);
				}
			}
		}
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
		// The stage that hands the position to the rasterizer flips it; with a geometry or tessellation stage that is not the
		// vertex stage, and those stages are not decompiled.
		bool feedsRasterizer = !program.HasStage(ShaderType.Geometry) && !program.HasStage(ShaderType.Hull) && !program.HasStage(ShaderType.Domain);
		if (stage == ShaderType.Vertex && feedsRasterizer && !converter.RemovedPositionFlip && WritesPosition(converter.Program))
		{
			// The flip stays in the code, which Direct3D then applies a second time.
			report.Reasons.Add("Unity's clip-space Y flip was not found at the end of the vertex program; the output may be upside down.");
			report.Status = DecompilationStatus.Partial;
		}
		return new Dx11ConvertedProgram(null, converter.Program, bindings.Parameters);
	}

	/// <summary>
	/// The number of render target slots the fragment stage writes: one past its highest output location, at least 1.
	/// </summary>
	/// <remarks>
	/// <see cref="VulkanBindings.Create"/> numbers the unordered access views after these slots. The Shader Graph reader
	/// (<see cref="ShaderGraph.Programs.VulkanGraphPrograms"/>) uses it too, so both give a view the same register.
	/// </remarks>
	internal static int CountRenderTargets(SpirvModule? fragment)
	{
		int count = 1;
		SpirvEntryPoint? entryPoint = fragment?.EntryPoints.FirstOrDefault(e => e.Model == SpirvExecutionModel.Fragment);
		if (fragment is null || entryPoint is null)
		{
			return count;
		}
		foreach (uint id in entryPoint.Interface)
		{
			if (fragment.Definitions.TryGetValue(id, out SpirvInstruction? variable) && variable.Op == SpirvOp.Variable
				&& (SpirvStorageClass)variable[2] == SpirvStorageClass.Output && fragment.GetDecorationValue(id, SpirvDecoration.Location) is { } location)
			{
				SpirvType type = fragment.GetType(fragment.GetType(variable[0]).ElementType);
				int slots = type.Kind == SpirvTypeKind.Array ? Math.Max(type.Count, 1) : 1;
				count = Math.Max(count, (int)Math.Min(location, 64) + slots);
			}
		}
		return count;
	}

	private static bool WritesPosition(UShaderProgram program)
	{
		return program.Outputs.Any(o => string.Equals(o.SemanticName, "SV_POSITION", StringComparison.OrdinalIgnoreCase));
	}
}
