using AssetRipper.ShaderDecompiler.Blobs;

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

	/// <summary>
	/// The compile profile of the original program, such as ps_5_0, or empty when it is not known.
	/// </summary>
	public string Profile { get; set; } = string.Empty;

	/// <summary>
	/// The entry point the stage is written as, or empty when the stage has no function.
	/// </summary>
	public string EntryPoint { get; set; } = string.Empty;

	/// <summary>
	/// The original program container, kept when <see cref="ShaderDecompilerOptions.KeepOriginalPrograms"/> is set.
	/// </summary>
	internal byte[]? OriginalProgram { get; set; }

	/// <summary>
	/// The Unity parameters of the original program, kept with <see cref="OriginalProgram"/>.
	/// </summary>
	internal ShaderParameters? Parameters { get; set; }

	/// <summary>
	/// Whether the original program was kept, so the output can be compared with it.
	/// </summary>
	public bool HasOriginalProgram => OriginalProgram is not null;

	/// <summary>
	/// A copy of the original program container, or null when it was not kept.
	/// </summary>
	public byte[]? GetOriginalProgram()
	{
		return OriginalProgram is null ? null : [.. OriginalProgram];
	}

	/// <summary>
	/// Copies the report, so that variants sharing a program each get their own.
	/// </summary>
	internal StageReport Clone()
	{
		StageReport copy = new(Stage, ProgramType, BlobIndex);
		copy.Status = Status;
		copy.Reasons.AddRange(Reasons);
		copy.UnsupportedInstructions.AddRange(UnsupportedInstructions);
		copy.UnhandledInstructions.AddRange(UnhandledInstructions);
		copy.Profile = Profile;
		copy.EntryPoint = EntryPoint;
		copy.OriginalProgram = OriginalProgram;
		copy.Parameters = Parameters;
		return copy;
	}
}
