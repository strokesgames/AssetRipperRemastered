namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// The result of inspecting an IL2CPP <c>global-metadata.dat</c> file: its status and, when Cpp2IL cannot read it, why.
/// </summary>
/// <remarks>
/// Created by <see cref="Il2CppMetadataInspector"/>.
/// </remarks>
public sealed class Il2CppMetadataDiagnosis
{
	/// <summary>
	/// What a metadata problem means for the load. It is the same for every problem, because AssetRipper then loads no scripts.
	/// </summary>
	public const string Consequence = "Scripts cannot be loaded, so script code and most MonoBehaviour data are not recovered; all other assets load and export normally.";

	/// <summary>
	/// Creates a diagnosis.
	/// </summary>
	/// <param name="status">What the header shows.</param>
	/// <param name="version">The metadata version, or <see langword="null"/> when the file has no IL2CPP header to read it from.</param>
	/// <param name="problem">One or two sentences saying what was found, or <see langword="null"/> when <paramref name="status"/> is <see cref="Il2CppMetadataStatus.Readable"/>.</param>
	public Il2CppMetadataDiagnosis(Il2CppMetadataStatus status, int? version, string? problem)
	{
		if ((status == Il2CppMetadataStatus.Readable) != (problem is null))
		{
			throw new ArgumentException("A readable file has no problem, and any other status needs one.", nameof(problem));
		}
		Status = status;
		Version = version;
		Problem = problem;
	}

	/// <summary>
	/// What the header shows.
	/// </summary>
	public Il2CppMetadataStatus Status { get; }

	/// <summary>
	/// The metadata version, or <see langword="null"/> when the file has no IL2CPP header to read it from.
	/// </summary>
	public int? Version { get; }

	/// <summary>
	/// What was found, or <see langword="null"/> when the header is readable.
	/// </summary>
	public string? Problem { get; }

	/// <summary>
	/// True if nothing in the header keeps Cpp2IL from reading the file.
	/// </summary>
	public bool IsReadable => Status == Il2CppMetadataStatus.Readable;

	/// <summary>
	/// The log line: the problem followed by its <see cref="Consequence"/>, or <see langword="null"/> when the header is readable.
	/// </summary>
	public string? Message => Problem is null ? null : $"{Problem} {Consequence}";
}
