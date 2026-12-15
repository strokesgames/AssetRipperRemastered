using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Lists the stages of Unity Vulkan sub-programs as separate stage references.
/// </summary>
/// <remarks>
/// Unity files every Vulkan sub-program under the vertex program of a pass, although it holds the SPIR-V of all stages.
/// Each further stage in its stage table becomes a reference to the same blob entry with that stage, so variants pair the
/// vertex and fragment stages of one program as they pair separate Direct3D programs.
/// </remarks>
internal static class VulkanStageExpander
{
	/// <summary>
	/// Adds a reference for each stage a Vulkan sub-program in <paramref name="subPrograms"/> stores beyond the one it is filed under.
	/// </summary>
	/// <param name="subPrograms">The sub-programs of a pass.</param>
	/// <param name="platform">The selected platform; nothing is added for other platforms.</param>
	/// <param name="blob">The platform blob.</param>
	/// <param name="version">The Unity version.</param>
	public static void AddCombinedStages(List<ShaderSubProgramReference> subPrograms, GPUPlatform platform, ShaderPlatformBlob? blob, UnityVersion version)
	{
		if (platform != GPUPlatform.Vulkan || blob is null)
		{
			return;
		}
		HashSet<(ShaderType, uint, uint?)> existing = subPrograms.Select(s => (s.Stage, s.BlobIndex, s.ParameterBlobIndex)).ToHashSet();
		int count = subPrograms.Count;
		for (int i = 0; i < count; i++)
		{
			ShaderSubProgramReference reference = subPrograms[i];
			if (reference.ProgramType != ShaderGpuProgramType.SPIRV)
			{
				continue;
			}
			List<ShaderType> stages;
			try
			{
				stages = UnityVulkanProgram.Read(blob.GetSubProgram(reference.BlobIndex).ProgramData, version).GetStages();
			}
			catch (Exception ex) when (ex is ShaderBlobException or SpirvException)
			{
				// The stage that reads the program reports the failure.
				continue;
			}
			foreach (ShaderType stage in stages)
			{
				if (existing.Add((stage, reference.BlobIndex, reference.ParameterBlobIndex)))
				{
					subPrograms.Add(reference with { Stage = stage });
				}
			}
		}
	}
}
