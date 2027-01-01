using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// Where a Unity editor keeps its C# compiler.
/// </summary>
/// <remarks>
/// The files are looked for. The version of an editor says nothing about where they are.
/// </remarks>
/// <param name="Installation">The editor.</param>
/// <param name="Compiler">The path of the C# compiler, a program or a library that <paramref name="Runtime"/> runs.</param>
/// <param name="Runtime">The path of the .NET runtime of the editor, or null if the compiler is a program.</param>
internal sealed partial record EditorLayout(UnityEditorInstallation Installation, string Compiler, string? Runtime)
{
	private const string PortableCompiler = "csc.dll";

	/// <summary>
	/// On macOS, newer editors have a part of these files in a subfolder.
	/// </summary>
	private static readonly string[] MacDataFolders = ["", "Resources/Scripting", "Resources"];

	/// <summary>
	/// The paths inside of an installation that somebody can mean when they choose it, longest first.
	/// </summary>
	private static readonly string[] KnownParts =
	[
		"Unity.app/Contents/MacOS/Unity", "Unity.app/Contents/MacOS", "Unity.app/Contents", "Unity.app",
		"Editor/Unity.exe", "Editor/Unity", "Editor/Data", "Editor",
	];

	/// <summary>
	/// These files start with a header that names a version. It can be an older patch, because an editor keeps a file that did not change.
	/// </summary>
	private static readonly string[] VersionFiles = ["unity editor resources", "unity_builtin_extra", "unity default resources"];
	private const int VersionFileHeader = 128;

	/// <summary>
	/// Looks at a folder.
	/// </summary>
	/// <param name="path">The folder of an installation, a known folder in it, or the program.</param>
	/// <param name="version">The version if it is known, or null to read it from the editor.</param>
	/// <returns>The layout, or null if there is no editor with a compiler that can be used, or if nothing says its version.</returns>
	public static EditorLayout? Open(string path, string? version = null)
	{
		string folder = GetInstallationFolder(path);
		string contents = Path.Combine(folder, "Unity.app", "Contents");
		string? program;
		string[] dataFolders;
		if (Directory.Exists(contents))
		{
			program = FindFile([contents], "MacOS/Unity");
			dataFolders = [.. MacDataFolders.Select(part => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Join(contents, part))))];
		}
		else
		{
			string editor = Path.Combine(folder, "Editor");
			program = FindProgram([editor], "Unity");
			dataFolders = [Path.Combine(editor, "Data")];
		}

		string? dataFolder = dataFolders.FirstOrDefault(data => Directory.Exists(Path.Combine(data, "Managed", "UnityEngine")));
		if (program is null || dataFolder is null || FindCompiler(dataFolders) is not { } compiler)
		{
			return null;
		}

		string? runtime = null;
		if (Path.GetFileName(compiler).Equals(PortableCompiler, StringComparison.Ordinal))
		{
			runtime = FindProgram(dataFolders, "NetCoreRuntime/dotnet") ?? FindProgram(dataFolders, "DotNetSdk/dotnet");
			if (runtime is null)
			{
				return null;
			}
		}

		version ??= FindVersion(folder, program, dataFolders);
		return version is null ? null : new EditorLayout(new UnityEditorInstallation(version, folder, program, dataFolder), compiler, runtime);
	}

	/// <summary>
	/// The program itself knows its version on Windows, and a file beside it on macOS. Unity Hub names the folder after it. The files with
	/// resources are the last way, for a renamed folder on Linux.
	/// </summary>
	private static string? FindVersion(string folder, string program, string[] dataFolders)
	{
		string information = Path.GetFullPath(Path.Join(Path.GetDirectoryName(program), "..", "Info.plist"));
		return FindVersionIn(FileVersionInfo.GetVersionInfo(program).ProductVersion)
			?? (File.Exists(information) ? FindVersionIn(BundleVersion.Match(File.ReadAllText(information)).Groups[1].Value) : null)
			?? FindVersionIn(Path.GetFileName(folder))
			?? VersionFiles.Select(file => FindFile(dataFolders, $"Resources/{file}")).OfType<string>().Select(ReadVersion).OfType<string>()
				.MaxBy(version => UnityVersion.TryParse(version, out UnityVersion parsed, out _) ? parsed : default);
	}

	private static string? FindVersionIn(string? text)
	{
		Match match = VersionPattern.Match(text ?? "");
		return match.Success ? match.Value : null;
	}

	private static string? ReadVersion(string file)
	{
		byte[] header = new byte[VersionFileHeader];
		using FileStream stream = File.OpenRead(file);
		int length = stream.ReadAtLeast(header, header.Length, false);
		return FindVersionIn(Encoding.ASCII.GetString(header, 0, length));
	}

	private static string GetInstallationFolder(string path)
	{
		string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
		string withSlashes = folder.Replace('\\', '/');
		foreach (string part in KnownParts)
		{
			if (withSlashes.EndsWith($"/{part}", StringComparison.OrdinalIgnoreCase))
			{
				return Path.TrimEndingDirectorySeparator(folder[..^part.Length]);
			}
		}
		return folder;
	}

	private static string? FindCompiler(string[] dataFolders)
	{
		return FindFile(dataFolders, $"DotNetSdkRoslyn/{PortableCompiler}")
			?? FindInNewestVersion(dataFolders, "DotNetSdk/sdk", $"Roslyn/bincore/{PortableCompiler}")
			?? FindProgram(dataFolders, "Tools/Roslyn/csc");
	}

	/// <summary>
	/// Looks for a file in the subfolders of a folder that have a version as their name.
	/// </summary>
	private static string? FindInNewestVersion(string[] dataFolders, string folder, string file)
	{
		return dataFolders
			.Select(data => Path.Combine(data, folder))
			.Where(Directory.Exists)
			.SelectMany(NumberedFolders.FindNewestFirst)
			.Select(version => Path.Combine(version, file))
			.FirstOrDefault(File.Exists);
	}

	/// <summary>
	/// Programs have an ending on Windows only.
	/// </summary>
	private static string? FindProgram(string[] folders, string program)
	{
		return FindFile(folders, $"{program}.exe") ?? FindFile(folders, program);
	}

	private static string? FindFile(string[] folders, string file)
	{
		return folders.Select(folder => Path.GetFullPath(Path.Combine(folder, file))).FirstOrDefault(File.Exists);
	}

	[GeneratedRegex(@"\d+\.\d+\.\d+[abcfpx]\d+(?:c\d+)?")]
	private static partial Regex VersionPattern { get; }

	[GeneratedRegex(@"<key>CFBundleVersion</key>\s*<string>([^<]*)</string>")]
	private static partial Regex BundleVersion { get; }
}
