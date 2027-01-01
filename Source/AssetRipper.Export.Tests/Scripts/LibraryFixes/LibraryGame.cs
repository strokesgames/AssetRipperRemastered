using AsmResolver.DotNet;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;

namespace AssetRipper.Export.Tests.Scripts.LibraryFixes;

/// <summary>
/// An IL2CPP game with libraries that a test compiles, and the scripts of a project that use them.
/// </summary>
internal sealed class LibraryGame : IDisposable
{
	private static readonly string Runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
	private static readonly string[] CoreLibraries = [Path.Combine(Runtime, "System.Runtime.dll"), Path.Combine(Runtime, "System.Private.CoreLib.dll")];

	private readonly string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"LibraryGame_{Guid.NewGuid():N}");
	private readonly Il2CppGameManager manager = new();
	private readonly RuntimeContext context;

	public LibraryGame()
	{
		AssemblyDefinition coreLibrary = AssemblyDefinition.FromBytes(File.ReadAllBytes(CoreLibraries[1]), createRuntimeContext: false);
		context = new RuntimeContext(DotNetRuntimeInfo.NetCoreApp(9, 0), (bool?)null, coreLibrary);
		context.AddAssembly(coreLibrary);
	}

	/// <summary>
	/// The file of a library as the compiler wrote it.
	/// </summary>
	public string GetOriginalPath(string name) => Path.Combine(folder, "original", $"{name}.dll");

	/// <summary>
	/// Compiles a library that can use the ones before it, and loads it.
	/// </summary>
	/// <param name="name">The name of the library.</param>
	/// <param name="source">Its code.</param>
	/// <param name="change">Changes the file of the library before it is loaded, or null.</param>
	public async Task<AssemblyDefinition> AddLibrary(string name, string source, Action<string>? change = null)
	{
		IEnumerable<string> others = manager.GetAssemblies().Select(assembly => GetOriginalPath(assembly.Name!));
		await Assert.That(await SourceCompiler.Compile(source, [.. CoreLibraries, .. others], Path.Combine(folder, "original"), name)).IsEmpty();
		change?.Invoke(GetOriginalPath(name));

		// The manager keeps the stream, so it stays open.
		AssemblyDefinition library = manager.Read(new MemoryStream(await File.ReadAllBytesAsync(GetOriginalPath(name))), $"{name}.dll");
		if (library.RuntimeContext is null)
		{
			context.AddAssembly(library);
		}
		return library;
	}

	public void Process(IAssetProcessor processor)
	{
		processor.Process(new GameData(new GameBundle(), UnityVersion.Parse("2022.3.62f3"), manager, null));
	}

	/// <summary>
	/// The file of a library as an export writes it.
	/// </summary>
	/// <remarks>
	/// The manager keeps the file that was loaded or saved. After a test has changed something itself, it has to save the library once, so
	/// that the manager has the changed one.
	/// </remarks>
	public byte[] Save(AssemblyDefinition library)
	{
		manager.ClearStreamCache();
		return ((MemoryStream)manager.GetStreamForAssembly(library)).ToArray();
	}

	/// <summary>
	/// Saves the libraries like an export and compiles scripts that use them.
	/// </summary>
	/// <param name="source">The scripts.</param>
	/// <param name="replacements">Files that the project uses instead of the libraries with the same name.</param>
	/// <returns>The errors.</returns>
	public async Task<List<string>> CompileScripts(string source, params string[] replacements)
	{
		string saved = Path.Combine(folder, $"saved_{Guid.NewGuid():N}");
		Directory.CreateDirectory(saved);
		List<string> references = [.. CoreLibraries, .. replacements];
		foreach (AssemblyDefinition assembly in manager.GetAssemblies())
		{
			string name = $"{assembly.Name}.dll";
			if (!replacements.Any(path => Path.GetFileName(path) == name))
			{
				string path = Path.Combine(saved, name);
				await File.WriteAllBytesAsync(path, ((MemoryStream)manager.GetStreamForAssembly(assembly)).ToArray());
				references.Add(path);
			}
		}
		return await SourceCompiler.Compile(source, references, saved, "Assembly-CSharp");
	}

	public void Dispose()
	{
		manager.Dispose();
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
	}

	private sealed class Il2CppGameManager() : BaseManager(_ => { })
	{
		public override ScriptingBackend ScriptingBackend => ScriptingBackend.IL2Cpp;
	}
}
