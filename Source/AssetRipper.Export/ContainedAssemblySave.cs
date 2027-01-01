using AsmResolver.DotNet;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;

namespace AssetRipper.Export;

/// <summary>
/// Saves the script assemblies of a game, so that a damaged one does not end the export of the others.
/// </summary>
public static class ContainedAssemblySave
{
	private static SkipStep SavingAssembly { get; } = new("could not be saved", "The file is missing in the export.");

	/// <summary>
	/// Whether an assembly has a name, without which it has no file name. One without a name is reported.
	/// </summary>
	public static bool HasName(this AssemblyDefinition assembly, SkipReport skipped)
	{
		if (!string.IsNullOrEmpty(assembly.Name))
		{
			return true;
		}
		skipped.Add(new SkippedItem("An assembly", assembly.ManifestModule?.Name, SavingAssembly, "It has no name."));
		return false;
	}

	/// <summary>
	/// Saves an assembly.
	/// </summary>
	/// <param name="manager">The assemblies of the game.</param>
	/// <param name="assembly">The assembly.</param>
	/// <param name="path">The path of the new file.</param>
	/// <param name="fileSystem">The file system to write to.</param>
	/// <param name="skipped">Receives the assembly if it cannot be saved.</param>
	/// <returns>True if the assembly was saved. Otherwise there is no file.</returns>
	public static bool TrySaveAssembly(this IAssemblyManager manager, AssemblyDefinition assembly, string path, FileSystem fileSystem, SkipReport skipped)
	{
		return skipped.Run(assembly, SavingAssembly, _ =>
		{
			// Building the file is what fails for a damaged assembly, so it comes before the file is created.
			manager.GetStreamForAssembly(assembly);
			manager.SaveAssembly(assembly, path, fileSystem);
		});
	}
}
