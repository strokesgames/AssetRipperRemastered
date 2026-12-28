using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// Exporting Unity 7 projects: which assemblies the editor provides, the Level 3 report, and the package manifest.
/// </summary>
internal class CoreClrExportTests
{
	private static readonly UnityVersion Unity7 = new(7000, 0, 0, UnityVersionType.Alpha, 23);
	private static readonly UnityVersion Unity6 = new(6000, 0, 79, UnityVersionType.Final, 1);

	private static readonly string[] EditorProvidedAssemblies =
	[
		"System.Collections",
		"Microsoft.Win32.Primitives",
		"Unity.Scripting",
		"Unity.Private.Scripting",
		"UnityEngine.ScriptingModule",
	];

	private static readonly string[] GameShippedAssemblies =
	[
		"Microsoft.Extensions.Logging",
		"Unity.Burst",
		UnsignedSystemLibrary,
		OtherwiseSignedSystemLibrary,
	];

	/// <summary>
	/// A third-party library named like the class library but not signed, such as System.Data.SQLite.
	/// </summary>
	private const string UnsignedSystemLibrary = "System.Data.SQLite";

	/// <summary>
	/// A third-party library named like the class library and signed with its own key, such as System.Reactive.
	/// </summary>
	private const string OtherwiseSignedSystemLibrary = "System.Reactive";

	private static readonly byte[] ThirdPartyPublicKey = [0, 36, 0, 0, 4, 128, 0, 0, 148, 0, 0, 0, 6, 2, 0, 0, 0, 36, 0, 0, 82, 83, 65, 49, 0, 4, 0, 0, 1, 0, 1, 0];

	[Test]
	public async Task EditorProvidedAssembliesOfACoreClrPlayerAreReferenceAssemblies()
	{
		using CoreClrManager manager = LoadCoreClrPlayerWithExtraAssemblies();
		Dictionary<string, UnityGuid> references = ReferenceAssemblies.GetReferenceAssemblies(manager, Unity7);
		using (Assert.Multiple())
		{
			foreach (string name in EditorProvidedAssemblies.Append(CoreLibrary.PrivateCoreLibName).Append(CoreLibrary.MscorlibName).Append("System.Runtime"))
			{
				await Assert.That(references.ContainsKey(name)).IsTrue().Because($"the Unity 7 editor provides {name}");
			}
			foreach (string name in GameShippedAssemblies.Append("Assembly-CSharp"))
			{
				await Assert.That(references.ContainsKey(name)).IsFalse().Because($"{name} is not part of the editor");
			}
		}
	}

