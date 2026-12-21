using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using System.Buffers.Binary;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Explains, from the header of <c>global-metadata.dat</c>, why Cpp2IL cannot read a game's IL2CPP metadata.
/// </summary>
/// <remarks>
/// Cpp2IL reports an unreadable file with a generic exception, such as a failed magic number check, and the game then loads
/// with no scripts. The header shows the usual causes: a missing file, encryption or obfuscation (no IL2CPP signature),
/// a version Cpp2IL does not read, and a file that was cut short. Only the header and the file length are read, and nothing
/// here changes how the game loads.
/// </remarks>
public static class Il2CppMetadataInspector
{
	/// <summary>
	/// The first four bytes of every IL2CPP metadata file, read as a little-endian integer (the bytes AF 1B B1 FA).
	/// </summary>
	public const uint Signature = 0xFAB11BAF;

	/// <summary>
	/// The oldest metadata version Cpp2IL reads.
	/// </summary>
	public const int MinimumSupportedVersion = 23;

	/// <summary>
	/// The newest metadata version Cpp2IL reads.
	/// </summary>
	public const int MaximumSupportedVersion = 112;

	/// <summary>
	/// The newest version before the gap that ends at <see cref="MaximumSupportedVersion"/>.
	/// </summary>
	/// <remarks>
	/// Cpp2IL's header check accepts versions 109 to 111, but it has no layout for them, so reading the tables fails.
	/// They only occur in alpha and beta releases of Unity 6000.7.
	/// </remarks>
	public const int LastContiguousSupportedVersion = 108;

	/// <summary>
	/// The number of bytes this inspector reads from the start of the file.
	/// </summary>
	/// <remarks>
	/// The header is 256 bytes in version 31 and 380 bytes in version 39, so a header that claims to be larger than this is not one.
	/// </remarks>
	public const int MaximumHeaderSize = 4096;

	/// <summary>
	/// The first version whose header describes each section with an offset, a size and a count; older versions use an offset and a size.
	/// </summary>
	/// <remarks>
	/// This is where Cpp2IL also changes how it reads the header.
	/// </remarks>
	private const int FirstVersionWithSectionCounts = 38;

	/// <summary>
	/// The signature and the version, which precede the section table.
	/// </summary>
	private const int PrefixSize = 8;

	/// <summary>
	/// Whether the IL2CPP metadata may explain why a game loaded no scripts, so that it is worth inspecting.
	/// </summary>
	/// <param name="scriptsLoaded">Whether the assembly manager has a scripting backend.</param>
	/// <param name="scriptImportDisabled">Whether the settings turn script import off.</param>
	/// <param name="backend">The scripting backend the game was detected with.</param>
	/// <returns>
	/// <see langword="true"/> when no scripts were loaded although script import is on, and the game is IL2CPP or its backend is unknown.
	/// </returns>
	/// <remarks>
	/// A game whose script import is turned off loads no scripts on purpose, and a Mono or CoreCLR game has no IL2CPP metadata
	/// to blame. The warning at load time and the script recovery report both use this check, so they never disagree.
	/// </remarks>
	public static bool ShouldExplainMissingScripts(bool scriptsLoaded, bool scriptImportDisabled, ScriptingBackend backend)
	{
		return !scriptsLoaded && !scriptImportDisabled && backend is (ScriptingBackend.IL2Cpp or ScriptingBackend.Unknown);
	}

	/// <summary>
	/// Inspects the IL2CPP metadata of a game and logs a warning that explains the problem, if its header shows one.
	/// </summary>
	/// <param name="structure">The game's platform structure, or <see langword="null"/>.</param>
	/// <returns>The diagnosis, or <see langword="null"/> when the game has no IL2CPP binary or the inspection failed.</returns>
	public static Il2CppMetadataDiagnosis? ReportProblem(PlatformGameStructure? structure)
	{
		Il2CppMetadataDiagnosis? diagnosis = Diagnose(structure);
		if (diagnosis?.Message is { } message)
		{
			Logger.Warning(LogCategory.Import, message);
		}
		return diagnosis;
	}

	/// <summary>
	/// Inspects the IL2CPP metadata of a game.
	/// </summary>
	/// <param name="structure">The game's platform structure, or <see langword="null"/>.</param>
	/// <returns>
	/// The diagnosis, or <see langword="null"/> when the game has no IL2CPP binary, so there is no metadata to expect,
	/// or when the inspection itself failed, which is logged.
	/// </returns>
	public static Il2CppMetadataDiagnosis? Diagnose(PlatformGameStructure? structure)
	{
		try
		{
			return DiagnoseStructure(structure);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// The explanation is optional, so a failure here must stop neither the load nor the export.
			Logger.Error(LogCategory.Import, "The IL2CPP metadata could not be inspected.", ex);
			return null;
		}
	}

