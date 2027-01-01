using AssetRipper.Yaml;
using System.Text;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// Writes a Unity YAML file from finished documents.
/// </summary>
internal static class YamlDocumentFile
{
	public static void Write(string path, FileSystem fileSystem, IEnumerable<YamlDocument> documents)
	{
		YamlWriter writer = new();
		foreach (YamlDocument document in documents)
		{
			writer.AddDocument(document);
		}
		Stream stream = fileSystem.File.Create(path);
		using IncompleteFile file = new(path, fileSystem);
		using (InvariantStreamWriter streamWriter = new(stream, new UTF8Encoding(false)))
		{
			writer.Write(streamWriter);
		}
		file.Complete();
	}
}
