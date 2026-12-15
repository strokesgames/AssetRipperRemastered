namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// The Shader Graph reconstruction part of a <see cref="ShaderRecoveryEntry"/>.
/// </summary>
public sealed class ShaderGraphRecoveryEntry
{
	/// <summary>
	/// Why the shader looks like it was made with Shader Graph, or empty when nothing suggests it.
	/// </summary>
	public string Evidence { get; set; } = string.Empty;

	/// <summary>
	/// The Shader Graph target the shader records, such as UniversalLitSubTarget, or empty.
	/// </summary>
	public string TargetId { get; set; } = string.Empty;

	/// <summary>
	/// The outcome.
	/// </summary>
	public ShaderGraphOutcome Outcome { get; set; } = ShaderGraphOutcome.Skipped;

	/// <summary>
	/// Why the graph is partial, failed, skipped or unavailable.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// The path of the written <c>.shadergraph</c> file, or empty when none was written.
	/// </summary>
	public string FilePath { get; set; } = string.Empty;
}
