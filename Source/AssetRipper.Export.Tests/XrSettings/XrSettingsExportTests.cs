using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_114;

namespace AssetRipper.Export.Tests.XrSettings;

/// <summary>
/// Tests for the VR settings in a project that gets the package XR Plug-in Management.
/// </summary>
/// <remarks>
/// When a project is opened, the package replaces every <c>XRGeneralSettings</c> that is the main object of a file and loses the loaders
/// on the way. In the format of the package they are other objects of one file, next to a main object that no game contains.
/// </remarks>
// The hooks change ScriptRecoveryContext.ScanLocalPackages, a static setting, so these tests run one at a time.
[NotInParallel(nameof(ScriptRecoveryContext.ScanLocalPackages))]
internal class XrSettingsExportTests
{
	private const string GeneralFile = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
	private const string GeneralGuid = "d2dc886499c26824283350fa532d087d";
	private const string OpenXrFile = "Assets/XR/Settings/OpenXR Package Settings.asset";
	private const string OpenXrGuid = "9f0ebc320a151d3408ea1e9fce54d40e";
	private bool scanLocalPackages;

	[Before(HookType.Test)]
	public void SetUp()
	{
		// Only the embedded package index, so results do not depend on this machine.
		scanLocalPackages = ScriptRecoveryContext.ScanLocalPackages;
		ScriptRecoveryContext.ScanLocalPackages = false;
	}

	[After(HookType.Test)]
	public void TearDown()
	{
		ScriptRecoveryContext.ScanLocalPackages = scanLocalPackages;
	}

	[Test]
	[Arguments(BuildTarget.Android, "07000000", "2022.3.62f3", "4.4.0")]
	[Arguments(BuildTarget.StandaloneWin64Player, "01000000", "2022.3.62f3", "4.4.0")]
	[Arguments(BuildTarget.Android, "07000000", "6000.6.0f1", "4.7.0")]
	[Arguments(BuildTarget.Android, "07000000", "7000.0.0a23", "4.7.0")]
	public async Task SettingsAreWrittenInTheFormatOfThePackage(BuildTarget platform, string platformGroup, string unityVersion, string packageVersion)
	{
		VrGame game = new(platform, unityVersion);
		game.AddGeneralSettings("Quest");

		ExportedVrGame project = game.Export(restorePackages: true);

		await Assert.That(project.Read("Packages/manifest.json")).Contains($"\"com.unity.xr.management\": \"{packageVersion}\"");
		await Assert.That(project.AssetFiles).Contains(GeneralFile);
		string main = project.GetDocument(GeneralFile, "XRGeneralSettingsPerBuildTarget");
		string settings = project.GetDocument(GeneralFile, "Quest Settings");
		string manager = project.GetDocument(GeneralFile, "Quest Providers");
		using (Assert.Multiple())
		{
			await Assert.That(main).StartsWith("114 &11400000\nMonoBehaviour:\n").Because("it is the main object");
			await Assert.That(main).Contains($"m_Script: {{fileID: 11500000, guid: {GeneralGuid}, type: 3}}");
			await Assert.That(main).Contains($"  Keys: {platformGroup}\n  Values:\n  - {{fileID: {project.GetFileID(GeneralFile, "Quest Settings")}}}\n");
			await Assert.That(settings).Contains($"m_LoaderManagerInstance: {{fileID: {project.GetFileID(GeneralFile, "Quest Providers")}}}");
			await Assert.That(manager).Contains($"m_Loaders:\n  - {project.GetReference("Quest Loader")}");
			await Assert.That(project.Read(GeneralFile + ".meta")).Contains("mainObjectFileID: 11400000");
			await Assert.That(project.FindFile("Quest Loader")).IsNotEqualTo(GeneralFile).Because("a loader is a file of its own in the package too");
			await Assert.That(project.AssetFiles.Count).IsEqualTo(2).Because("there is no second copy");
		}
	}

	[Test]
	public async Task OtherAssetsReferToTheSettingsInTheirFile()
	{
		VrGame game = new(BuildTarget.Android);
		(IMonoBehaviour settings, IMonoBehaviour manager, _) = game.AddGeneralSettings("Quest");
		game.AddGameAsset("Probe", ("settings", settings), ("manager", manager));

		ExportedVrGame project = game.Export(restorePackages: true);

		string probe = project.Read(project.FindFile("Probe"));
		using (Assert.Multiple())
		{
			await Assert.That(project.FindFile("Quest Settings")).IsEqualTo(GeneralFile);
			await Assert.That(probe).Contains($"settings: {project.GetReference("Quest Settings")}");
			await Assert.That(probe).Contains($"manager: {project.GetReference("Quest Providers")}");
		}
	}

