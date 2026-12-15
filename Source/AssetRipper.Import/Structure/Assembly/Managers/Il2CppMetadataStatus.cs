namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// What the header of an IL2CPP <c>global-metadata.dat</c> file shows about whether Cpp2IL can read it.
/// </summary>
public enum Il2CppMetadataStatus
{
	/// <summary>
	/// The file has IL2CPP's signature, a version Cpp2IL reads, and a section table that fits inside the file.
	/// </summary>
	/// <remarks>
	/// Only the header is checked, so the contents can still be unreadable, for example when only the strings are encrypted.
	/// </remarks>
	Readable,
	/// <summary>
	/// The IL2CPP binary exists, but the metadata file does not.
	/// </summary>
	Missing,
	/// <summary>
	/// The file exists, but could not be opened or read.
	/// </summary>
	Inaccessible,
	/// <summary>
	/// The file is shorter than its header, or shorter than the sections its header describes.
	/// </summary>
	Truncated,
	/// <summary>
	/// The file does not start with IL2CPP's signature, which is what encrypted or obfuscated metadata looks like.
	/// </summary>
	EncryptedOrObfuscated,
	/// <summary>
	/// The file has IL2CPP's signature, but a version outside the range Cpp2IL reads.
	/// </summary>
	UnsupportedVersion,
	/// <summary>
	/// The file has IL2CPP's signature and a supported version, but its section table is inconsistent.
	/// </summary>
	Malformed,
}
