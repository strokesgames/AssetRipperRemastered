using AssetRipper.IO.Files;
using System.IO.Compression;

namespace AssetRipper.Export.Tests.AndroidImport;

/// <summary>
/// Builds small APK and OBB zip files, and their unpacked folder layouts, for tests.
/// </summary>
internal static class AndroidTestArchives
{
	/// <summary>
	/// Builds a zip archive from entry names and contents.
	/// </summary>
	public static byte[] Zip(params (string Name, byte[] Content)[] entries)
	{
		using MemoryStream stream = new();
		using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
		{
			foreach ((string name, byte[] content) in entries)
			{
				ZipArchiveEntry entry = archive.CreateEntry(name);
				using Stream entryStream = entry.Open();
				entryStream.Write(content);
			}
		}
		return stream.ToArray();
	}

	/// <summary>
	/// Builds an APK with a manifest, a signature folder and Unity data.
	/// </summary>
	public static byte[] Apk(byte[]? manifest)
	{
		List<(string, byte[])> entries =
		[
			("META-INF/MANIFEST.MF", [1]),
			("assets/bin/Data/level0", [2]),
		];
		if (manifest is not null)
		{
			entries.Add(("AndroidManifest.xml", manifest));
		}
		return Zip(entries.ToArray());
	}

	/// <summary>
	/// Builds an OBB with Unity data.
	/// </summary>
	public static byte[] Obb(params string[] dataFiles)
	{
		return Obb(3, dataFiles);
	}

	/// <summary>
	/// Builds an OBB with Unity data files that each hold <paramref name="marker"/>.
	/// </summary>
	public static byte[] Obb(byte marker, params string[] dataFiles)
	{
		return Zip(dataFiles.Select(name => ($"assets/bin/Data/{name}", new byte[] { marker })).ToArray());
	}

	/// <summary>
	/// Writes a file and rewinds it.
	/// </summary>
	/// <remarks>
	/// Streams of the virtual file system share one position, and the loader reads the zip signature from wherever
	/// that position is, so the file must be rewound after writing.
	/// </remarks>
	public static void WriteFile(VirtualFileSystem fileSystem, string path, byte[] content)
	{
		fileSystem.File.WriteAllBytes(path, content);
		using Stream stream = fileSystem.File.OpenRead(path);
		stream.Position = 0;
	}

	/// <summary>
	/// Creates the unpacked layout of an APK: <c>META-INF</c> and <c>assets/bin/Data</c> with the given files.
	/// </summary>
	/// <remarks>
	/// No <c>lib</c> folder is created, because the virtual file system does not support the search pattern the
	/// Android structure uses to find <c>libil2cpp.so</c>; <c>META-INF</c> is enough for the loader to see an APK.
	/// </remarks>
	public static void CreateApkFolder(VirtualFileSystem fileSystem, string root, params string[] dataFiles)
	{
		fileSystem.Directory.Create(fileSystem.Path.Join(root, "META-INF"));
		CreateDataFiles(fileSystem, root, dataFiles);
	}

	/// <summary>
	/// Creates the unpacked layout of an OBB: <c>assets/bin/Data</c> with the given files, each holding <paramref name="marker"/>.
	/// </summary>
	public static void CreateObbFolder(VirtualFileSystem fileSystem, string root, byte marker, params string[] dataFiles)
	{
		CreateDataFiles(fileSystem, root, dataFiles, marker);
	}

	private static void CreateDataFiles(VirtualFileSystem fileSystem, string root, string[] dataFiles, byte marker = 0)
	{
		string dataPath = fileSystem.Path.Join(root, "assets", "bin", "Data");
		fileSystem.Directory.Create(dataPath);
		foreach (string file in dataFiles)
		{
			fileSystem.File.WriteAllBytes(fileSystem.Path.Join(dataPath, file), [marker]);
		}
	}
}
