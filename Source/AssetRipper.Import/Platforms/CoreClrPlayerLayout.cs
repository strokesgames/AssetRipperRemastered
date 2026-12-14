using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;

namespace AssetRipper.Import.Platforms;

/// <summary>
/// Finds the assemblies of Unity 7 CoreCLR players.
/// </summary>
/// <remarks>
/// <para>
/// A CoreCLR player keeps all of its assemblies, the .NET class library included, in a Managed folder next to the executable,
/// not in the data folder as Mono players do. The native runtime is in CoreCLR/native.
/// </para>
/// <para>
/// The layout is recognized by the Managed folder together with either System.Private.CoreLib.dll, the core library only CoreCLR ships,
/// or the native runtime. A Mono player never ships System.Private.CoreLib.dll, and its Managed folder is in the data folder,
/// so a Mono player that happens to have another folder named Managed is not mistaken for a CoreCLR player.
/// Callers check for IL2CPP and Mono first, so their detection does not change.
/// </para>
/// </remarks>
internal static class CoreClrPlayerLayout
{
	/// <summary>
	/// The file name of the CoreCLR core library, which defines System.Object.
	/// </summary>
	public const string CoreLibraryFileName = "System.Private.CoreLib.dll";

	private const string ManagedFolderName = "Managed";
	private const string RuntimeFolderName = "CoreCLR";
	private const string NativeFolderName = "native";

	/// <summary>
	/// The native runtime on Windows, Linux and macOS.
	/// </summary>
	private static readonly string[] NativeRuntimeFileNames = ["coreclr.dll", "libcoreclr.so", "libcoreclr.dylib"];

	/// <summary>
	/// Finds the Managed folder of a CoreCLR player and logs it.
	/// </summary>
	/// <param name="rootPath">The folder that holds the executable.</param>
	/// <param name="fileSystem">The file system.</param>
	/// <param name="managedPath">The Managed folder next to the executable.</param>
	/// <returns>True if the folder is a CoreCLR player.</returns>
	public static bool TryGetManagedPath(string rootPath, FileSystem fileSystem, [NotNullWhen(true)] out string? managedPath)
	{
		if (!TryFind(rootPath, fileSystem, out managedPath))
		{
			return false;
		}
		string runtime = HasNativeRuntime(rootPath, fileSystem) ? "with" : "without";
		Logger.Info(LogCategory.Import, $"Found a CoreCLR player {runtime} its native runtime. Its assemblies are in '{managedPath}'.");
		return true;
	}

	/// <summary>
	/// Warns when a folder detected as a Mono player also has the CoreCLR layout, which happens when a Unity 7 build
	/// is made into a folder that still holds an older Mono build.
	/// </summary>
	public static void WarnIfAlsoPresent(string rootPath, FileSystem fileSystem)
	{
		if (TryFind(rootPath, fileSystem, out string? managedPath))
		{
			Logger.Warning(LogCategory.Import, $"The data folder has Mono assemblies, so the CoreCLR assemblies in '{managedPath}' are ignored. If this is a Unity 7 build, delete the data folder's Managed folder, which an older build left behind.");
		}
	}

	/// <summary>
	/// Whether a set of collected assemblies includes the CoreCLR core library.
	/// </summary>
	/// <param name="assemblies">File names and paths of the assemblies.</param>
	public static bool HasCoreLibrary(IReadOnlyDictionary<string, string> assemblies)
	{
		return assemblies.Keys.Any(static name => string.Equals(name, CoreLibraryFileName, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Whether the CoreCLR native runtime is next to the executable.
	/// </summary>
	public static bool HasNativeRuntime(string rootPath, FileSystem fileSystem)
	{
		string nativePath = fileSystem.Path.Join(rootPath, RuntimeFolderName, NativeFolderName);
		return fileSystem.Directory.Exists(nativePath)
			&& NativeRuntimeFileNames.Any(name => fileSystem.File.Exists(fileSystem.Path.Join(nativePath, name)));
	}

	private static bool TryFind(string rootPath, FileSystem fileSystem, [NotNullWhen(true)] out string? managedPath)
	{
		string path = fileSystem.Path.Join(rootPath, ManagedFolderName);
		if (fileSystem.Directory.Exists(path)
			&& fileSystem.Directory.GetFiles(path, "*.dll").Length > 0
			&& (fileSystem.File.Exists(fileSystem.Path.Join(path, CoreLibraryFileName)) || HasNativeRuntime(rootPath, fileSystem)))
		{
			managedPath = path;
			return true;
		}
		managedPath = null;
		return false;
	}
}