	[Test]
	public async Task EditorBuildSettingsNameTheSettingsFiles()
	{
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("Quest");
		game.Add("Unity.XR.Oculus", "Unity.XR.Oculus", "OculusSettings", "Oculus Settings");

		ExportedVrGame project = game.Export(restorePackages: true);

		// Without this, a build leaves out the settings of the Oculus plugin, although their file is in the project.
		await Assert.That(project.Read("ProjectSettings/EditorBuildSettings.asset")).Contains(
			"  m_configObjects:\n"
			+ $"    Unity.XR.Oculus.Settings: {project.GetReference("Oculus Settings")}\n"
			+ $"    com.unity.xr.management.loader_settings: {project.GetReference("XRGeneralSettingsPerBuildTarget")}\n");
	}

	[Test]
	public async Task OpenXrSettingsAreOneFileWithTheirFeatures()
	{
		VrGame game = new(BuildTarget.StandaloneWin64Player);
		game.AddGeneralSettings("Desktop");
		IMonoBehaviour touch = game.Add("Unity.XR.OpenXR", "UnityEngine.XR.OpenXR.Features.Interactions", "OculusTouchControllerProfile", "OculusTouchControllerProfile Standalone");
		IMonoBehaviour index = game.Add("Unity.XR.OpenXR", "UnityEngine.XR.OpenXR.Features.Interactions", "ValveIndexControllerProfile", "ValveIndexControllerProfile Standalone");
		game.Add("Unity.XR.OpenXR", VrGame.OpenXrNamespace, "OpenXRSettings", "Standalone", ("features", new IMonoBehaviour[] { touch, index }));

		ExportedVrGame project = game.Export(restorePackages: true);

		await Assert.That(project.AssetFiles).Contains(OpenXrFile);
		string main = project.GetDocument(OpenXrFile, "OpenXR Package Settings");
		using (Assert.Multiple())
		{
			await Assert.That(main).Contains($"m_Script: {{fileID: 11500000, guid: {OpenXrGuid}, type: 3}}");
			await Assert.That(main).Contains($"  Keys: 01000000\n  Values:\n  - {{fileID: {project.GetFileID(OpenXrFile, "Standalone")}}}\n");
			await Assert.That(project.GetDocument(OpenXrFile, "Standalone")).Contains(
				$"features:\n  - {{fileID: {project.GetFileID(OpenXrFile, "OculusTouchControllerProfile Standalone")}}}\n  - {{fileID: {project.GetFileID(OpenXrFile, "ValveIndexControllerProfile Standalone")}}}\n");
			await Assert.That(project.Read("ProjectSettings/EditorBuildSettings.asset")).Contains(
				$"com.unity.xr.openxr.settings4: {project.GetReference("OpenXR Package Settings")}\n");
		}
	}

	[Test]
	public async Task ReportKnowsTheScriptsOfTheMainObjects()
	{
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("Quest");

		ExportedVrGame project = game.Export(restorePackages: true);

		using (Assert.Multiple())
		{
			await Assert.That(project.AssetFiles).Contains(GeneralFile);
			await Assert.That(project.ReadReport()).Contains("| Missing | 0 |");
		}
	}

	[Test]
	public async Task PreloadedSettingsAreUsedWhenThereAreSeveral()
	{
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("Old");
		(IMonoBehaviour used, _, _) = game.AddGeneralSettings("Used");
		game.SetPreloadedAssets(used);

		ExportedVrGame project = game.Export(restorePackages: true);

		using (Assert.Multiple())
		{
			await Assert.That(project.GetDocument(GeneralFile, "XRGeneralSettingsPerBuildTarget")).Contains($"  Values:\n  - {{fileID: {project.GetFileID(GeneralFile, "Used Settings")}}}\n");
			// As the main object of a file, the package would replace these when the project is opened.
			await Assert.That(project.FindFile("Old Settings")).IsEqualTo(GeneralFile);
			await Assert.That(project.FindFile("Old Providers")).IsEqualTo(GeneralFile);
		}
	}

	[Test]
	public async Task GameThatCreatesItsLoadersInCodeKeepsTheSettingsOfThePlugins()
	{
		// Such a game has no settings of XR Plug-in Management, but the package is there, because the plugins need it.
		VrGame game = new(BuildTarget.StandaloneWin64Player);
		game.Add("Unity.XR.Oculus", "Unity.XR.Oculus", "OculusSettings", "Oculus Settings");
		game.Add("Unity.XR.OpenXR", VrGame.OpenXrNamespace, "OpenXRSettings", "Standalone", ("features", Array.Empty<IMonoBehaviour>()));
		game.Add("Unity.XR.Management", VrGame.ManagementNamespace, "XRManagerSettings", "Own Providers", ("m_Loaders", Array.Empty<IMonoBehaviour>()));

		ExportedVrGame project = game.Export(restorePackages: true);

		using (Assert.Multiple())
		{
			await Assert.That(project.AssetFiles).DoesNotContain(GeneralFile);
			await Assert.That(project.Read("ProjectSettings/EditorBuildSettings.asset")).Contains(
				"  m_configObjects:\n"
				+ $"    Unity.XR.Oculus.Settings: {project.GetReference("Oculus Settings")}\n"
				+ $"    com.unity.xr.openxr.settings4: {project.GetReference("OpenXR Package Settings")}\n");
		}
	}

