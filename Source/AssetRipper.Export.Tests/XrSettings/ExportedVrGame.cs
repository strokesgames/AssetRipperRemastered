using AssetRipper.IO.Files;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.XrSettings;

/// <summary>
/// The project that a <see cref="VrGame"/> was exported to.
/// </summary>
internal sealed partial class ExportedVrGame(VirtualFileSystem fileSystem)
{
	private const string Root = "/output/ExportedProject/";

	/// <summary>
	/// The paths of all assets in the project, without their meta files.
	/// </summary>
	public IReadOnlyList<string> AssetFiles { get; } = fileSystem.Directory.EnumerateFiles(Root + "Assets", "*", SearchOption.AllDirectories)
		.Where(f => f.EndsWith(".asset", StringComparison.Ordinal))
		.Select(f => f[Root.Length..])
		.Order(StringComparer.Ordinal)
		.ToList();

	/// <summary>
	/// Reads a file of the project.
	/// </summary>
	public string Read(string path)
	{
		return fileSystem.File.ReadAllText(Root + path);
	}

	/// <summary>
	/// Reads the report about script references.
	/// </summary>
	public string ReadReport()
	{
		return fileSystem.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md");
	}

	/// <summary>
	/// The path of the file with an asset of this name.
	/// </summary>
	public string FindFile(string name)
	{
		return AssetFiles.Single(f => Read(f).Contains($"m_Name: {name}\n", StringComparison.Ordinal));
	}

	/// <summary>
	/// The way other files refer to an asset.
	/// </summary>
	public string GetReference(string name)
	{
		string path = FindFile(name);
		return $"{{fileID: {GetFileID(path, name)}, guid: {GetGuid(path)}, type: 2}}";
	}

	/// <summary>
	/// The GUID in the meta file of an asset.
	/// </summary>
	public string GetGuid(string path)
	{
		return GuidRegex().Match(Read(path + ".meta")).Groups[1].Value;
	}

	/// <summary>
	/// The number of an asset in its file.
	/// </summary>
	public string GetFileID(string path, string name)
	{
		return FileIDRegex().Match(GetDocument(path, name)).Groups[1].Value;
	}

	/// <summary>
	/// The part of a file with one asset.
	/// </summary>
	public string GetDocument(string path, string name)
	{
		return Read(path).Split("--- !u!").Single(d => d.Contains($"m_Name: {name}\n", StringComparison.Ordinal));
	}

	[GeneratedRegex(@"guid: ([0-9a-f]{32})")]
	private static partial Regex GuidRegex();

	[GeneratedRegex(@"^114 &(-?\d+)")]
	private static partial Regex FileIDRegex();
}
