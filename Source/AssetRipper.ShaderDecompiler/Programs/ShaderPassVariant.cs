using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// One keyword variant of a pass: the sub-program chosen for each stage.
/// </summary>
internal sealed class ShaderPassVariant
{
	private readonly Dictionary<ShaderType, ShaderSubProgramReference> stages = [];

	/// <summary>
	/// Creates an empty variant for a keyword set.
	/// </summary>
	public ShaderPassVariant(ShaderKeywordSet keywords)
	{
		Keywords = keywords;
	}

	/// <summary>
	/// The keywords that select this variant.
	/// </summary>
	public ShaderKeywordSet Keywords { get; }

	/// <summary>
	/// The stages that have a sub-program.
	/// </summary>
	public IReadOnlyDictionary<ShaderType, ShaderSubProgramReference> Stages => stages;

	/// <summary>
	/// The sub-program of <paramref name="stage"/>, or null.
	/// </summary>
	public ShaderSubProgramReference? GetStage(ShaderType stage)
	{
		return stages.GetValueOrDefault(stage);
	}

	/// <summary>
	/// Sets the sub-program of a stage.
	/// </summary>
	public void SetStage(ShaderSubProgramReference subProgram)
	{
		stages[subProgram.Stage] = subProgram;
	}
}
