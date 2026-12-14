using AssetRipper.Import.Logging;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace AssetRipper.Export.UnityProjects.UnityPackages;

/// <summary>
/// Packs the Assets folder of an exported Unity project into a .unitypackage.
/// </summary>
/// <remarks>
/// A .unitypackage is a gzip-compressed tar archive. Every asset gets a directory named by its GUID that holds
/// <c>asset</c> (the file bytes), <c>asset.meta</c> (the .meta file bytes, unchanged) and <c>pathname</c>
/// (the project-relative path in UTF-8 with forward slashes). A folder gets the same directory without <c>asset</c>.
/// GUIDs are read from the .meta files and kept unchanged, so every reference between assets keeps resolving after import.
/// The script export writes some files without a .meta file (scripts without a MonoScript, assembly definitions, copied
/// streaming assets). Nothing can reference those by GUID, so each gets a GUID derived from its path and a minimal .meta file,
/// which is what Unity does for a file that arrives without one. Without them, packaged scripts that use them would not compile.
/// The archive is reproducible: entries are sorted by path and carry a fixed timestamp, owner and mode.
/// </remarks>
public static class UnityPackageWriter
{
	/// <summary>
	/// The only project folder that a .unitypackage holds.
	/// </summary>
	public const string AssetsFolderName = "Assets";

	private const string MetaExtension = ".meta";
	private const string DerivedGuidPrefix = "AssetRipper.UnityPackage/";
	private const string GuidKey = "guid:";
	private const int GuidLength = 32;
	private const int MaxLoggedSkips = 50;
	/// <summary>
	/// A tar archive ends with two zero-filled 512-byte records.
	/// </summary>
	private const int EndOfArchiveLength = 2 * 512;
	private const UnixFileMode RegularFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
	private const UnixFileMode DirectoryMode = RegularFileMode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

	/// <summary>
	/// The modification time of every entry. A fixed value keeps the archive byte-for-byte reproducible.
	/// </summary>
	private static readonly DateTimeOffset EntryTimestamp = DateTimeOffset.UnixEpoch;

	/// <summary>
	/// Writes the Assets folder of <paramref name="projectRootPath"/> to <paramref name="destination"/> as a .unitypackage.
	/// </summary>
	/// <remarks>
	/// Files without a usable .meta file are logged and left out. Folders without a .meta file are left out too;
	/// Unity creates them when it imports the files inside them.
	/// </remarks>
	/// <param name="fileSystem">The file system that holds the exported project.</param>
	/// <param name="projectRootPath">The project folder, which contains the Assets folder.</param>
	/// <param name="destination">The stream that receives the archive. It is left open.</param>
	/// <returns>The packaged entries and the skipped paths.</returns>
	/// <exception cref="DirectoryNotFoundException">The project has no Assets folder.</exception>
	public static UnityPackageWriteResult Write(FileSystem fileSystem, string projectRootPath, Stream destination)
	{
		return Write(fileSystem, projectRootPath, destination, null);
	}

	/// <inheritdoc cref="Write(FileSystem, string, Stream)"/>
	/// <param name="fileSystem">The file system that holds the exported project.</param>
	/// <param name="projectRootPath">The project folder, which contains the Assets folder.</param>
	/// <param name="destination">The stream that receives the archive. It is left open.</param>
	/// <param name="control">Receives progress and pauses or cancels between entries, or null.</param>
	/// <exception cref="OperationCanceledException">The export was cancelled through <paramref name="control"/>.</exception>
	public static UnityPackageWriteResult Write(FileSystem fileSystem, string projectRootPath, Stream destination, ExportControl? control)
	{
		ArgumentNullException.ThrowIfNull(fileSystem);
		ArgumentException.ThrowIfNullOrEmpty(projectRootPath);
		ArgumentNullException.ThrowIfNull(destination);

		string assetsPath = fileSystem.Path.GetFullPath(fileSystem.Path.Join(projectRootPath, AssetsFolderName));
		if (!fileSystem.Directory.Exists(assetsPath))
		{
			throw new DirectoryNotFoundException($"The exported project has no {AssetsFolderName} folder: {assetsPath}");
		}

		UnityPackageWriteResult result = new();
		List<PendingEntry> pending = Collect(fileSystem, assetsPath, result);
		using (GZipStream gzip = new(destination, CompressionLevel.Optimal, true))
		{
			using (TarWriter tar = new(gzip, TarEntryFormat.Ustar, true))
			{
				for (int i = 0; i < pending.Count; i++)
				{
					WriteEntry(fileSystem, tar, pending[i]);
					result.Entries.Add(pending[i].Entry);
					control?.StepFinished(i, pending.Count);
				}
			}
			if (pending.Count == 0)
			{
				// TarWriter writes the end-of-archive marker only after an entry, so an empty archive needs it written here.
				gzip.Write(new byte[EndOfArchiveLength]);
			}
		}
		LogSkipped(result.Skipped);
		LogGeneratedMeta(result.GeneratedMeta);
		if (pending.Count == 0)
		{
			Logger.Warning(LogCategory.Export, "The Unity package is empty because no file in the Assets folder has a usable .meta file.");
		}
		return result;
	}

