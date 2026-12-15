using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.UnityPackages;

/// <summary>
/// Reads a .unitypackage back with <see cref="TarReader"/>, so tests can check exactly what the archive holds.
/// </summary>
internal sealed partial class UnityPackageArchive
{
	public List<ArchiveEntry> Entries { get; } = [];

	/// <summary>
	/// The packaged items keyed by the GUID directory they are stored in.
	/// </summary>
	public Dictionary<string, PackagedItem> Items { get; } = new(StringComparer.Ordinal);

	public static UnityPackageArchive Read(byte[] package)
	{
		UnityPackageArchive archive = new();
		using MemoryStream input = new(package);
		using GZipStream gzip = new(input, CompressionMode.Decompress);
		using TarReader reader = new(gzip);
		while (reader.GetNextEntry(true) is { } entry)
		{
			byte[]? data = null;
			if (entry.DataStream is not null)
			{
				using MemoryStream buffer = new();
				entry.DataStream.CopyTo(buffer);
				data = buffer.ToArray();
			}
			archive.Entries.Add(new(entry.Name, entry.EntryType, entry.Format, entry.Mode, entry.ModificationTime, entry.Uid, entry.Gid, data));
		}

		foreach (ArchiveEntry entry in archive.Entries.Where(e => e.Type == TarEntryType.RegularFile))
		{
			int slash = entry.Name.IndexOf('/');
			string guid = entry.Name[..slash];
			if (!archive.Items.TryGetValue(guid, out PackagedItem? item))
			{
				item = new();
				archive.Items.Add(guid, item);
			}
			switch (entry.Name[(slash + 1)..])
			{
				case "asset":
					item.Asset = entry.Data;
					break;
				case "asset.meta":
					item.Meta = entry.Data;
					break;
				case "pathname":
					item.Pathname = Encoding.UTF8.GetString(entry.Data ?? []);
					break;
				default:
					throw new InvalidDataException($"Unexpected archive entry {entry.Name}");
			}
		}
		return archive;
	}

	public PackagedItem? FindByPathname(string pathname)
	{
		return Items.Values.SingleOrDefault(item => item.Pathname == pathname);
	}

	public string GuidOf(string pathname)
	{
		return Items.Single(pair => pair.Value.Pathname == pathname).Key;
	}

	/// <summary>
	/// Every GUID that the text of the packaged assets refers to.
	/// </summary>
	public HashSet<string> GetReferencedGuids()
	{
		HashSet<string> guids = new(StringComparer.Ordinal);
		foreach (PackagedItem item in Items.Values)
		{
			if (item.Asset is null)
			{
				continue;
			}
			foreach (Match match in GuidReferenceRegex().Matches(Encoding.UTF8.GetString(item.Asset)))
			{
				guids.Add(match.Groups[1].Value);
			}
		}
		return guids;
	}

	[GeneratedRegex(@"guid: ([0-9a-f]{32})")]
	private static partial Regex GuidReferenceRegex();
}

internal sealed record ArchiveEntry(string Name, TarEntryType Type, TarEntryFormat Format, UnixFileMode Mode, DateTimeOffset ModificationTime, int Uid, int Gid, byte[]? Data);

internal sealed class PackagedItem
{
	public string? Pathname { get; set; }
	public byte[]? Asset { get; set; }
	public byte[]? Meta { get; set; }
}
