namespace AssetRipper.ShaderDecompiler.Results;

/// <summary>
/// The result of decompiling one stage of a variant.
/// </summary>
public sealed class StageReport
{
	/// <summary>
	/// Creates a report.
	/// </summary>
	public StageReport(string stage, string programType, uint blobIndex)
	{
		Stage = stage;
		ProgramType = programType;
		BlobIndex = blobIndex;
	}

	/// <summary>
	/// The stage, such as Vertex or Fragment.
	/// </summary>
	public string Stage { get; }

	/// <summary>
	/// The GPU program type, such as DX11VertexSM50.
	/// </summary>
	public string ProgramType { get; }

	/// <summary>
	/// The blob entry of the program.
	/// </summary>
	public uint BlobIndex { get; }

	/// <summary>
	/// The outcome.
	/// </summary>
	public DecompilationStatus Status { get; set; } = DecompilationStatus.Ok;

	/// <summary>
	/// Why the stage is partial or failed.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// Source instructions the converter could not translate.
	/// </summary>
	public List<string> UnsupportedInstructions { get; } = [];

	/// <summary>
	/// USIL instructions the HLSL writer had no output for.
	/// </summary>
	public List<string> UnhandledInstructions { get; } = [];
}