	private static Il2CppMetadataDiagnosis? DiagnoseStructure(PlatformGameStructure? structure)
	{
		if (structure?.Il2CppGameAssemblyPath is not { Length: > 0 } binaryPath)
		{
			return null;
		}
		FileSystem fileSystem = structure.FileSystem;
		if (!fileSystem.File.Exists(binaryPath))
		{
			return null;
		}
		string binaryName = fileSystem.Path.GetFileName(binaryPath);
		string? metadataPath = structure.Il2CppMetaDataPath;
		if (string.IsNullOrEmpty(metadataPath))
		{
			return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.Missing, null,
				$"IL2CPP metadata is missing: {binaryName} is present, but this platform has no known location for global-metadata.dat.");
		}
		if (!fileSystem.File.Exists(metadataPath))
		{
			return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.Missing, null,
				$"IL2CPP metadata is missing: {binaryName} is present, but '{metadataPath}' does not exist. The file may have been renamed, moved, or embedded in the binary by a protector.");
		}
		return Inspect(fileSystem, metadataPath);
	}

	/// <summary>
	/// Inspects a metadata file.
	/// </summary>
	/// <param name="fileSystem">The file system that holds the file.</param>
	/// <param name="path">The path of the file.</param>
	/// <returns>The diagnosis. A file that cannot be opened is <see cref="Il2CppMetadataStatus.Inaccessible"/>.</returns>
	public static Il2CppMetadataDiagnosis Inspect(FileSystem fileSystem, string path)
	{
		string fileName = fileSystem.Path.GetFileName(path);
		try
		{
			using Stream stream = fileSystem.File.OpenRead(path);
			// The streams of a virtual file system share one position, so the read must not rely on a fresh stream.
			stream.Position = 0;
			long length = stream.Length;
			byte[] header = new byte[(int)Math.Min(length, MaximumHeaderSize)];
			stream.ReadExactly(header);
			return Inspect(header, length, fileName);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.Inaccessible, null,
				$"IL2CPP metadata could not be read: {fileName} could not be opened ({ex.Message}).");
		}
	}

	/// <summary>
	/// Inspects the start of a metadata file.
	/// </summary>
	/// <param name="header">The first bytes of the file: all of it, or at least its first <see cref="MaximumHeaderSize"/> bytes.</param>
	/// <param name="length">The length of the whole file.</param>
	/// <param name="fileName">The file name used in the explanation.</param>
	/// <returns>The diagnosis.</returns>
	public static Il2CppMetadataDiagnosis Inspect(ReadOnlySpan<byte> header, long length, string fileName)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(length);
		if (header.Length < Math.Min(length, MaximumHeaderSize))
		{
			throw new ArgumentException($"The header must hold the first {MaximumHeaderSize} bytes of the file, or all of a shorter file.", nameof(header));
		}

		if (length < sizeof(uint))
		{
			return Truncated(null, $"{fileName} is {length} bytes long, too short to hold an IL2CPP header.");
		}
		uint signature = BinaryPrimitives.ReadUInt32LittleEndian(header);
		if (signature != Signature)
		{
			return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.EncryptedOrObfuscated, null,
				$"IL2CPP metadata is encrypted or obfuscated: {fileName} starts with {FormatBytes(header[..sizeof(uint)])} instead of IL2CPP's signature AF 1B B1 FA.");
		}
		if (length < PrefixSize)
		{
			return Truncated(null, $"{fileName} is {length} bytes long, too short to hold an IL2CPP header.");
		}

		int version = BinaryPrimitives.ReadInt32LittleEndian(header[sizeof(uint)..]);
		if (!IsSupported(version))
		{
			return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.UnsupportedVersion, version,
				$"IL2CPP metadata version {version} is not supported: {fileName} has IL2CPP's signature, but Cpp2IL reads versions {MinimumSupportedVersion} to {LastContiguousSupportedVersion} and {MaximumSupportedVersion} only.");
		}
		if (length < PrefixSize + sizeof(int))
		{
			return Truncated(version, $"{fileName} is {length} bytes long, too short to hold an IL2CPP header.");
		}

		// The section table follows the version. The first section starts right after the table, so its offset is the header size.
		int stride = version >= FirstVersionWithSectionCounts ? 3 * sizeof(int) : 2 * sizeof(int);
		int headerSize = BinaryPrimitives.ReadInt32LittleEndian(header[PrefixSize..]);
		if (headerSize > length)
		{
			return Truncated(version, $"{fileName} is {length} bytes long, but its version {version} header alone takes {headerSize} bytes. The file is incomplete, or its header was modified.");
		}
		if (headerSize < PrefixSize + stride || headerSize > MaximumHeaderSize || (headerSize - PrefixSize) % stride != 0)
		{
			return Malformed(version, $"{fileName} has IL2CPP's signature and version {version}, but a header size of {headerSize} bytes, which does not fit that version's layout.");
		}

		long end = headerSize;
		for (int position = PrefixSize; position < headerSize; position += stride)
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian(header[position..]);
			int size = BinaryPrimitives.ReadInt32LittleEndian(header[(position + sizeof(int))..]);
			if (offset < 0 || size < 0)
			{
				return Malformed(version, $"{fileName} has IL2CPP's signature and version {version}, but its section table has a negative offset or size.");
			}
			end = Math.Max(end, (long)offset + size);
		}
		if (end > length)
		{
			return Truncated(version, $"{fileName} is {length} bytes long, but its header describes {end} bytes. The file is incomplete, or its header was modified.");
		}
		return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.Readable, version, null);
	}

	private static bool IsSupported(int version)
	{
		return version is (>= MinimumSupportedVersion and <= LastContiguousSupportedVersion) or MaximumSupportedVersion;
	}

	private static Il2CppMetadataDiagnosis Truncated(int? version, string detail)
	{
		return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.Truncated, version, $"IL2CPP metadata is truncated: {detail}");
	}

	private static Il2CppMetadataDiagnosis Malformed(int version, string detail)
	{
		return new Il2CppMetadataDiagnosis(Il2CppMetadataStatus.Malformed, version, $"IL2CPP metadata is damaged or was modified: {detail}");
	}

	private static string FormatBytes(ReadOnlySpan<byte> bytes)
	{
		return string.Join(' ', Convert.ToHexString(bytes).Chunk(2).Select(pair => new string(pair)));
	}
}
