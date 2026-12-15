using AsmResolver.DotNet;
using AssetRipper.Assets.Bundles;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// Loading the assemblies of CoreCLR players, whose core library is System.Private.CoreLib.
/// </summary>
internal class CoreClrManagerTests
{
	[Test]
	public async Task GameStructureLoadsCoreClrPlayersWithTheCoreClrManager()
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateCoreClrPlayer();
		using GameStructure structure = GameStructure.Load([CoreClrTestPlayer.Root], fileSystem, new CoreConfiguration());
		using (Assert.Multiple())
		{
			await Assert.That(structure.AssemblyManager).IsTypeOf<CoreClrManager>();
			await Assert.That(structure.AssemblyManager.ScriptingBackend).IsEqualTo(ScriptingBackend.CoreClr);
			await Assert.That(structure.AssemblyManager.IsSet).IsTrue();
			await Assert.That(structure.AssemblyManager.IsAssemblyLoaded("Assembly-CSharp")).IsTrue();
		}
	}

	[Test]
	public async Task PrivateCoreLibIsTheCoreLibrary()
	{
		using CoreClrManager manager = LoadCoreClrPlayer(CoreClrTestPlayer.CreateCoreClrPlayer());
		IAssemblyManager assemblyManager = manager;
		using (Assert.Multiple())
		{
			await Assert.That(assemblyManager.Mscorlib?.Name?.Value).IsEqualTo(CoreLibrary.PrivateCoreLibName);
			await Assert.That(manager.RuntimeContext?.RuntimeCorLib?.Name?.Value).IsEqualTo(CoreLibrary.PrivateCoreLibName);
			await Assert.That(assemblyManager.HasMscorlib2).IsFalse();
			await Assert.That(manager.GetAssemblies().Select(a => a.Name?.Value ?? "").Order(StringComparer.Ordinal).ToArray())
				.IsEquivalentTo(["Assembly-CSharp", "System.Private.CoreLib", "System.Runtime", "mscorlib"])
				.Because("every facade stays loaded, so no reference falls back to the machine's .NET installation");
		}
	}

	[Test]
	public async Task SystemObjectResolvesThroughTheFacadesIntoPrivateCoreLib()
	{
		using CoreClrManager manager = LoadCoreClrPlayer(CoreClrTestPlayer.CreateCoreClrPlayer());
		TypeDefinition? baseType = GetGameType(manager).BaseType?.Resolve(manager.RuntimeContext);
		using (Assert.Multiple())
		{
			await Assert.That(baseType?.FullName).IsEqualTo("System.Object");
			await Assert.That(baseType?.DeclaringModule?.Assembly?.Name?.Value).IsEqualTo(CoreLibrary.PrivateCoreLibName);
		}
	}

	[Test]
	public async Task MissingPrivateCoreLibIsReplacedWithoutCollidingWithTheMscorlibFacade()
	{
		using CoreClrManager manager = LoadCoreClrPlayer(CoreClrTestPlayer.CreateCoreClrPlayer(withCoreLibrary: false));
		IAssemblyManager assemblyManager = manager;
		TypeDefinition? baseType = GetGameType(manager).BaseType?.Resolve(manager.RuntimeContext);
		using (Assert.Multiple())
		{
			await Assert.That(manager.IsAssemblyLoaded("mscorlib")).IsTrue();
			await Assert.That(assemblyManager.Mscorlib?.Name?.Value).IsEqualTo(CoreLibrary.PrivateCoreLibName);
			await Assert.That(baseType?.FullName).IsEqualTo("System.Object");
		}
	}

	[Test]
	public async Task AttributePolyfillsAreNotAddedToTheMscorlibFacade()
	{
		using CoreClrManager manager = LoadCoreClrPlayer(CoreClrTestPlayer.CreateCoreClrPlayer());
		AssemblyDefinition facade = manager.GetAssemblies().Single(a => a.Name == CoreLibrary.MscorlibName);
		int facadeTypes = facade.ManifestModule!.TopLevelTypes.Count;

		new AttributePolyfillGenerator().Process(CreateGameData(manager));

		AssemblyDefinition privateCoreLib = manager.GetAssemblies().Single(a => a.Name == CoreLibrary.PrivateCoreLibName);
		using (Assert.Multiple())
		{
			await Assert.That(facade.ManifestModule!.TopLevelTypes.Count).IsEqualTo(facadeTypes);
			await Assert.That(privateCoreLib.ManifestModule!.TopLevelTypes.Count(t => t.Namespace == "System" && t.Name == "Object")).IsEqualTo(1)
				.Because("the core library already defines System.Object, so no second one is added");
		}
	}

	[Test]
	public async Task MscorlibStaysTheCoreLibraryWithoutPrivateCoreLib()
	{
		AssemblyDefinition mscorlib = Read(CoreClrTestPlayer.Mscorlib());
		AssemblyDefinition game = Read(CoreClrTestPlayer.GameAssembly());
		await Assert.That(CoreLibrary.Find([game, mscorlib])).IsSameReferenceAs(mscorlib);
	}

	[Test]
	public async Task PrivateCoreLibIsTheCoreLibraryWhenMscorlibIsAFacade()
	{
		AssemblyDefinition facade = Read(CoreClrTestPlayer.Facade(CoreLibrary.MscorlibName, new Version(4, 0, 0, 0)));
		AssemblyDefinition privateCoreLib = Read(CoreClrTestPlayer.PrivateCoreLib());
		using (Assert.Multiple())
		{
			await Assert.That(CoreLibrary.Find([facade, privateCoreLib])).IsSameReferenceAs(privateCoreLib);
			await Assert.That(CoreLibrary.Find([privateCoreLib])).IsSameReferenceAs(privateCoreLib);
		}
	}

	[Test]
	public async Task MscorlibThatDefinesSystemObjectWinsOverPrivateCoreLib()
	{
		AssemblyDefinition mscorlib = Read(CoreClrTestPlayer.Mscorlib());
		AssemblyDefinition privateCoreLib = Read(CoreClrTestPlayer.PrivateCoreLib());
		await Assert.That(CoreLibrary.Find([privateCoreLib, mscorlib])).IsSameReferenceAs(mscorlib);
	}

	[Test]
	public async Task NoCoreLibraryIsFoundAmongOtherAssemblies()
	{
		AssemblyDefinition game = Read(CoreClrTestPlayer.GameAssembly());
		await Assert.That(CoreLibrary.Find([game])).IsNull();
	}

	[Test]
	[Arguments("mscorlib", true)]
	[Arguments("System.Private.CoreLib", true)]
	[Arguments("netstandard", false)]
	[Arguments("System.Runtime", false)]
	[Arguments(null, false)]
	public async Task OnlyMscorlibAndPrivateCoreLibAreCoreLibraryNames(string? name, bool expected)
	{
		await Assert.That(CoreLibrary.IsCoreLibraryName(name)).IsEqualTo(expected);
	}

	internal static CoreClrManager LoadCoreClrPlayer(VirtualFileSystem fileSystem)
	{
		PlatformGameStructure platform = CoreClrTestPlayer.Detect(fileSystem) ?? throw new InvalidOperationException("The player was not detected.");
		platform.CollectFiles(true);
		CoreClrManager manager = new(_ => { });
		manager.Initialize(platform);
		return manager;
	}

	internal static GameData CreateGameData(IAssemblyManager manager)
	{
		return new GameData(new GameBundle(), new UnityVersion(7000, 0, 0, UnityVersionType.Alpha, 23), manager, null);
	}

	private static TypeDefinition GetGameType(CoreClrManager manager)
	{
		AssemblyDefinition game = manager.GetAssemblies().Single(a => a.Name == "Assembly-CSharp");
		return game.ManifestModule!.TopLevelTypes.Single(t => t.Name == CoreClrTestPlayer.GameTypeName);
	}

	private static AssemblyDefinition Read(byte[] image)
	{
		return AssemblyDefinition.FromBytes(image, createRuntimeContext: false);
	}
}
