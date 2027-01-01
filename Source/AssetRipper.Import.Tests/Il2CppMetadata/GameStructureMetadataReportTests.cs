using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

/// <summary>
/// Tests that loading a game explains why its IL2CPP scripts did not load, when the metadata header shows why.
/// </summary>
/// <remarks>
/// The test games have no assets and a fake binary, so IL2CPP initialization always fails; the explanation must come from
/// the metadata alone and must not appear when the metadata is fine.
/// </remarks>
// The tests register a logger with the static Logger, so they run alone.
[NotInParallel]
internal class GameStructureMetadataReportTests
{
	private const string MetadataWarningStart = "IL2CPP metadata ";

	[Test]
	public async Task EncryptedMetadataIsExplainedAfterTheLoadFails()
	{
		List<(LogType Type, string Message)> log = Load(SyntheticMetadata.CreateWindowsGame(SyntheticMetadata.CreateEncrypted(8192)), new CoreConfiguration(), out bool scriptsLoaded);
		int failure = log.FindIndex(entry => entry.Message.StartsWith("Could not initialize assembly manager", StringComparison.Ordinal));
		int explanation = log.FindIndex(entry => entry.Type == LogType.Warning && entry.Message.StartsWith("IL2CPP metadata is encrypted or obfuscated: global-metadata.dat starts with DB ", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(scriptsLoaded).IsFalse();
			await Assert.That(failure).IsGreaterThanOrEqualTo(0);
			await Assert.That(explanation).IsGreaterThan(failure);
			await Assert.That(log[explanation].Message).EndsWith(Il2CppMetadataDiagnosis.Consequence);
		}
	}

	[Test]
	public async Task MissingMetadataIsExplained()
	{
		List<(LogType Type, string Message)> log = Load(SyntheticMetadata.CreateWindowsGame(null), new CoreConfiguration(), out bool scriptsLoaded);

		using (Assert.Multiple())
		{
			await Assert.That(scriptsLoaded).IsFalse();
			await Assert.That(log.Count(entry => entry.Type == LogType.Warning && entry.Message.StartsWith("IL2CPP metadata is missing: GameAssembly.dll is present", StringComparison.Ordinal))).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ReadableMetadataIsNotBlamed()
	{
		List<(LogType Type, string Message)> log = Load(SyntheticMetadata.CreateWindowsGame(SyntheticMetadata.Create(31)), new CoreConfiguration(), out bool scriptsLoaded);

		using (Assert.Multiple())
		{
			await Assert.That(scriptsLoaded).IsFalse();
			await Assert.That(log.Any(entry => entry.Message.StartsWith("Could not initialize assembly manager", StringComparison.Ordinal))).IsTrue();
			await Assert.That(log.Any(entry => entry.Message.StartsWith(MetadataWarningStart, StringComparison.Ordinal))).IsFalse();
		}
	}

	[Test]
	public async Task MonoGameWhoseScriptsLoadGetsNoWarning()
	{
		List<(LogType Type, string Message)> log = Load(SyntheticMetadata.CreateWindowsMonoGame(), new CoreConfiguration(), out bool scriptsLoaded);

		using (Assert.Multiple())
		{
			await Assert.That(scriptsLoaded).IsTrue();
			await Assert.That(log.Any(entry => entry.Message.StartsWith(MetadataWarningStart, StringComparison.Ordinal))).IsFalse();
		}
	}

	/// <summary>
	/// The damaged assembly is named, and the scripts of the others are still loaded.
	/// </summary>
	[Test]
	public async Task MonoGameWithADamagedAssemblyIsNotBlamedOnIl2CppMetadata()
	{
		VirtualFileSystem fileSystem = SyntheticMetadata.CreateBrokenWindowsMonoGameWithIl2CppBinary();
		PlatformChecker.CheckPlatform([SyntheticMetadata.GameRoot], fileSystem, out PlatformGameStructure? platform, out _);
		List<(LogType Type, string Message)> log = Load(fileSystem, new CoreConfiguration(), out bool scriptsLoaded);

		using (Assert.Multiple())
		{
			// The inspector alone would report the stray binary's metadata as missing.
			await Assert.That(Il2CppMetadataInspector.Diagnose(platform)?.Status).IsEqualTo(Il2CppMetadataStatus.Missing);
			await Assert.That(log.Any(entry => entry.Message == "Files use the 'Mono' scripting backend.")).IsTrue();
			await Assert.That(log.Any(entry => entry.Type == LogType.Error && entry.Message.StartsWith("Assembly 'Assembly-CSharp' could not be loaded", StringComparison.Ordinal))).IsTrue();
			await Assert.That(scriptsLoaded).IsTrue();
			await Assert.That(log.Any(entry => entry.Message.StartsWith(MetadataWarningStart, StringComparison.Ordinal))).IsFalse();
		}
	}

	[Test]
	public async Task DisabledScriptImportIsNotExplained()
	{
		CoreConfiguration configuration = new();
		configuration.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level0;
		List<(LogType Type, string Message)> log = Load(SyntheticMetadata.CreateWindowsGame(SyntheticMetadata.CreateEncrypted(8192)), configuration, out _);

		await Assert.That(log.Any(entry => entry.Message.StartsWith(MetadataWarningStart, StringComparison.Ordinal))).IsFalse();
	}

	private static List<(LogType Type, string Message)> Load(VirtualFileSystem fileSystem, CoreConfiguration configuration, out bool scriptsLoaded)
	{
		CapturingLogger logger = new();
		Logger.Add(logger);
		try
		{
			using GameStructure gameStructure = GameStructure.Load([SyntheticMetadata.GameRoot], fileSystem, configuration);
			scriptsLoaded = gameStructure.AssemblyManager.IsSet;
		}
		finally
		{
			Logger.Remove(logger);
		}
		return logger.Messages;
	}
}
