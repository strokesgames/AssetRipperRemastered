namespace AssetRipper.ShaderDecompiler.Results;

/// <summary>
/// The result of decompiling one keyword variant of a pass.
/// </summary>
public sealed class VariantReport
{
	/// <summary>
	/// Creates a report.
	/// </summary>
	public VariantReport(IReadOnlyList<string> keywords)
	{
		Keywords = keywords;
	}

	/// <summary>
	/// The keywords that select the variant.
	/// </summary>
	public IReadOnlyList<string> Keywords { get; }

	/// <summary>
	/// Whether the variant was written to the output.
	/// </summary>
	public bool Emitted { get; set; }

	/// <summary>
	/// The preprocessor symbols that select this variant's block in <see cref="PassReport.HlslProgram"/>.
	/// </summary>
	public List<string> Defines { get; } = [];

	/// <summary>
	/// The outcome.
	/// </summary>
	public DecompilationStatus Status { get; set; } = DecompilationStatus.Ok;

	/// <summary>
	/// Why the variant is partial or failed.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// The stages.
	/// </summary>
	public List<StageReport> Stages { get; } = [];
}
