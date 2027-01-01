namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// The arguments of the C# compiler for one assembly, as they stand in a response file.
/// </summary>
/// <remarks>
/// All paths are absolute. A path that <see cref="CanHold"/> refuses must not get here.
/// </remarks>
/// <param name="Library">The library to write. The compiler takes the name of the assembly from it.</param>
/// <param name="Sources">The scripts.</param>
/// <param name="References">The libraries that they can use.</param>
/// <param name="Analyzers">The source generators and analyzers of the editor.</param>
/// <param name="AdditionalFile">The file that tells the source generators of the editor where the project is, or null.</param>
/// <param name="Symbols">The defined symbols.</param>
/// <param name="LanguageVersion">The version of C#, see <see cref="GetLanguageVersion"/>.</param>
/// <param name="AllowsUnsafeCode">Whether the scripts may have unsafe code.</param>
internal sealed record CompilerArguments(
	string Library,
	IReadOnlyList<string> Sources,
	IReadOnlyList<string> References,
	IReadOnlyList<string> Analyzers,
	string? AdditionalFile,
	IReadOnlyList<string> Symbols,
	string LanguageVersion,
	bool AllowsUnsafeCode)
{
	/// <summary>
	/// The compiler ignores this argument in a response file, so it goes on the command line. Without it, the compiler would use a
	/// <c>csc.rsp</c> that lies beside it.
	/// </summary>
	public const string NoDefaultResponseFile = "-noconfig";

	/// <summary>
	/// These would end the path in a response file, or the compiler would take the path for a search pattern.
	/// </summary>
	private static readonly char[] ImpossibleCharacters = ['"', '\r', '\n', '\u0085', '\u2028', '\u2029', '*', '?'];

	/// <summary>
	/// The language versions of the editors, each with the first version that has it.
	/// </summary>
	private static readonly (UnityVersion First, string Language)[] LanguageVersions =
	[
		(new UnityVersion(7000), "latest"),
		(new UnityVersion(2021, 2), "9.0"),
		(new UnityVersion(2020, 2), "8.0"),
	];

	/// <summary>
	/// Whether a path can be written into a response file.
	/// </summary>
	public static bool CanHold(string path)
	{
		return path.IndexOfAny(ImpossibleCharacters) < 0;
	}

	/// <summary>
	/// The version of C# that a project uses in an editor.
	/// </summary>
	/// <remarks>
	/// It is the one of the older version of the two. A newer compiler can have words in its language that are names in older scripts.
	/// </remarks>
	public static string GetLanguageVersion(UnityVersion project, UnityVersion editor)
	{
		UnityVersion older = project < editor ? project : editor;
		foreach ((UnityVersion first, string language) in LanguageVersions)
		{
			if (older >= first)
			{
				return language;
			}
		}
		return "7.3";
	}

	/// <summary>
	/// The lines of the response file.
	/// </summary>
	public IEnumerable<string> ToLines()
	{
		return
		[
			"-target:library",
			"-nostdlib+",
			AllowsUnsafeCode ? "-unsafe+" : "-unsafe-",
			"-optimize+",
			"-deterministic+",
			"-debug-",
			$"-langversion:{LanguageVersion}",
			"-warn:0",
			"-nologo",
			"-utf8output",
			"-fullpaths",
			"-preferreduilang:en-US",
			$"-define:{string.Join(';', Symbols)}",
			$"-out:\"{Library}\"",
			.. References.Select(reference => $"-reference:\"{reference}\""),
			.. Analyzers.Select(analyzer => $"-analyzer:\"{analyzer}\""),
			.. AdditionalFile is null ? (string[])[] : [$"-additionalfile:\"{AdditionalFile}\""],
			.. Sources.Select(source => $"\"{source}\""),
		];
	}
}
