namespace AssetRipper.ShaderDecompiler.Results;

/// <summary>
/// The result of decompiling one pass.
/// </summary>
public sealed class PassReport
{
	/// <summary>
	/// Creates a report.
	/// </summary>
	public PassReport(int subShaderIndex, int passIndex, string kind, string name)
	{
		SubShaderIndex = subShaderIndex;
		PassIndex = passIndex;
		Kind = kind;
		Name = name;
	}

	/// <summary>
	/// The index of the sub-shader.
	/// </summary>
	public int SubShaderIndex { get; }

	/// <summary>
	/// The index of the pass in its sub-shader.
	/// </summary>
	public int PassIndex { get; }

	/// <summary>
	/// Pass, UsePass or GrabPass.
	/// </summary>
	public string Kind { get; }

	/// <summary>
	/// The pass name.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The shader model the program block targets, such as "5.0", or empty.
	/// </summary>
	public string Target { get; set; } = string.Empty;

	/// <summary>
	/// The vertex entry point, or empty when the pass has none.
	/// </summary>
	public string VertexEntryPoint { get; set; } = string.Empty;

	/// <summary>
	/// The fragment entry point, or empty when the pass has none.
	/// </summary>
	public string FragmentEntryPoint { get; set; } = string.Empty;

	/// <summary>
	/// The number of distinct sub-programs found for the platform.
	/// </summary>
	public int SubProgramsFound { get; set; }

	/// <summary>
	/// The number of keyword variants found.
	/// </summary>
	public int VariantsFound { get; set; }

	/// <summary>
	/// The number of keyword variants written.
	/// </summary>
	public int VariantsEmitted { get; set; }

	/// <summary>
	/// Stages the pass has but the decompiler does not support, such as geometry or hull programs.
	/// </summary>
	public List<string> UnsupportedStages { get; } = [];

	/// <summary>
	/// The outcome.
	/// </summary>
	public DecompilationStatus Status { get; set; } = DecompilationStatus.Ok;

	/// <summary>
	/// Why the pass is partial or failed.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// The variants.
	/// </summary>
	public List<VariantReport> Variants { get; } = [];

	/// <summary>
	/// The HLSL between the program block markers, or empty when the pass has no program block.
	/// </summary>
	public string HlslProgram { get; set; } = string.Empty;
}