	/// <summary>
	/// Reads the GUID of a .meta file.
	/// </summary>
	/// <remarks>
	/// Only a <c>guid:</c> key at the start of a line counts. Indented keys belong to importer settings.
	/// </remarks>
	/// <param name="meta">The bytes of the .meta file.</param>
	/// <returns>The GUID as 32 lowercase hexadecimal digits, or null if the file has no valid, nonzero GUID.</returns>
	public static string? ReadGuid(ReadOnlySpan<byte> meta)
	{
		// Decoding keeps a byte order mark as U+FEFF, which would hide a guid key on the first line.
		string text = Encoding.UTF8.GetString(meta).TrimStart('\uFEFF');
		foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
		{
			if (line.StartsWith(GuidKey, StringComparison.Ordinal))
			{
				ReadOnlySpan<char> value = line[GuidKey.Length..].Trim();
				return IsValidGuid(value) ? value.ToString().ToLowerInvariant() : null;
			}
		}
		return null;
	}

	private static bool IsValidGuid(ReadOnlySpan<char> value)
	{
		if (value.Length != GuidLength)
		{
			return false;
		}
		bool nonzero = false;
		foreach (char c in value)
		{
			if (!char.IsAsciiHexDigit(c))
			{
				return false;
			}
			nonzero |= c != '0';
		}
		// Unity treats the zero GUID as no asset at all.
		return nonzero;
	}

	private static List<PendingEntry> Collect(FileSystem fileSystem, string assetsPath, UnityPackageWriteResult result)
	{
		// Each .meta file is keyed by the pathname of the file or folder it describes.
		Dictionary<string, string> metaFiles = new(StringComparer.Ordinal);
		List<Candidate> candidates = [];
		foreach (string file in fileSystem.Directory.EnumerateFiles(assetsPath, "*", SearchOption.AllDirectories))
		{
			string pathname = ToPathname(assetsPath, file);
			if (pathname.EndsWith(MetaExtension, StringComparison.Ordinal))
			{
				metaFiles.Add(pathname[..^MetaExtension.Length], file);
			}
			else
			{
				candidates.Add(new(pathname, file, false));
			}
		}
		foreach (string directory in fileSystem.Directory.EnumerateDirectories(assetsPath, "*", SearchOption.AllDirectories))
		{
			candidates.Add(new(ToPathname(assetsPath, directory), directory, true));
		}
		// Sorting makes the archive independent of enumeration order and puts every folder before its contents.
		candidates.Sort(static (x, y) => StringComparer.Ordinal.Compare(x.Pathname, y.Pathname));

		HashSet<string> usedGuids = new(StringComparer.Ordinal);
		List<PendingEntry> pending = [];
		List<Candidate> withoutMeta = [];
		foreach (Candidate candidate in candidates)
		{
			if (!metaFiles.ContainsKey(candidate.Pathname))
			{
				if (candidate.IsFolder)
				{
					result.Skipped.Add(new(candidate.Pathname, UnityPackageSkipReason.FolderWithoutMeta));
				}
				else
				{
					withoutMeta.Add(candidate);
				}
				continue;
			}
			string metaPath = metaFiles[candidate.Pathname];
			metaFiles.Remove(candidate.Pathname);

			string? guid = ReadGuid(fileSystem.File.ReadAllBytes(metaPath));
			if (guid is null)
			{
				result.Skipped.Add(new(candidate.Pathname, UnityPackageSkipReason.UnreadableGuid));
			}
			else if (!usedGuids.Add(guid))
			{
				// Two entries with one GUID would share an archive directory, so only the first path keeps it.
				result.Skipped.Add(new(candidate.Pathname, UnityPackageSkipReason.DuplicateGuid));
			}
			else
			{
				UnityPackageEntry entry = new(guid, candidate.Pathname, candidate.IsFolder);
				pending.Add(new(entry, candidate.IsFolder ? null : candidate.FullPath, metaPath, null));
			}
		}
		// Derived GUIDs are assigned after every .meta file has claimed its GUID, so a real GUID always wins a collision.
		foreach (Candidate candidate in withoutMeta)
		{
			string guid = DeriveGuid(candidate.Pathname);
			if (!usedGuids.Add(guid))
			{
				result.Skipped.Add(new(candidate.Pathname, UnityPackageSkipReason.DuplicateGuid));
				continue;
			}
			result.GeneratedMeta.Add(candidate.Pathname);
			pending.Add(new(new(guid, candidate.Pathname, false), candidate.FullPath, null, CreateMinimalMeta(guid)));
		}
		pending.Sort(static (x, y) => StringComparer.Ordinal.Compare(x.Entry.Pathname, y.Entry.Pathname));
		foreach (string target in metaFiles.Keys.Order(StringComparer.Ordinal))
		{
			result.Skipped.Add(new(target + MetaExtension, UnityPackageSkipReason.OrphanMeta));
		}
		return pending;
	}