	[Test]
	public async Task EditorProvidedAssembliesAreSkippedWithoutPackageRestoration()
	{
		using CoreClrManager manager = LoadCoreClrPlayerWithExtraAssemblies();
		ScriptExporter exporter = new(manager, new FullConfiguration());
		using (Assert.Multiple())
		{
			await Assert.That(exporter.GetExportType("System.Collections")).IsEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType(CoreLibrary.PrivateCoreLibName)).IsEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType("UnityEngine.ScriptingModule")).IsEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType("Assembly-CSharp")).IsNotEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType("Microsoft.Extensions.Logging")).IsNotEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType(UnsignedSystemLibrary)).IsNotEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType(OtherwiseSignedSystemLibrary)).IsNotEqualTo(AssemblyExportType.Skip);
		}
	}

	[Test]
	public async Task MonoGamesGetNoExtraReferenceAssemblies()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateWindowsPlayer();
		fileSystem.Directory.Create(CoreClrTestPlayer.DataManagedFolder);
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/mscorlib.dll", CoreClrTestPlayer.Mscorlib());
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/System.Made.Up.dll", CoreClrTestPlayer.EmptyAssembly("System.Made.Up", CoreClrTestPlayer.EcmaPublicKey));
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/Unity.Scripting.dll", CoreClrTestPlayer.EmptyAssembly("Unity.Scripting"));
		PlatformGameStructure platform = CoreClrTestPlayer.Detect(fileSystem)!;
		platform.CollectFiles(true);
		using MonoManager manager = new(_ => { });
		manager.Initialize(platform);

		Dictionary<string, UnityGuid> references = ReferenceAssemblies.GetReferenceAssemblies(manager, Unity7);
		using (Assert.Multiple())
		{
			await Assert.That(references.ContainsKey("System.Made.Up")).IsFalse();
			await Assert.That(references.ContainsKey("Unity.Scripting")).IsFalse();
		}
	}

	[Test]
	public async Task Level3ReportsCoreClrBodiesAsExact()
	{
		using CoreClrManager manager = CoreClrManagerTests.LoadCoreClrPlayer(CoreClrTestPlayer.CreateCoreClrPlayer());
		GameData gameData = CoreClrManagerTests.CreateGameData(manager);
		FullConfiguration settings = new();
		new Level3Processor(settings).Process(gameData);

		Level3RecoveryReport? report = ScriptRecoveryContext.Get(gameData, settings).Level3Report;
		using (Assert.Multiple())
		{
			await Assert.That(report?.Backend).IsEqualTo("CoreClr");
			await Assert.That(report?.NativeAnalysisNote).IsEqualTo("CoreClr games contain their original IL, so every method body is exact.");
			await Assert.That(report?.MethodsByConfidence[RecoveryConfidence.Exact]).IsEqualTo(1).Because("the game type has one method with a body");
			await Assert.That(report?.MethodsByPattern.GetValueOrDefault("original IL")).IsEqualTo(1);
		}
	}

	[Test]
	public async Task Unity7ManifestListsTheModulesUnity7Ships()
	{
		Dictionary<string, string> dependencies = ExportManifest(Unity7);
		using (Assert.Multiple())
		{
			await Assert.That(dependencies.ContainsKey("com.unity.modules.vr")).IsFalse().Because("Unity 7 no longer ships the VR module");
			await Assert.That(dependencies.ContainsKey("com.unity.modules.spritemask")).IsTrue();
			await Assert.That(dependencies.ContainsKey("com.unity.modules.physicscore2d")).IsTrue();
			await Assert.That(dependencies.ContainsKey("com.unity.modules.physics2d")).IsTrue();
			await Assert.That(dependencies["com.unity.modules.timelinefoundation"]).IsEqualTo("1.0.0");
		}
	}

	[Test]
	public async Task Unity6ManifestIsUnchanged()
	{
		Dictionary<string, string> dependencies = ExportManifest(Unity6);
		Dictionary<string, string> expected = PackageManifest.CreateDefault(Unity6).Dependencies;
		using (Assert.Multiple())
		{
			await Assert.That(dependencies.ContainsKey("com.unity.modules.vr")).IsTrue();
			await Assert.That(dependencies.ContainsKey("com.unity.modules.spritemask")).IsFalse();
			await Assert.That(dependencies.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray())
				.IsEquivalentTo(expected.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray());
		}
	}

	[Test]
	[Arguments("6000.3.30f1", true)]
	[Arguments("6000.4.12f1", true)]
	[Arguments("6000.5.0a1", false)]
	[Arguments("6000.5.3f1", false)]
	[Arguments("6000.6.0b1", false)]
	public async Task OnlyTheVRModuleIsLeftOutFromUnity6000_5On(string text, bool hasModule)
	{
		UnityVersion version = UnityVersion.Parse(text);
		Dictionary<string, string> expected = PackageManifest.CreateDefault(version).Dependencies;
		if (!hasModule)
		{
			expected.Remove("com.unity.modules.vr");
		}

		string[] modules = ExportManifest(version).Keys.Order(StringComparer.Ordinal).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(modules.Contains("com.unity.modules.vr")).IsEqualTo(hasModule).Because("Unity does not open a project that lists a module it does not have");
			await Assert.That(modules).IsEquivalentTo(expected.Keys.Order(StringComparer.Ordinal).ToArray());
		}
	}

	private static Dictionary<string, string> ExportManifest(UnityVersion version)
	{
		VirtualFileSystem fileSystem = new();
		FullConfiguration settings = new();
		settings.ExportRootPath = "/export";
		settings.SetProjectSettings(version);
		using BaseManager manager = new(_ => { });
		new PackageManifestPostExporter().DoPostExport(CoreClrManagerTests.CreateGameData(manager), settings, fileSystem);

		string path = fileSystem.Path.Join(settings.ProjectRootPath, "Packages", "manifest.json");
		using JsonDocument document = JsonDocument.Parse(fileSystem.File.ReadAllText(path));
		return document.RootElement.GetProperty("dependencies").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
	}

	private static CoreClrManager LoadCoreClrPlayerWithExtraAssemblies()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer();
		foreach (string name in EditorProvidedAssemblies.Concat(GameShippedAssemblies))
		{
			// The class library is signed with Microsoft's keys; third-party libraries are not, or with their own keys.
			byte[]? publicKey = name switch
			{
				OtherwiseSignedSystemLibrary => ThirdPartyPublicKey,
				UnsignedSystemLibrary => null,
				_ when name.StartsWith("System.", StringComparison.Ordinal) => CoreClrTestPlayer.EcmaPublicKey,
				_ => null,
			};
			CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.RootManagedFolder}/{name}.dll", CoreClrTestPlayer.EmptyAssembly(name, publicKey));
		}
		return CoreClrManagerTests.LoadCoreClrPlayer(fileSystem);
	}
}
