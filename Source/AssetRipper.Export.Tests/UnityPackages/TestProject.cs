using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.IO.Files;
using System.Text;

namespace AssetRipper.Export.Tests.UnityPackages;

/// <summary>
/// Builds an exported Unity project in a <see cref="VirtualFileSystem"/> and packs it.
/// </summary>
internal sealed class TestProject
{
	public const string Root = "/project";

	public VirtualFileSystem FileSystem { get; } = new();

	public static string MetaText(string guid, bool folder)
	{
		StringBuilder builder = new();
		builder.Append("fileFormatVersion: 2\n");
		builder.Append($"guid: {guid}\n");
		if (folder)
		{
			builder.Append("folderAsset: yes\n");
		}
		builder.Append("DefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
		return builder.ToString();
	}

	public string PathOf(string pathname)
	{
		return $"{Root}/{pathname}";
	}

	public void AddFile(string pathname, string content, string? guid)
	{
		AddFile(pathname, Encoding.UTF8.GetBytes(content), guid);
	}

	public void AddFile(string pathname, byte[] content, string? guid)
	{
		string path = PathOf(pathname);
		FileSystem.Directory.Create(path[..path.LastIndexOf('/')]);
		FileSystem.File.WriteAllBytes(path, content);
		if (guid is not null)
		{
			AddMeta(pathname, MetaText(guid, false));
		}
	}

	public void AddFolder(string pathname, string? guid)
	{
		FileSystem.Directory.Create(PathOf(pathname));
		if (guid is not null)
		{
			AddMeta(pathname, MetaText(guid, true));
		}
	}

	public void AddMeta(string pathname, string text)
	{
		AddMeta(pathname, Encoding.UTF8.GetBytes(text));
	}

	public void AddMeta(string pathname, byte[] bytes)
	{
		string path = PathOf(pathname) + ".meta";
		FileSystem.Directory.Create(path[..path.LastIndexOf('/')]);
		FileSystem.File.WriteAllBytes(path, bytes);
	}

	public byte[] Pack(out UnityPackageWriteResult result)
	{
		using MemoryStream stream = new();
		result = UnityPackageWriter.Write(FileSystem, Root, stream);
		return stream.ToArray();
	}

	public byte[] Pack()
	{
		return Pack(out _);
	}
}