	/// <summary>
	/// Derives a stable GUID for a file that has no .meta file, from its project-relative path.
	/// </summary>
	/// <remarks>
	/// The same path always gets the same GUID, so packages of the same game are reproducible and a re-import updates the file
	/// instead of duplicating it.
	/// </remarks>
	/// <param name="pathname">The project-relative path with forward slashes.</param>
	/// <returns>32 lowercase hexadecimal digits.</returns>
	public static string DeriveGuid(string pathname)
	{
		byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(DerivedGuidPrefix + pathname));
		return Convert.ToHexStringLower(hash);
	}

	/// <summary>
	/// The .meta file written for a file that has none: Unity fills in default importer settings on import.
	/// </summary>
	/// <param name="guid">The GUID of the file.</param>
	/// <returns>The UTF-8 bytes of the .meta file.</returns>
	public static byte[] CreateMinimalMeta(string guid)
	{
		return Encoding.UTF8.GetBytes($"fileFormatVersion: 2\nguid: {guid}\n");
	}

	private static string ToPathname(string assetsPath, string path)
	{
		if (path.Length <= assetsPath.Length + 1 || !path.StartsWith(assetsPath, StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"'{path}' is not inside '{assetsPath}'.");
		}
		string relative = path[(assetsPath.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/');
		return $"{AssetsFolderName}/{relative}";
	}

	private static void WriteEntry(FileSystem fileSystem, TarWriter tar, PendingEntry pending)
	{
		string guid = pending.Entry.Guid;
		tar.WriteEntry(CreateEntry(TarEntryType.Directory, $"{guid}/", null));
		if (pending.AssetPath is not null)
		{
			using Stream asset = OpenAtStart(fileSystem, pending.AssetPath);
			tar.WriteEntry(CreateEntry(TarEntryType.RegularFile, $"{guid}/asset", asset));
		}
		using (MemoryStream meta = new(pending.GeneratedMeta ?? fileSystem.File.ReadAllBytes(pending.MetaPath!)))
		{
			tar.WriteEntry(CreateEntry(TarEntryType.RegularFile, $"{guid}/asset.meta", meta));
		}
		using (MemoryStream pathname = new(Encoding.UTF8.GetBytes(pending.Entry.Pathname)))
		{
			tar.WriteEntry(CreateEntry(TarEntryType.RegularFile, $"{guid}/pathname", pathname));
		}
	}

	private static UstarTarEntry CreateEntry(TarEntryType type, string name, Stream? data)
	{
		UstarTarEntry entry = new(type, name);
		entry.Mode = type == TarEntryType.Directory ? DirectoryMode : RegularFileMode;
		entry.ModificationTime = EntryTimestamp;
		entry.Uid = 0;
		entry.Gid = 0;
		entry.UserName = string.Empty;
		entry.GroupName = string.Empty;
		if (data is not null)
		{
			entry.DataStream = data;
		}
		return entry;
	}

	private static Stream OpenAtStart(FileSystem fileSystem, string path)
	{
		Stream stream = fileSystem.File.OpenRead(path);
		if (stream.CanSeek)
		{
			stream.Position = 0;
			return stream;
		}
		// The tar header needs the size before the data, which an unseekable stream cannot provide.
		MemoryStream buffer = new();
		using (stream)
		{
			stream.CopyTo(buffer);
		}
		buffer.Position = 0;
		return buffer;
	}

	private static void LogSkipped(List<UnityPackageSkippedItem> skipped)
	{
		int folders = 0;
		int logged = 0;
		int unlogged = 0;
		foreach (UnityPackageSkippedItem item in skipped)
		{
			if (item.Reason == UnityPackageSkipReason.FolderWithoutMeta)
			{
				folders++;
				continue;
			}
			if (logged < MaxLoggedSkips)
			{
				Logger.Warning(LogCategory.Export, $"Not added to the Unity package: {item.Pathname} ({Describe(item.Reason)})");
				logged++;
			}
			else
			{
				unlogged++;
			}
		}
		if (unlogged > 0)
		{
			Logger.Warning(LogCategory.Export, $"{unlogged} more files were not added to the Unity package for the same reasons.");
		}
		if (folders > 0)
		{
			Logger.Info(LogCategory.Export, $"{folders} folders have no .meta file. Unity creates them when it imports the files inside them.");
		}
	}

	private static void LogGeneratedMeta(List<string> generated)
	{
		if (generated.Count > 0)
		{
			// These are typically scripts without a MonoScript (interfaces, helper classes), assembly definitions and copied streaming assets.
			Logger.Info(LogCategory.Export, $"{generated.Count} files had no .meta file, so they were given GUIDs derived from their paths. Nothing references them by GUID.");
		}
	}

	private static string Describe(UnityPackageSkipReason reason)
	{
		return reason switch
		{
			UnityPackageSkipReason.UnreadableGuid => "its .meta file has no valid guid",
			UnityPackageSkipReason.DuplicateGuid => "its GUID is already used by an earlier path",
			UnityPackageSkipReason.OrphanMeta => "a .meta file without a matching file or folder",
			_ => reason.ToString(),
		};
	}

	private readonly record struct Candidate(string Pathname, string FullPath, bool IsFolder);

	private readonly record struct PendingEntry(UnityPackageEntry Entry, string? AssetPath, string? MetaPath, byte[]? GeneratedMeta);
}
