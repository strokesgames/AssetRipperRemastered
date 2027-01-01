using AsmResolver.DotNet;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using ICSharpCode.Decompiler.Metadata;
using IAssemblyResolver = ICSharpCode.Decompiler.Metadata.IAssemblyResolver;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The assemblies of a game for the decompiler, read through views of its own.
/// </summary>
/// <remarks>
/// An export reads the same assemblies through one shared stream, and writes the ones that are not written yet. Neither can happen
/// beside somebody else, so an assembly is only taken while no export runs. The export waits for one assembly at most. What was taken once
/// is never asked for again.
/// </remarks>
/// <param name="manager">The assemblies of the game.</param>
/// <param name="tryRunWhileIdle">Runs an action while no export can run, or returns false when one is running.</param>
internal sealed class ScriptAssemblies(IAssemblyManager manager, Func<Action, bool> tryRunWhileIdle) : IAssemblyResolver
{
	private readonly Lock gate = new();
	/// <summary>
	/// The assemblies by name. The ones that the game does not have are null.
	/// </summary>
	private readonly Dictionary<string, PEFile?> files = new(StringComparer.Ordinal);
	/// <summary>
	/// The names of the assemblies that other ones refer to, but that are damaged.
	/// </summary>
	private readonly HashSet<string> damaged = new(StringComparer.Ordinal);

	/// <summary>
	/// Gets an assembly of the game.
	/// </summary>
	/// <param name="name">The name without an extension.</param>
	/// <returns>The assembly, or null when the game does not have it.</returns>
	/// <exception cref="ScriptsBusyException">An export runs, and the assembly was not taken before.</exception>
	public PEFile? Get(string name)
	{
		lock (gate)
		{
			if (!files.TryGetValue(name, out PEFile? file))
			{
				MemoryStream? data = null;
				if (!tryRunWhileIdle(() => data = Read(name)))
				{
					throw new ScriptsBusyException();
				}
				file = data is null ? null : new PEFile(name, data);
				files.Add(name, file);
			}
			return file;
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The decompiler gives up when a reference cannot be read, but it can work without one. So a damaged assembly is a missing one here, as
	/// it is in an export.
	/// </remarks>
	public MetadataFile? Resolve(IAssemblyReference reference)
	{
		string name = reference.Name;
		lock (gate)
		{
			if (damaged.Contains(name))
			{
				return null;
			}
			try
			{
				return Get(name);
			}
			catch (Exception ex) when (ex is not ScriptsBusyException && SkippableFailure.IsSkippable(ex))
			{
				damaged.Add(name);
				Logger.Error(LogCategory.General, $"The assembly {name} could not be read, so the code of scripts that use it can be incomplete", ex);
				return null;
			}
		}
	}

	/// <inheritdoc/>
	public Task<MetadataFile?> ResolveAsync(IAssemblyReference reference)
	{
		return Task.Run(() => Resolve(reference));
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Unity makes one module for each assembly, so there are no others to find.
	/// </remarks>
	public MetadataFile? ResolveModule(MetadataFile mainModule, string moduleName)
	{
		return null;
	}

	/// <inheritdoc/>
	public Task<MetadataFile?> ResolveModuleAsync(MetadataFile mainModule, string moduleName)
	{
		return Task.FromResult<MetadataFile?>(null);
	}

	IDisposable? IAssemblyResolver.BeginSnapshot()
	{
		return null;
	}

	private MemoryStream? Read(string name)
	{
		// Other requests read the classes of the same assemblies, and they take the same lock.
		lock (manager)
		{
			AssemblyDefinition? assembly = manager.GetAssemblies().FirstOrDefault(assembly => assembly.Name == name);
			if (assembly is null)
			{
				return null;
			}
			Stream stream = manager.GetStreamForAssembly(assembly);
			if (stream is MemoryStream memory && memory.TryGetBuffer(out ArraySegment<byte> buffer))
			{
				// Nobody changes the bytes once they are written, so only the position has to be our own.
				return new MemoryStream(buffer.Array!, buffer.Offset, buffer.Count, false);
			}
			byte[] data = new byte[stream.Length];
			stream.Position = 0;
			stream.ReadExactly(data);
			return new MemoryStream(data, false);
		}
	}
}

/// <summary>
/// The code of a script needs an assembly that cannot be read while an export runs.
/// </summary>
internal sealed class ScriptsBusyException : Exception
{
}
