using AsmResolver.DotNet;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Finds the core library, the assembly that defines System.Object.
/// </summary>
/// <remarks>
/// Mono games ship mscorlib as their core library. The .NET class library of Unity 7, used by CoreCLR players, ships System.Private.CoreLib instead,
/// and its mscorlib and netstandard only forward types to it. Treating such a facade as the core library would put a second System.Object into the game.
/// </remarks>
public static class CoreLibrary
{
	/// <summary>
	/// The core library of Mono and of the .NET Framework.
	/// </summary>
	public const string MscorlibName = "mscorlib";

	/// <summary>
	/// The core library of CoreCLR.
	/// </summary>
	public const string PrivateCoreLibName = "System.Private.CoreLib";

	private const string AssemblyExtension = ".dll";

	/// <summary>
	/// Whether an assembly name is that of a core library, which defines the types every other assembly depends on.
	/// </summary>
	public static bool IsCoreLibraryName(string? assemblyName)
	{
		return assemblyName is MscorlibName or PrivateCoreLibName;
	}

	/// <summary>
	/// Chooses the core library among loaded assemblies.
	/// </summary>
	/// <returns>
	/// System.Private.CoreLib when it is loaded and mscorlib is either absent or does not define System.Object.
	/// Otherwise mscorlib, or null when it is absent too. Without System.Private.CoreLib, this is always mscorlib.
	/// </returns>
	public static AssemblyDefinition? Find(IEnumerable<AssemblyDefinition> assemblies)
	{
		AssemblyDefinition? mscorlib = null;
		AssemblyDefinition? privateCoreLib = null;
		foreach (AssemblyDefinition assembly in assemblies)
		{
			if (mscorlib is null && assembly.Name == MscorlibName)
			{
				mscorlib = assembly;
			}
			else if (privateCoreLib is null && assembly.Name == PrivateCoreLibName)
			{
				privateCoreLib = assembly;
			}
		}
		return privateCoreLib is not null && (mscorlib is null || !DefinesSystemObject(mscorlib)) ? privateCoreLib : mscorlib;
	}

	/// <summary>
	/// Finds System.Private.CoreLib among collected assembly files.
	/// </summary>
	/// <param name="assemblies">File names and paths of the assemblies.</param>
	/// <param name="path">The path of System.Private.CoreLib.dll.</param>
	public static bool TryGetPrivateCoreLibPath(IReadOnlyDictionary<string, string> assemblies, [NotNullWhen(true)] out string? path)
	{
		const string FileName = PrivateCoreLibName + AssemblyExtension;
		if (assemblies.TryGetValue(FileName, out path))
		{
			return true;
		}
		foreach ((string name, string assemblyPath) in assemblies)
		{
			if (string.Equals(name, FileName, StringComparison.OrdinalIgnoreCase))
			{
				path = assemblyPath;
				return true;
			}
		}
		path = null;
		return false;
	}

	private static bool DefinesSystemObject(AssemblyDefinition assembly)
	{
		return assembly.ManifestModule?.TopLevelTypes.Any(static type => type.Namespace == "System" && type.Name == "Object") ?? false;
	}
}
