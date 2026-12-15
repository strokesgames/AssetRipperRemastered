using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Tests that the script recovery report says why no scripts were loaded when the game's IL2CPP metadata explains it.
/// </summary>
/// <remarks>
/// See <see cref="ScriptRecoveryContext.ScriptLoadProblem"/> and <see cref="Il2CppMetadataInspector"/>.
/// </remarks>
internal class ScriptLoadProblemTests
{
	private static readonly UnityVersion Unity6000 = UnityVersion.Parse("6000.3.12f1");

	/// <summary>
	/// A version 31 header with a single empty section, which the inspector reads as complete.
	/// </summary>
	private static readonly byte[] ReadableMetadata = [0xAF, 0x1B, 0xB1, 0xFA, 31, 0, 0, 0, 16, 0, 0, 0, 0, 0, 0, 0];

	/// <summary>
	/// Bytes without IL2CPP's signature, as encrypted metadata starts.
	/// </summary>
	private static readonly byte[] EncryptedMetadata = [0xC3, 0x5A, 0x90, 0x17, 0x6E, 0x21, 0xF4, 0x08, 0xB9, 0x3D, 0x72, 0xE5, 0x4C, 0x81, 0x1F, 0xA6];

	[Test]
	public async Task ReportSaysWhyNoScriptsWereLoaded()
	{
		GameData gameData = CreateGameData(new BaseManager(_ => { }), EncryptedMetadata);
		FullConfiguration settings = new();
		settings.ExportSettings.JustMakeItCompile = true;
		settings.ExportRootPath = "/output";
		VirtualFileSystem output = new();

		new ScriptRecoveryReportPostExporter().DoPostExport(gameData, settings, output);

		string markdown = output.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md");
		using JsonDocument json = JsonDocument.Parse(output.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.json"));
		const string Problem = "IL2CPP metadata is encrypted or obfuscated: global-metadata.dat starts with C3 5A 90 17 instead of IL2CPP's signature AF 1B B1 FA.";
		using (Assert.Multiple())
		{
			await Assert.That(ScriptRecoveryContext.Get(gameData, settings).ScriptLoadProblem).IsEqualTo(Problem);
			await Assert.That(markdown).Contains($"- Scripts were not loaded: {Problem}");
			await Assert.That(json.RootElement.GetProperty("scriptLoadProblem").GetString()).IsEqualTo(Problem);
		}
	}

	[Test]
	public async Task ReadableMetadataIsNotReportedAsAProblem()
	{
		GameData gameData = CreateGameData(new BaseManager(_ => { }), ReadableMetadata);

		await Assert.That(ScriptRecoveryContext.Get(gameData, new FullConfiguration()).ScriptLoadProblem).IsNull();
	}

	[Test]
	public async Task LoadedScriptsAreNotReportedAsAProblem()
	{
		// The metadata is only inspected when no scripts were loaded.
		MonoManager manager = new(_ => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		GameData gameData = CreateGameData(manager, EncryptedMetadata);

		using (Assert.Multiple())
		{
			await Assert.That(manager.IsSet).IsTrue();
			await Assert.That(ScriptRecoveryContext.Get(gameData, new FullConfiguration()).ScriptLoadProblem).IsNull();
		}
	}

	[Test]
	public async Task DisabledScriptImportIsNotReportedAsAProblem()
	{
		// With script import off no scripts load on purpose, and the load logs no metadata warning either.
		GameData gameData = CreateGameData(new BaseManager(_ => { }), EncryptedMetadata);
		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level0;
		settings.ExportSettings.JustMakeItCompile = true;
		settings.ExportRootPath = "/output";
		VirtualFileSystem output = new();

		new ScriptRecoveryReportPostExporter().DoPostExport(gameData, settings, output);

		string markdown = output.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md");
		using JsonDocument json = JsonDocument.Parse(output.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.json"));
		using (Assert.Multiple())
		{
			await Assert.That(gameData.PlatformStructure?.Backend).IsEqualTo(ScriptingBackend.IL2Cpp);
			await Assert.That(ScriptRecoveryContext.Get(gameData, settings).ScriptLoadProblem).IsNull();
			await Assert.That(markdown).DoesNotContain("Scripts were not loaded");
			await Assert.That(json.RootElement.TryGetProperty("scriptLoadProblem", out _)).IsFalse();
		}
	}

	[Test]
	public async Task MonoGameIsNotBlamedOnIl2CppMetadata()
	{
		// A stray GameAssembly.dll without metadata reads as missing metadata, but a Mono game has none to miss.
		VirtualFileSystem fileSystem = CreateWindowsGame();
		fileSystem.Directory.Create("/game/Game_Data/Managed");
		fileSystem.File.WriteAllBytes("/game/Game_Data/Managed/Assembly-CSharp.dll", [0]);
		GameData gameData = CreateGameData(new BaseManager(_ => { }), fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(gameData.PlatformStructure?.Backend).IsEqualTo(ScriptingBackend.Mono);
			await Assert.That(Il2CppMetadataInspector.Diagnose(gameData.PlatformStructure)?.Status).IsEqualTo(Il2CppMetadataStatus.Missing);
			await Assert.That(ScriptRecoveryContext.Get(gameData, new FullConfiguration()).ScriptLoadProblem).IsNull();
		}
	}

	[Test]
	public async Task GameWithoutPlatformStructureHasNoProblem()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity6000);
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);

		await Assert.That(ScriptRecoveryContext.Get(gameData, new FullConfiguration()).ScriptLoadProblem).IsNull();
	}

	/// <summary>
	/// Creates the data of a Windows IL2CPP game with no assets and the given metadata.
	/// </summary>
	private static GameData CreateGameData(BaseManager manager, byte[] metadata)
	{
		VirtualFileSystem fileSystem = CreateWindowsGame();
		fileSystem.Directory.Create("/game/Game_Data/il2cpp_data/Metadata");
		fileSystem.File.WriteAllBytes("/game/Game_Data/il2cpp_data/Metadata/global-metadata.dat", metadata);
		return CreateGameData(manager, fileSystem);
	}

	/// <summary>
	/// Creates the data of a game with no assets from the files of its folder.
	/// </summary>
	private static GameData CreateGameData(BaseManager manager, VirtualFileSystem fileSystem)
	{
		PlatformChecker.CheckPlatform(["/game"], fileSystem, out PlatformGameStructure? platform, out _);

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity6000);
		return new GameData((GameBundle)collection.Bundle, collection.Version, manager, platform);
	}

	/// <summary>
	/// Creates the folder of a Windows game with an IL2CPP binary and nothing else.
	/// </summary>
	private static VirtualFileSystem CreateWindowsGame()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/game/Game_Data");
		fileSystem.File.WriteAllBytes("/game/Game.exe", [0]);
		fileSystem.File.WriteAllBytes("/game/UnityPlayer.dll", [0]);
		fileSystem.File.WriteAllBytes("/game/GameAssembly.dll", [0]);
		return fileSystem;
	}
}
