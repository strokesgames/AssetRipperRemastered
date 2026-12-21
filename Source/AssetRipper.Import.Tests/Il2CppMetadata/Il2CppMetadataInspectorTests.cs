using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using System.Buffers.Binary;
using Cpp2IlMetadata = LibCpp2IL.Metadata.Il2CppMetadata;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

/// <summary>
/// Tests for <see cref="Il2CppMetadataInspector"/>, which explains from the header of <c>global-metadata.dat</c> why Cpp2IL cannot read it.
/// </summary>
internal class Il2CppMetadataInspectorTests
{
	private const string FileName = "global-metadata.dat";

	[Test]
	[Arguments(24)]
	[Arguments(27)]
	[Arguments(29)]
	[Arguments(31)]
	[Arguments(38)]
	[Arguments(39)]
	public async Task CompleteHeaderIsReadable(int version)
	{
		Il2CppMetadataDiagnosis diagnosis = Inspect(SyntheticMetadata.Create(version));

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Readable);
			await Assert.That(diagnosis.IsReadable).IsTrue();
			await Assert.That(diagnosis.Version).IsEqualTo(version);
			await Assert.That(diagnosis.Problem).IsNull();
			await Assert.That(diagnosis.Message).IsNull();
		}
	}

	[Test]
	public async Task FileWithoutTheSignatureIsEncryptedOrObfuscated()
	{
		byte[] file = SyntheticMetadata.CreateEncrypted(8192);
		string start = $"{file[0]:X2} {file[1]:X2} {file[2]:X2} {file[3]:X2}";
		Il2CppMetadataDiagnosis diagnosis = Inspect(file);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.EncryptedOrObfuscated);
			await Assert.That(diagnosis.Version).IsNull();
			await Assert.That(diagnosis.Message).IsEqualTo(
				$"IL2CPP metadata is encrypted or obfuscated: global-metadata.dat starts with {start} instead of IL2CPP's signature AF 1B B1 FA. {Il2CppMetadataDiagnosis.Consequence}");
		}
	}

	[Test]
	public async Task SignatureInTheWrongByteOrderIsNotIl2Cpp()
	{
		byte[] file = SyntheticMetadata.Create(31);
		BinaryPrimitives.WriteUInt32BigEndian(file, Il2CppMetadataInspector.Signature);

		await Assert.That(Inspect(file).Status).IsEqualTo(Il2CppMetadataStatus.EncryptedOrObfuscated);
	}

	[Test]
	[Arguments(-1)]
	[Arguments(0)]
	[Arguments(22)]
	[Arguments(109)]
	[Arguments(110)]
	[Arguments(111)]
	[Arguments(113)]
	[Arguments(int.MaxValue)]
	public async Task VersionOutsideTheRangeCpp2IlReadsIsUnsupported(int version)
	{
		byte[] file = SyntheticMetadata.Create(31);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), version);
		Il2CppMetadataDiagnosis diagnosis = Inspect(file);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.UnsupportedVersion);
			await Assert.That(diagnosis.Version).IsEqualTo(version);
			await Assert.That(diagnosis.Problem).IsEqualTo(
				$"IL2CPP metadata version {version} is not supported: global-metadata.dat has IL2CPP's signature, but Cpp2IL reads versions 23 to 108 and 112 only.");
		}
	}

	[Test]
	[Arguments(0)]
	[Arguments(3)]
	[Arguments(6)]
	[Arguments(10)]
	public async Task FileTooShortForAHeaderIsTruncated(int length)
	{
		Il2CppMetadataDiagnosis diagnosis = Inspect(SyntheticMetadata.Create(31)[..length]);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Truncated);
			await Assert.That(diagnosis.Problem).IsEqualTo($"IL2CPP metadata is truncated: global-metadata.dat is {length} bytes long, too short to hold an IL2CPP header.");
		}
	}

	[Test]
	public async Task FileCutInsideItsHeaderIsTruncated()
	{
		Il2CppMetadataDiagnosis diagnosis = Inspect(SyntheticMetadata.Create(31)[..100]);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Truncated);
			await Assert.That(diagnosis.Version).IsEqualTo(31);
			await Assert.That(diagnosis.Problem).Contains("is 100 bytes long, but its version 31 header alone takes 256 bytes");
		}
	}

	[Test]
	[Arguments(31)]
	[Arguments(39)]
	public async Task FileCutShortOfItsSectionsIsTruncated(int version)
	{
		byte[] complete = SyntheticMetadata.Create(version);
		Il2CppMetadataDiagnosis diagnosis = Inspect(complete[..^1]);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Truncated);
			await Assert.That(diagnosis.Version).IsEqualTo(version);
			await Assert.That(diagnosis.Problem).Contains($"is {complete.Length - 1} bytes long, but its header describes {complete.Length} bytes");
		}
	}

	[Test]
	public async Task Version31HeaderLabeledVersion39IsMalformed()
	{
		// Version 39 describes each section with three numbers, so a 256-byte table of pairs does not fit it.
		byte[] file = SyntheticMetadata.Create(31);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 39);
		Il2CppMetadataDiagnosis diagnosis = Inspect(file);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Malformed);
			await Assert.That(diagnosis.Problem).Contains("a header size of 256 bytes, which does not fit that version's layout");
		}
	}

	[Test]
	public async Task NegativeSectionSizeIsMalformed()
	{
		byte[] file = SyntheticMetadata.Create(31);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), -1);
		Il2CppMetadataDiagnosis diagnosis = Inspect(file);

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Malformed);
			await Assert.That(diagnosis.Problem).Contains("negative offset or size");
		}
	}

	[Test]
	public async Task HeaderShorterThanTheFileStartIsRejected()
	{
		byte[] file = SyntheticMetadata.Create(31);

		await Assert.That(() => Il2CppMetadataInspector.Inspect(file.AsSpan(0, 100), file.Length, FileName)).Throws<ArgumentException>();
	}

	[Test]
	[Arguments(31)]
	[Arguments(39)]
	public async Task LargeFileIsInspectedFromItsFirstBytes(int version)
	{
		// The header is read from the start of the file and the sections are checked against the length of the whole file.
		byte[] complete = SyntheticMetadata.Create(version, 1024);
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/data");
		fileSystem.File.WriteAllBytes("/data/complete.dat", complete);
		fileSystem.File.WriteAllBytes("/data/cut.dat", complete.AsSpan(0, complete.Length - 1));

		Il2CppMetadataDiagnosis whole = Il2CppMetadataInspector.Inspect(fileSystem, "/data/complete.dat");
		Il2CppMetadataDiagnosis cut = Il2CppMetadataInspector.Inspect(fileSystem, "/data/cut.dat");

		using (Assert.Multiple())
		{
			await Assert.That(complete.Length).IsGreaterThan(Il2CppMetadataInspector.MaximumHeaderSize);
			await Assert.That(whole.Status).IsEqualTo(Il2CppMetadataStatus.Readable);
			await Assert.That(cut.Status).IsEqualTo(Il2CppMetadataStatus.Truncated);
			await Assert.That(cut.Problem).Contains($"cut.dat is {complete.Length - 1} bytes long, but its header describes {complete.Length} bytes");
		}
	}

	[Test]
	public async Task FileThatCannotBeOpenedIsInaccessible()
	{
		Il2CppMetadataDiagnosis diagnosis = Il2CppMetadataInspector.Inspect(new VirtualFileSystem(), "/nowhere/global-metadata.dat");

		using (Assert.Multiple())
		{
			await Assert.That(diagnosis.Status).IsEqualTo(Il2CppMetadataStatus.Inaccessible);
			await Assert.That(diagnosis.Problem).StartsWith("IL2CPP metadata could not be read: global-metadata.dat could not be opened (");
		}
	}

	[Test]
	[Arguments(22)]
	[Arguments(23)]
	[Arguments(31)]
	[Arguments(39)]
	[Arguments(108)]
	[Arguments(112)]
	[Arguments(113)]
	[NotInParallel(nameof(Cpp2IlMetadata))]
	public async Task UnsupportedVersionsAreTheOnesCpp2IlRejects(int version)
	{
		byte[] file = new byte[Il2CppMetadataInspector.MaximumHeaderSize];
		BinaryPrimitives.WriteUInt32LittleEndian(file, Il2CppMetadataInspector.Signature);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), version);

		bool rejectedByCpp2Il = ReadWithCpp2Il(file)?.Contains("Unsupported metadata version", StringComparison.Ordinal) == true;

		await Assert.That(Inspect(file).Status == Il2CppMetadataStatus.UnsupportedVersion).IsEqualTo(rejectedByCpp2Il);
	}

	[Test]
	[NotInParallel(nameof(Cpp2IlMetadata))]
	public async Task MissingSignatureIsWhatCpp2IlRejects()
	{
		byte[] encrypted = SyntheticMetadata.CreateEncrypted(Il2CppMetadataInspector.MaximumHeaderSize);
		byte[] plain = SyntheticMetadata.Create(31);

		using (Assert.Multiple())
		{
			await Assert.That(Cpp2IlMetadata.HasMetadataHeader(encrypted)).IsFalse();
			await Assert.That(ReadWithCpp2Il(encrypted)).Contains("magic number check failed");
			await Assert.That(Inspect(encrypted).Status).IsEqualTo(Il2CppMetadataStatus.EncryptedOrObfuscated);
			await Assert.That(Cpp2IlMetadata.HasMetadataHeader(plain)).IsTrue();
			await Assert.That(Inspect(plain).Status).IsNotEqualTo(Il2CppMetadataStatus.EncryptedOrObfuscated);
		}
	}

	[Test]
	public async Task EncryptedMetadataOfAWindowsGameIsDiagnosed()
	{
		PlatformGameStructure platform = Detect(SyntheticMetadata.CreateWindowsGame(SyntheticMetadata.CreateEncrypted(8192)));
		Il2CppMetadataDiagnosis? diagnosis = Il2CppMetadataInspector.Diagnose(platform);

		using (Assert.Multiple())
		{
			await Assert.That(platform.Backend).IsEqualTo(ScriptingBackend.IL2Cpp);
			await Assert.That(diagnosis?.Status).IsEqualTo(Il2CppMetadataStatus.EncryptedOrObfuscated);
		}
	}

	[Test]
	public async Task ReadableMetadataOfAWindowsGameIsDiagnosedAsReadable()
	{
		PlatformGameStructure platform = Detect(SyntheticMetadata.CreateWindowsGame(SyntheticMetadata.Create(31)));

		await Assert.That(Il2CppMetadataInspector.Diagnose(platform)?.Status).IsEqualTo(Il2CppMetadataStatus.Readable);
	}

	[Test]
	public async Task MissingMetadataNextToTheBinaryIsDiagnosed()
	{
		PlatformGameStructure platform = Detect(SyntheticMetadata.CreateWindowsGame(null));
		Il2CppMetadataDiagnosis? diagnosis = Il2CppMetadataInspector.Diagnose(platform);

		using (Assert.Multiple())
		{
			// Without the metadata the game is not recognized as IL2CPP at all, and nothing else says why.
			await Assert.That(platform.Backend).IsEqualTo(ScriptingBackend.Unknown);
			await Assert.That(diagnosis?.Status).IsEqualTo(Il2CppMetadataStatus.Missing);
			await Assert.That(diagnosis?.Problem).IsEqualTo(
				$"IL2CPP metadata is missing: GameAssembly.dll is present, but '{platform.Il2CppMetaDataPath}' does not exist. The file may have been renamed, moved, or embedded in the binary by a protector.");
		}
	}

	[Test]
	public async Task GameWithoutAnIl2CppBinaryHasNoDiagnosis()
	{
		PlatformGameStructure platform = Detect(SyntheticMetadata.CreateWindowsMonoGame());

		using (Assert.Multiple())
		{
			await Assert.That(platform.Backend).IsEqualTo(ScriptingBackend.Mono);
			await Assert.That(Il2CppMetadataInspector.Diagnose(platform)).IsNull();
			await Assert.That(Il2CppMetadataInspector.Diagnose(null)).IsNull();
		}
	}

	[Test]
	[Arguments(false, false, ScriptingBackend.IL2Cpp, true)]
	[Arguments(false, false, ScriptingBackend.Unknown, true)]
	[Arguments(true, false, ScriptingBackend.IL2Cpp, false)]
	[Arguments(false, true, ScriptingBackend.IL2Cpp, false)]
	[Arguments(false, true, ScriptingBackend.Unknown, false)]
	[Arguments(false, false, ScriptingBackend.Mono, false)]
	[Arguments(false, false, ScriptingBackend.CoreClr, false)]
	public async Task OnlyMissingScriptsOfAnIl2CppOrUnknownGameWithScriptImportOnAreExplained(bool scriptsLoaded, bool scriptImportDisabled, ScriptingBackend backend, bool expected)
	{
		await Assert.That(Il2CppMetadataInspector.ShouldExplainMissingScripts(scriptsLoaded, scriptImportDisabled, backend)).IsEqualTo(expected);
	}

	private static Il2CppMetadataDiagnosis Inspect(byte[] file)
	{
		return Il2CppMetadataInspector.Inspect(file, file.Length, FileName);
	}

	private static PlatformGameStructure Detect(VirtualFileSystem fileSystem)
	{
		PlatformChecker.CheckPlatform([SyntheticMetadata.GameRoot], fileSystem, out PlatformGameStructure? platform, out _);
		return platform ?? throw new InvalidOperationException("The test game was not recognized.");
	}

	private static string? ReadWithCpp2Il(byte[] file)
	{
		try
		{
			Cpp2IlMetadata.ReadFrom(file, new UnityVersion(6000, 0, 0));
			return null;
		}
		catch (Exception ex)
		{
			return ex.Message;
		}
	}
}
