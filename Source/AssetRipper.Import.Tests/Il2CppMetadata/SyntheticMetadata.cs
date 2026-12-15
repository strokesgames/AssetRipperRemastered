using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using System.Buffers.Binary;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

/// <summary>
/// Builds IL2CPP metadata headers and game folders for the metadata inspector tests.
/// </summary>
/// <remarks>
/// The headers follow the layouts of real metadata: 31 sections after the signature and the version, described by an offset and
/// a size before version 38 (a 256-byte header in version 31) and by an offset, a size and a count from version 38 on
/// (a 380-byte header in version 39). The sections are contiguous and end at the end of the file.
/// </remarks>
internal static class SyntheticMetadata
{
	public const int SectionCount = 31;
	public const int SectionSize = 16;
	public const string GameRoot = "/game";
	public const string MetadataPath = "/game/Game_Data/il2cpp_data/Metadata/global-metadata.dat";

	/// <summary>
	/// Creates a complete metadata file whose header Cpp2IL accepts.
	/// </summary>
	/// <param name="version">The metadata version.</param>
	/// <param name="sectionSize">The size of every section in bytes.</param>
	public static byte[] Create(int version, int sectionSize = SectionSize)
	{
		int stride = GetStride(version);
		int headerSize = 8 + SectionCount * stride;
		byte[] bytes = new byte[headerSize + SectionCount * sectionSize];
		BinaryPrimitives.WriteUInt32LittleEndian(bytes, Il2CppMetadataInspector.Signature);
		BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), version);
		for (int i = 0; i < SectionCount; i++)
		{
			int position = 8 + i * stride;
			BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(position), headerSize + i * sectionSize);
			BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(position + 4), sectionSize);
			if (stride == 12)
			{
				BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(position + 8), sectionSize / 4);
			}
		}
		return bytes;
	}

	/// <summary>
	/// The size of one section table entry for the version.
	/// </summary>
	public static int GetStride(int version)
	{
		return version >= 38 ? 12 : 8;
	}

	/// <summary>
	/// Creates bytes that look like encrypted metadata: the same every time, and without IL2CPP's signature.
	/// </summary>
	public static byte[] CreateEncrypted(int length)
	{
		byte[] bytes = new byte[length];
		new Random(16).NextBytes(bytes);
		bytes[0] = 0xDB;
		return bytes;
	}

	/// <summary>
	/// Creates the folder of a Windows IL2CPP game with no assets.
	/// </summary>
	/// <param name="metadata">The contents of <c>global-metadata.dat</c>, or <see langword="null"/> to leave the file out.</param>
	public static VirtualFileSystem CreateWindowsGame(byte[]? metadata)
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/game/Game_Data/il2cpp_data/Metadata");
		fileSystem.File.WriteAllBytes("/game/Game.exe", [0]);
		fileSystem.File.WriteAllBytes("/game/UnityPlayer.dll", [0]);
		fileSystem.File.WriteAllBytes("/game/GameAssembly.dll", [0]);
		if (metadata is not null)
		{
			fileSystem.File.WriteAllBytes(MetadataPath, metadata);
		}
		return fileSystem;
	}

	/// <summary>
	/// Creates the folder of a Windows Mono game with no assets, whose only assembly loads.
	/// </summary>
	public static VirtualFileSystem CreateWindowsMonoGame()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/game/Game_Data/Managed");
		fileSystem.File.WriteAllBytes("/game/Game.exe", [0]);
		fileSystem.File.WriteAllBytes("/game/UnityPlayer.dll", [0]);
		fileSystem.File.WriteAllBytes("/game/Game_Data/Managed/Assembly-CSharp.dll", CreateAssembly());
		return fileSystem;
	}

	/// <summary>
	/// Creates the folder of a Windows Mono game with no assets whose scripts fail to load, next to a stray IL2CPP binary.
	/// </summary>
	/// <remarks>
	/// Assembly-CSharp.dll is a managed assembly whose metadata signature was overwritten, so reading it throws and the game
	/// loads with no scripts. GameAssembly.dll without <c>global-metadata.dat</c> reads as missing metadata, so the Mono
	/// scripting backend is the only reason not to blame the metadata.
	/// </remarks>
	public static VirtualFileSystem CreateBrokenWindowsMonoGameWithIl2CppBinary()
	{
		VirtualFileSystem fileSystem = CreateWindowsMonoGame();
		fileSystem.File.WriteAllBytes("/game/Game_Data/Managed/Assembly-CSharp.dll", CreateUnreadableAssembly());
		fileSystem.File.WriteAllBytes("/game/GameAssembly.dll", [0]);
		return fileSystem;
	}

	/// <summary>
	/// Creates a managed assembly that loads.
	/// </summary>
	/// <remarks>
	/// The bytes are a copy, because the reference assembly's array is shared with the Mono manager, which loads it as mscorlib.
	/// </remarks>
	private static byte[] CreateAssembly()
	{
		return [.. Basic.Reference.Assemblies.Net110.ReferenceInfos.SystemRuntime.ImageBytes];
	}

	/// <summary>
	/// Creates a file that is recognized as a managed assembly, but whose metadata cannot be read.
	/// </summary>
	private static byte[] CreateUnreadableAssembly()
	{
		byte[] bytes = CreateAssembly();
		ReadOnlySpan<byte> metadataSignature = "BSJB"u8;
		int replaced = 0;
		for (int index = bytes.AsSpan().IndexOf(metadataSignature); index >= 0; index = bytes.AsSpan().IndexOf(metadataSignature))
		{
			"XXXX"u8.CopyTo(bytes.AsSpan(index));
			replaced++;
		}
		if (replaced == 0)
		{
			throw new InvalidOperationException("The reference assembly has no metadata signature to overwrite.");
		}
		return bytes;
	}
}
