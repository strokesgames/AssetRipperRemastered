using AssetRipper.IO.Files;
using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using System.Buffers.Binary;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Lists the entries of an APK or OBB file and reads its manifest, without unpacking the archive.
/// </summary>
/// <remarks>
/// The archive is opened the same way the loader opens it when it unpacks the file (the zip signature check and
/// SharpCompress), so a file that passes here is one the loader can unpack. Only the central directory and the
/// manifest entry are read, which keeps the check fast even for multi-gigabyte OBB files.
/// </remarks>
public static class AndroidArchiveInspector
{
	/// <summary>
	/// The prefix of the entries that hold the Unity player data.
	/// </summary>
	public const string UnityDataPrefix = "assets/bin/Data/";
	/// <summary>
	/// The name of the manifest entry at the root of an APK.
	/// </summary>
	public const string ManifestEntryName = "AndroidManifest.xml";
	/// <summary>
	/// The largest manifest that is read. Real manifests are a few kilobytes to a few hundred kilobytes.
	/// </summary>
	public const int MaxManifestSize = 4 * 1024 * 1024;

	private const string MetaInfPrefix = "META-INF/";
	private const string LibPrefix = "lib/";
	private const uint ZipNormalMagic = 0x04034B50;
	private const uint ZipEmptyMagic = 0x06054B50;
	private const uint ZipSpannedMagic = 0x08074B50;

	/// <summary>
	/// Collects the facts about one file.
	/// </summary>
	/// <remarks>
	/// This never throws for a bad file: every failure is reported through <see cref="AndroidArchiveInfo.Status"/>.
	/// </remarks>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">The file system that holds the file.</param>
	public static AndroidArchiveInfo Inspect(string path, FileSystem fileSystem)
	{
		try
		{
			if (!fileSystem.File.Exists(path))
			{
				return AndroidArchiveInfo.Failed(path, AndroidArchiveStatus.NotFound);
			}

			using Stream stream = fileSystem.File.OpenRead(path);
			// Streams from the virtual file system share their position with every other reference to the file.
			stream.Position = 0;
			if (!HasZipMagic(stream))
			{
				return AndroidArchiveInfo.Failed(path, AndroidArchiveStatus.NotAZipArchive);
			}
			stream.Position = 0;
			return InspectArchive(path, stream);
		}
		catch (Exception ex)
		{
			// SharpCompress and the file system report damaged or locked files with many exception types.
			return AndroidArchiveInfo.Failed(path, AndroidArchiveStatus.Unreadable, ex.Message);
		}
	}

	private static AndroidArchiveInfo InspectArchive(string path, Stream stream)
	{
		using IArchive archive = ZipArchive.OpenArchive(stream);

		bool hasUnityData = false;
		bool hasApkRootFolders = false;
		IArchiveEntry? manifestEntry = null;
		foreach (IArchiveEntry entry in archive.Entries)
		{
			// Some tools write Windows separators into entry names; the loader accepts both when it unpacks.
			string key = (entry.Key ?? string.Empty).Replace('\\', '/');
			if (key.StartsWith(UnityDataPrefix, StringComparison.Ordinal))
			{
				hasUnityData = true;
			}
			else if (key.StartsWith(MetaInfPrefix, StringComparison.Ordinal) || key.StartsWith(LibPrefix, StringComparison.Ordinal))
			{
				hasApkRootFolders = true;
			}
			else if (!entry.IsDirectory && key == ManifestEntryName)
			{
				manifestEntry = entry;
			}
		}

		AndroidManifestInfo? manifest = null;
		string? manifestError = null;
		if (manifestEntry is not null && !TryReadManifest(manifestEntry, out manifest, out manifestError))
		{
			manifest = null;
		}

		return new AndroidArchiveInfo(path, AndroidArchiveStatus.Readable, null, hasUnityData, hasApkRootFolders, manifestEntry is not null, manifest, manifestError);
	}

	private static bool TryReadManifest(IArchiveEntry entry, [NotNullWhen(true)] out AndroidManifestInfo? manifest, [NotNullWhen(false)] out string? error)
	{
		manifest = null;
		if (entry.Size > MaxManifestSize)
		{
			error = $"The manifest is larger than {MaxManifestSize} bytes.";
			return false;
		}

		byte[] data;
		try
		{
			using Stream entryStream = entry.OpenEntryStream();
			using MemoryStream buffer = new();
			// The declared size can be wrong in a damaged archive, so the copy is capped as well.
			byte[] chunk = new byte[81920];
			int read;
			while ((read = entryStream.Read(chunk, 0, chunk.Length)) > 0)
			{
				if (buffer.Length + read > MaxManifestSize)
				{
					error = $"The manifest is larger than {MaxManifestSize} bytes.";
					return false;
				}
				buffer.Write(chunk, 0, read);
			}
			data = buffer.ToArray();
		}
		catch (Exception ex)
		{
			// A damaged entry should only make the manifest unreadable, not the whole archive.
			error = ex.Message;
			return false;
		}

		return AndroidManifestInfo.TryRead(data, out manifest, out error);
	}

	private static bool HasZipMagic(Stream stream)
	{
		Span<byte> magic = stackalloc byte[sizeof(uint)];
		if (stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false) < magic.Length)
		{
			return false;
		}
		uint value = BinaryPrimitives.ReadUInt32LittleEndian(magic);
		return value is ZipNormalMagic or ZipEmptyMagic or ZipSpannedMagic;
	}
}
