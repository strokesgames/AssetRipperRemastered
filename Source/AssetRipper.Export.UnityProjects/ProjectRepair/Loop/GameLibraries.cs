using AsmResolver.DotNet;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using ICSharpCode.Decompiler.Metadata;
using System.Buffers;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The assemblies of the game as they are before the repair.
/// </summary>
/// <remarks>
/// The decompiler reads the same bytes, so a metadata token in the syntax tree of a script is also one here.
/// </remarks>
/// <param name="folder">The folder with the assemblies, <c>AuxiliaryFiles/ProjectRepair/Game</c>.</param>
internal sealed class GameLibraries(string folder) : IDisposable
{
	private static readonly SearchValues<char> PathCharacters = SearchValues.Create(@"/\:");

	private readonly Lock gate = new();
	private readonly Dictionary<string, PEFile?> libraries = new(StringComparer.Ordinal);

	/// <summary>
	/// The folder with the assemblies.
	/// </summary>
	public string Folder { get; } = folder;

	/// <summary>
	/// The names of all assemblies.
	/// </summary>
	public IReadOnlyList<string> Names => [.. Directory.EnumerateFiles(Folder, "*.dll").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal)!];

	/// <summary>
	/// Writes all assemblies of a loaded game.
	/// </summary>
	/// <param name="manager">The assemblies.</param>
	/// <param name="folder">A folder that does not have to exist.</param>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	public static void Write(IAssemblyManager manager, string folder, ExportControl? control)
	{
		Directory.CreateDirectory(folder);
		List<AssemblyDefinition> assemblies = [.. manager.GetAssemblies()];
		for (int i = 0; i < assemblies.Count; i++)
		{
			AssemblyDefinition assembly = assemblies[i];
			string name = $"{assembly.Name}.dll";
			if (name.AsSpan().ContainsAny(PathCharacters))
			{
				// The name comes from the game, and it must not lead to another folder.
				Logger.Warning(LogCategory.Export, $"{assembly.Name} is no name for a file, so the repair does without this assembly.");
				continue;
			}
			try
			{
				using FileStream file = File.Create(Path.Join(folder, name));
				manager.SaveAssembly(assembly, file);
			}
			catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
			{
				// Only the scripts that need this assembly are harder to repair then.
				Logger.Warning(LogCategory.Export, $"{assembly.Name} could not be written for the repair: {exception.Message}");
			}
			control?.StepFinished(i, assemblies.Count);
		}
	}

	/// <summary>
	/// Reads an assembly.
	/// </summary>
	/// <param name="assembly">Its name.</param>
	/// <returns>The assembly, or null if the game has none with this name or it cannot be read.</returns>
	public PEFile? Find(string assembly)
	{
		lock (gate)
		{
			if (!libraries.TryGetValue(assembly, out PEFile? library))
			{
				library = Read(assembly);
				libraries.Add(assembly, library);
			}
			return library;
		}
	}

	/// <summary>
	/// Frees the memory. The files stay.
	/// </summary>
	public void Dispose()
	{
		lock (gate)
		{
			foreach (PEFile? library in libraries.Values)
			{
				library?.Dispose();
			}
			libraries.Clear();
		}
	}

	private PEFile? Read(string assembly)
	{
		string path = Path.Join(Folder, $"{assembly}.dll");
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			return new PEFile(path, PEStreamOptions.PrefetchEntireImage);
		}
		catch (Exception exception) when (exception is BadImageFormatException or MetadataFileNotSupportedException or IOException)
		{
			Logger.Warning(LogCategory.Export, $"{assembly} could not be read for the repair: {exception.Message}");
			return null;
		}
	}
}
