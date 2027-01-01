using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using SharpCompress.Archives;

namespace AssetRipper.Import.Structure;

/// <summary>
/// Extracts what is intact in a damaged archive.
/// </summary>
internal static class ArchiveExtraction
{
	/// <summary>
	/// The step for an archive that cannot be opened.
	/// </summary>
	public static SkipStep OpeningArchive { get; } = new("could not be extracted", "None of its files are loaded.");

	/// <summary>
	/// The step for a file of an archive that cannot be extracted.
	/// </summary>
	public static SkipStep ExtractingEntry { get; } = new("could not be extracted", "The file is not loaded.");

	private static SkipStep ListingEntries { get; } = new("could not be listed completely", "The files after the damaged place are not loaded.");

	/// <summary>
	/// Gets the entries of an archive up to the place where its list of files is damaged.
	/// </summary>
	/// <param name="entries">The entries, which are read from the archive one by one.</param>
	/// <param name="archivePath">The path of the archive.</param>
	/// <param name="skipped">Receives the damage.</param>
	/// <remarks>An archive without a readable entry throws, because nothing of it can be loaded.</remarks>
	public static IEnumerable<IArchiveEntry> UntilDamage(this IEnumerable<IArchiveEntry> entries, string archivePath, SkipReport skipped)
	{
		using IEnumerator<IArchiveEntry> enumerator = entries.GetEnumerator();
		bool any = false;
		while (true)
		{
			try
			{
				if (!enumerator.MoveNext())
				{
					break;
				}
			}
			catch (Exception ex) when (any && SkippableFailure.IsSkippable(ex))
			{
				skipped.Add(new SkippedItem(archivePath, null, ListingEntries, ex.Message), ex);
				break;
			}
			any = true;
			yield return enumerator.Current;
		}
	}

	/// <summary>
	/// Writes an entry to a file. No part of the file is left behind when the entry is damaged.
	/// </summary>
	public static void WriteFile(IArchiveEntry entry, string path, FileSystem fileSystem)
	{
		try
		{
			using Stream stream = fileSystem.File.Create(path);
			entry.WriteTo(stream);
		}
		catch
		{
			if (fileSystem.File.Exists(path))
			{
				fileSystem.File.Delete(path);
			}
			throw;
		}
	}
}
