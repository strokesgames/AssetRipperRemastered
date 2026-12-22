using AssetRipper.IO.Files;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// The files of an export into memory, found by name.
/// </summary>
internal sealed partial class ExportedProject
{
	private readonly VirtualFileSystem fileSystem;
	private readonly string[] files;

	public ExportedProject(VirtualFileSystem fileSystem)
	{
		this.fileSystem = fileSystem;
		files = fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories);
	}

	/// <summary>
	/// The names, with extension, of the exported files whose name starts with the given text, without the .meta files.
	/// </summary>
	public string[] FindNames(string start)
	{
		return files
			.Select(path => Path.GetFileName(path))
			.Where(name => name.StartsWith(start, StringComparison.Ordinal) && !name.EndsWith(".meta", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal)
			.ToArray();
	}

	/// <summary>
	/// The content of the only file with this name.
	/// </summary>
	public string ReadText(string name)
	{
		return fileSystem.File.ReadAllText(files.Single(path => Path.GetFileName(path) == name));
	}

	/// <summary>
	/// The bytes of the only file with this name.
	/// </summary>
	public byte[] ReadBytes(string name)
	{
		return fileSystem.File.ReadAllBytes(files.Single(path => Path.GetFileName(path) == name));
	}

	/// <summary>
	/// The GUID in the .meta file of the only file with this name.
	/// </summary>
	public string ReadGuid(string name)
	{
		return GuidLine.Match(ReadText($"{name}.meta")).Groups[1].Value;
	}

	[GeneratedRegex("^guid: ([0-9a-f]{32})$", RegexOptions.Multiline)]
	private static partial Regex GuidLine { get; }
}
