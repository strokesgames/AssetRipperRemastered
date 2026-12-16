using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler;

/// <summary>
/// Options for <see cref="ShaderDecompilation"/>.
/// </summary>
public sealed class ShaderDecompilerOptions
{
	/// <summary>
	/// The platform to decompile, or null to pick the best one the shader has.
	/// </summary>
	public GPUPlatform? Platform { get; set; }

	/// <summary>
	/// The maximum number of variants written per pass. 0 writes every variant.
	/// </summary>
	public int MaxVariantsPerPass { get; set; }

	/// <summary>
	/// Keeps each stage's original program and parameters in its <see cref="Results.StageReport"/>, so that
	/// <see cref="Validation.ProgramComparer"/> can compare a recompiled stage with it. Off by default because it keeps every program in memory.
	/// </summary>
	public bool KeepOriginalPrograms { get; set; }

	/// <summary>
	/// Declares <c>UnityPerMaterial</c> and <c>UnityPerDraw</c> with the members of every pass of a sub-shader, so that every pass
	/// declares them the same way, as the SRP Batcher requires (Direct3D 11 and Vulkan programs). On by default; off declares
	/// each pass's own members only, as before.
	/// </summary>
	public bool ShareSubShaderBufferLayouts { get; set; } = true;

	/// <summary>
	/// Lets a pass include Unity's shader library (Core.hlsl of the Universal Render Pipeline 17.0, or the editor's
	/// <c>UnityShaderVariables.cginc</c>, for Unity 6000.0 Direct3D 11 programs) instead of declaring the variables, buffers,
	/// textures and samplers the library declares, where that gives every program its original declarations. Off by default:
	/// an included package library compiles only in a project that has the package.
	/// </summary>
	public bool LibraryIncludes { get; set; }
}
