using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;

namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// A serialized sub-program of one pass stage, resolved for the selected platform.
/// </summary>
/// <param name="Stage">The pipeline stage.</param>
/// <param name="ProgramType">The GPU program type.</param>
/// <param name="BlobIndex">The index of the program entry in the platform blob.</param>
/// <param name="ParameterBlobIndex">The index of the separate parameter entry (Unity 2021.2 and later), or null when the parameters are embedded.</param>
/// <param name="Tier">The hardware tier (or the outer list index of the player sub-programs).</param>
/// <param name="Keywords">The keyword names from the serialized metadata, or null when they must be read from the blob.</param>
internal sealed record class ShaderSubProgramReference(
	ShaderType Stage,
	ShaderGpuProgramType ProgramType,
	uint BlobIndex,
	uint? ParameterBlobIndex,
	int Tier,
	IReadOnlyList<string>? Keywords);
