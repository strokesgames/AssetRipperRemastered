using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// Detection of Unity 7 CoreCLR players, and that Mono and IL2CPP players are detected as before.
/// </summary>
internal class CoreClrDetectionTests
{
	[Test]
	public async Task CoreClrPlayerIsDetected()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer();
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		platform?.CollectFiles(true);
		using (Assert.Multiple())
		{
			await Assert.That(platform?.GetType().Name).IsEqualTo("WindowsGameStructure");
			await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.CoreClr);
			await Assert.That(platform?.ManagedPath).IsEqualTo(CoreClrTestPlayer.RootManagedFolder);
			await Assert.That(platform?.GameDataPath).IsEqualTo(CoreClrTestPlayer.DataFolder);
			await Assert.That(platform?.Assemblies.Keys.Order(StringComparer.Ordinal).ToArray())
				.IsEquivalentTo(["Assembly-CSharp.dll", "System.Private.CoreLib.dll", "System.Runtime.dll", "mscorlib.dll"]);
		}
	}

	[Test]
	[Arguments(true, false)]
	[Arguments(false, true)]
	public async Task EitherCoreClrMarkerIsEnough(bool withCoreLibrary, bool withNativeRuntime)
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer(withCoreLibrary, withNativeRuntime);
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.CoreClr);
	}

	[Test]
	public async Task CoreClrPlayerIsDetectedFromItsExecutableAndItsDataFolder()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer();
		PlatformGameStructure? fromExecutable = CoreClrTestPlayer.Detect(fileSystem, $"{CoreClrTestPlayer.Root}/{CoreClrTestPlayer.GameName}.exe");
		PlatformGameStructure? fromDataFolder = CoreClrTestPlayer.Detect(fileSystem, CoreClrTestPlayer.DataFolder);
		using (Assert.Multiple())
		{
			await Assert.That(fromExecutable?.Backend).IsEqualTo(ScriptingBackend.CoreClr);
			await Assert.That(fromExecutable?.ManagedPath).IsEqualTo(CoreClrTestPlayer.RootManagedFolder);
			await Assert.That(fromDataFolder?.Backend).IsEqualTo(ScriptingBackend.CoreClr);
			await Assert.That(fromDataFolder?.ManagedPath).IsEqualTo(CoreClrTestPlayer.RootManagedFolder);
		}
	}

	[Test]
	public async Task MonoPlayerIsDetectedAsBefore()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateMonoPlayer();
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.Mono);
			await Assert.That(platform?.ManagedPath).IsEqualTo(CoreClrTestPlayer.DataManagedFolder);
		}
	}

	[Test]
	public async Task MonoPlayerWithAnotherManagedFolderIsNotCoreClr()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateMonoPlayer();
		fileSystem.Directory.Create(CoreClrTestPlayer.RootManagedFolder);
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.RootManagedFolder}/Tool.dll", [0]);
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.Mono);
			await Assert.That(platform?.ManagedPath).IsEqualTo(CoreClrTestPlayer.DataManagedFolder);
		}
	}

	[Test]
	public async Task MonoAssembliesInTheDataFolderTakePrecedenceOverCoreClrAssemblies()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer();
		fileSystem.Directory.Create(CoreClrTestPlayer.DataManagedFolder);
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/Assembly-CSharp.dll", [0]);
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.Mono).Because("Mono detection must not change");
			await Assert.That(platform?.ManagedPath).IsEqualTo(CoreClrTestPlayer.DataManagedFolder);
		}
	}

	[Test]
	public async Task ManagedFolderWithoutACoreClrMarkerIsNotCoreClr()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer(withCoreLibrary: false, withNativeRuntime: false);
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.Unknown);
			await Assert.That(platform?.ManagedPath).IsEqualTo(CoreClrTestPlayer.DataManagedFolder);
		}
	}

	[Test]
	public async Task Il2CppPlayerIsDetectedAsBefore()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer();
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.Root}/GameAssembly.dll", [0]);
		string metadataFolder = $"{CoreClrTestPlayer.DataFolder}/il2cpp_data/Metadata";
		fileSystem.Directory.Create(metadataFolder);
		CoreClrTestPlayer.WriteFile(fileSystem, $"{metadataFolder}/global-metadata.dat", [0]);
		PlatformGameStructure? platform = CoreClrTestPlayer.Detect(fileSystem);
		await Assert.That(platform?.Backend).IsEqualTo(ScriptingBackend.IL2Cpp);
	}

	[Test]
	public async Task AssembliesGivenDirectlyWithTheCoreClrCoreLibraryAreCoreClr()
	{
		VirtualFileSystem fileSystem = new();
		CoreClrTestPlayer.WriteCoreClrAssemblies(fileSystem, "/assemblies");
		MixedGameStructure? mixed = CoreClrTestPlayer.DetectMixed(fileSystem, "/assemblies");
		await Assert.That(mixed?.Backend).IsEqualTo(ScriptingBackend.CoreClr);
	}

	[Test]
	public async Task AssembliesGivenDirectlyWithoutTheCoreClrCoreLibraryAreMono()
	{
		VirtualFileSystem fileSystem = new();
		CoreClrTestPlayer.WriteCoreClrAssemblies(fileSystem, "/assemblies", withCoreLibrary: false);
		MixedGameStructure? mixed = CoreClrTestPlayer.DetectMixed(fileSystem, "/assemblies");
		await Assert.That(mixed?.Backend).IsEqualTo(ScriptingBackend.Mono);
	}

	[Test]
	[Arguments(ScriptingBackend.Unknown, false)]
	[Arguments(ScriptingBackend.Mono, true)]
	[Arguments(ScriptingBackend.IL2Cpp, false)]
	[Arguments(ScriptingBackend.CoreClr, true)]
	public async Task OnlyMonoAndCoreClrShipTheirOriginalIL(ScriptingBackend backend, bool expected)
	{
		await Assert.That(backend.HasOriginalIL()).IsEqualTo(expected);
	}

	[Test]
	public async Task CoreClrIsTheLastBackendSoExistingValuesKeepTheirNumbers()
	{
		string[] values = Enum.GetValues<ScriptingBackend>().Select(static backend => $"{backend}={(int)backend}").ToArray();
		await Assert.That(values).IsEquivalentTo(["Unknown=0", "Mono=1", "IL2Cpp=2", "CoreClr=3"], CollectionOrdering.Matching);
	}
}
