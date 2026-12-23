using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.Scripts;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes assemblies, reads them back and prints them as C#, as an export does.
/// </summary>
internal sealed class SourcePrinter : ICSharpCode.Decompiler.Metadata.IAssemblyResolver
{
	private readonly Dictionary<string, PEFile> files = new(StringComparer.Ordinal);

	/// <summary>
	/// The errors that the decompiler found.
	/// </summary>
	public List<string> Errors { get; } = [];

	/// <summary>
	/// Whether names that C# does not allow are changed, as in the export.
	/// </summary>
	public bool ReplacesNames { get; init; }

	/// <summary>
	/// Whether an iterator can have the <c>ref</c> variables that the decompiler makes. The export writes the field itself.
	/// </summary>
	public bool KeepsReferences { get; init; }

	/// <param name="modules">Modules to write, whose bodies must be complete.</param>
	public SourcePrinter(params IEnumerable<ModuleDefinition> modules)
	{
		foreach (ModuleDefinition module in modules)
		{
			Add(module);
		}
	}

	/// <summary>
	/// Writes a module and reads it back. It replaces an assembly of the same name.
	/// </summary>
	public void Add(ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		string name = module.Assembly!.Name!;
		files[name] = new PEFile(name, stream);
	}

	/// <summary>
	/// Reads an assembly from a file.
	/// </summary>
	public void Add(string path)
	{
		files[Path.GetFileNameWithoutExtension(path)] = new PEFile(path);
	}

	/// <summary>
	/// Prints a type.
	/// </summary>
	public string Print(string assembly, string type)
	{
		return Print(assembly, d => d.DecompileTypeAsString(new FullTypeName(type)));
	}

	/// <summary>
	/// Prints a whole assembly as one file.
	/// </summary>
	public string Print(string assembly)
	{
		return Print(assembly, d => d.DecompileWholeModuleAsString());
	}

	private string Print(string assembly, Func<CSharpDecompiler, string> print)
	{
		DecompilerSettings settings = new(LanguageVersion.CSharp7_3);
		settings.ThrowOnAssemblyResolveErrors = false;
		CSharpDecompiler decompiler = new(files[assembly], this, settings);
		decompiler.AstTransforms.Add(new NegatedNumberTransform());
		if (!KeepsReferences)
		{
			decompiler.AstTransforms.Add(new IteratorReferenceTransform());
		}
		if (ReplacesNames)
		{
			decompiler.AstTransforms.Add(new EscapeInvalidIdentifiers());
		}
		string text = print(decompiler);
		Errors.AddRange(decompiler.Errors.Select(e => e.ToString()!));
		return text.ReplaceLineEndings("\n");
	}

	public MetadataFile? Resolve(IAssemblyReference reference)
	{
		return files.GetValueOrDefault(reference.Name);
	}

	public MetadataFile? ResolveModule(MetadataFile mainModule, string moduleName)
	{
		return null;
	}

	public Task<MetadataFile?> ResolveAsync(IAssemblyReference reference)
	{
		return Task.FromResult(Resolve(reference));
	}

	public Task<MetadataFile?> ResolveModuleAsync(MetadataFile mainModule, string moduleName)
	{
		return Task.FromResult<MetadataFile?>(null);
	}

	public IDisposable? BeginSnapshot()
	{
		return null;
	}
}