	[Test]
	public async Task PreloadedAssetsAreKept()
	{
		VrGame game = new(BuildTarget.Android);
		IMonoBehaviour own = game.AddGameAsset("Probe");
		(IMonoBehaviour settings, _, _) = game.AddGeneralSettings("Quest");
		game.SetPreloadedAssets(own, settings);

		ExportedVrGame project = game.Export(restorePackages: true);

		await Assert.That(project.FindFile("Quest Settings")).IsEqualTo(GeneralFile);
		await Assert.That(project.Read("ProjectSettings/ProjectSettings.asset")).Contains(
			$"  preloadedAssets:\n  - {project.GetReference("Probe")}\n  - {project.GetReference("Quest Settings")}\n");
	}

	[Test]
	public async Task SettingsWithAnEmptyLoaderListAreOneFileToo()
	{
		// A game that starts its loaders itself can have none in the list. The package would replace these settings as well.
		VrGame game = new(BuildTarget.Android);
		IMonoBehaviour manager = game.Add("Unity.XR.Management", VrGame.ManagementNamespace, "XRManagerSettings", "Empty Providers", ("m_Loaders", Array.Empty<IMonoBehaviour>()));
		game.Add("Unity.XR.Management", VrGame.ManagementNamespace, "XRGeneralSettings", "Empty Settings", ("m_LoaderManagerInstance", manager));

		ExportedVrGame project = game.Export(restorePackages: true);

		using (Assert.Multiple())
		{
			await Assert.That(project.AssetFiles).IsEquivalentTo([GeneralFile]);
			await Assert.That(project.GetDocument(GeneralFile, "Empty Settings")).Contains($"m_LoaderManagerInstance: {{fileID: {project.GetFileID(GeneralFile, "Empty Providers")}}}");
			await Assert.That(project.GetDocument(GeneralFile, "Empty Providers")).Contains("m_Loaders: []\n");
		}
	}

	[Test]
	public async Task SettingsWithoutALoaderManagerStayAsTheyAre()
	{
		VrGame game = new(BuildTarget.Android);
		game.Add("Unity.XR.Management", VrGame.ManagementNamespace, "XRGeneralSettings", "Lonely Settings");

		await AssertSettingsAreAsInTheGame(game.Export(restorePackages: true), "Lonely Settings");
	}

	[Test]
	public async Task GameWithoutVrSettingsHasNoSettingsFiles()
	{
		// The game contains the package, but no settings of it.
		VrGame game = new(BuildTarget.Android);
		game.Add("Unity.XR.Management", VrGame.ManagementNamespace, "XRManagerSettings", "Own Providers", ("m_Loaders", Array.Empty<IMonoBehaviour>()));

		await AssertSettingsAreAsInTheGame(game.Export(restorePackages: true), "Own Providers");
	}

	[Test]
	public async Task SeveralSettingsStayAsTheyAreWhenItIsNotClearWhichAreUsed()
	{
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("First");
		game.AddGeneralSettings("Second");

		await AssertSettingsAreAsInTheGame(game.Export(restorePackages: true), "First Settings", "Second Settings");
	}

	[Test]
	public async Task SettingsWithoutThePackageStayAsTheyAre()
	{
		// The project gets the game's own assembly, which has no editor part.
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("Quest");
		game.Add("Unity.XR.Oculus", "Unity.XR.Oculus", "OculusSettings", "Oculus Settings");

		await AssertSettingsAreAsInTheGame(game.Export(restorePackages: false), "Quest Settings", "Quest Providers", "Oculus Settings");
	}

	private static async Task AssertSettingsAreAsInTheGame(ExportedVrGame project, params string[] names)
	{
		using (Assert.Multiple())
		{
			await Assert.That(project.AssetFiles).DoesNotContain(GeneralFile);
			await Assert.That(project.Read("ProjectSettings/EditorBuildSettings.asset")).Contains("  m_configObjects: {}\n");
			foreach (string name in names)
			{
				await Assert.That(project.GetFileID(project.FindFile(name), name)).IsEqualTo("11400000").Because($"{name} is the only object of its file");
			}
		}
	}
}
