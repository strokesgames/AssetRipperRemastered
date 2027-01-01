using AsmResolver.DotNet;
using AsmResolver.PE.File;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using System.Diagnostics;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Loads the assemblies of a Unity 7 CoreCLR player.
/// </summary>
/// <remarks>
/// CoreCLR players ship their original IL like Mono players, so everything after loading treats both alike.
/// The difference is the core library: System.Private.CoreLib defines System.Object, while mscorlib, netstandard and System.Runtime
/// only forward types to it. System.Private.CoreLib is loaded first and becomes the core library of the runtime context,
/// as it is for the CoreCLR runtime itself. Every facade stays loaded, so that no reference falls back to the .NET installation
/// of the machine running the import.
/// </remarks>
public sealed class CoreClrManager : BaseManager
{
	public override ScriptingBackend ScriptingBackend => ScriptingBackend.CoreClr;

	public CoreClrManager(Action<string> requestAssemblyCallback) : base(requestAssemblyCallback)
	{
	}

	public override void Initialize(PlatformGameStructure gameStructure)
	{
		Logger.Info(LogCategory.Import, $"During CoreCLR initialization, found {gameStructure.Assemblies.Count} assemblies");

		Debug.Assert(RuntimeContext is null);

		AssemblyDefinition? coreLibrary = null;
		if (CoreLibrary.TryGetPrivateCoreLibPath(gameStructure.Assemblies, out string? coreLibraryPath))
		{
			coreLibrary = TryLoad(coreLibraryPath, gameStructure.FileSystem);
		}
		if (coreLibrary is null)
		{
			Logger.Warning(LogCategory.Import, $"{CoreLibrary.PrivateCoreLibName} could not be loaded, so a reference assembly stands in for it.");
			coreLibrary = LoadStandInCoreLibrary();
		}

		// CoreCLR players of Unity 7 run on .NET 10.
		RuntimeContext runtimeContext = new RuntimeContext(DotNetRuntimeInfo.NetCoreApp(10, 0), (bool?)null, coreLibrary);
		runtimeContext.AddAssembly(coreLibrary);
		Debug.Assert(RuntimeContext is not null);

		foreach (string assemblyPath in gameStructure.Assemblies.Values)
		{
			if (assemblyPath != coreLibraryPath)
			{
				TryLoad(assemblyPath, gameStructure.FileSystem);
			}
		}
	}

	/// <summary>
	/// Stands in for a missing or unreadable System.Private.CoreLib.
	/// </summary>
	/// <remarks>
	/// The reference assembly for System.Runtime defines the core types. It is renamed, so that the facades that forward to
	/// System.Private.CoreLib resolve into it, and so that it does not collide with the game's own System.Runtime facade.
	/// </remarks>
	private AssemblyDefinition LoadStandInCoreLibrary()
	{
		AssemblyDefinition assembly = AssemblyDefinition.FromBytes(Basic.Reference.Assemblies.Net110.ReferenceInfos.SystemRuntime.ImageBytes, createRuntimeContext: false);
		assembly.Name = CoreLibrary.PrivateCoreLibName;
		assembly.ManifestModule!.Name = $"{CoreLibrary.PrivateCoreLibName}.dll";
		Add(assembly);
		return assembly;
	}

	private AssemblyDefinition? TryLoad(string assemblyPath, FileSystem fileSystem)
	{
		string assemblyName = fileSystem.Path.GetFileName(assemblyPath);
		bool? isDotNetModule = IsDotNetModule(assemblyPath, fileSystem);
		if (isDotNetModule is null)
		{
			Logger.Info(LogCategory.Import, $"Skipping non-PE file: {assemblyName}");
			return null;
		}
		else if (isDotNetModule is false)
		{
			Logger.Info(LogCategory.Import, $"Skipping native assembly: {assemblyName}");
			return null;
		}
		else
		{
			return TryLoadAssembly(assemblyPath, fileSystem);
		}
	}

	private static bool? IsDotNetModule(string path, FileSystem fileSystem)
	{
		try
		{
			using Stream stream = fileSystem.File.OpenRead(path);
			PEFile peFile = PEFile.FromStream(stream);
			return peFile.OptionalHeader.GetDataDirectory(DataDirectoryIndex.ClrDirectory).IsPresentInPE;
		}
		catch (BadImageFormatException)
		{
			return null;
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			// The file is damaged, for example cut off. Loading it fails as well, and then it is reported.
			return true;
		}
	}
}
