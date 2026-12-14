using System.Text.Json;
using ZstdSharp;
using ZstdSharp.Unsafe;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Reads and writes the compressed form of the embedded package script index.
/// </summary>
/// <remarks>
/// The index is stored as Zstandard (level 19, 8 MiB window, with a content checksum). It is about a quarter of the
/// size of the same JSON stored as gzip, which keeps the published executable smaller. Zstandard is already
/// part of the application through bundle decompression, so no library is added.
/// </remarks>
public static class PackageScriptIndexCompression
{
	/// <summary>
	/// The manifest resource name of the embedded index in this assembly.
	/// </summary>
	public const string EmbeddedResourceName = "AssetRipper.Export.UnityProjects.ScriptRecovery.Packages.PackageScriptIndex.json.zst";

	/// <summary>
	/// The Zstandard compression level used for the index.
	/// </summary>
	public const int CompressionLevel = 19;

	/// <summary>
	/// The base-2 logarithm of the Zstandard window size. It bounds the memory needed to decompress the index.
	/// </summary>
	public const int WindowLog = 23;

	/// <summary>
	/// Creates a stream that compresses everything written to it into <paramref name="destination"/>.
	/// </summary>
	/// <remarks>
	/// The frame is completed when the returned stream is disposed. <paramref name="destination"/> is left open.
	/// </remarks>
	public static Stream CreateCompressionStream(Stream destination)
	{
		CompressionStream stream = new(destination, CompressionLevel, 0, true);
		stream.SetParameter(ZSTD_cParameter.ZSTD_c_windowLog, WindowLog);
		stream.SetParameter(ZSTD_cParameter.ZSTD_c_checksumFlag, 1);
		return stream;
	}

	/// <summary>
	/// Reads an index from Zstandard-compressed JSON.
	/// </summary>
	/// <returns>The index, or null if the JSON is the literal null.</returns>
	public static PackageScriptIndexFile? Read(Stream source)
	{
		using DecompressionStream decompressed = new(source, 0, true, true);
		return JsonSerializer.Deserialize(decompressed, PackageScriptJsonContext.Default.PackageScriptIndexFile);
	}

	/// <summary>
	/// Reads the index embedded in this assembly.
	/// </summary>
	/// <returns>The index, or null if the resource is missing.</returns>
	public static PackageScriptIndexFile? ReadEmbedded()
	{
		using Stream? stream = typeof(PackageScriptIndexCompression).Assembly.GetManifestResourceStream(EmbeddedResourceName);
		return stream is null ? null : Read(stream);
	}
}
