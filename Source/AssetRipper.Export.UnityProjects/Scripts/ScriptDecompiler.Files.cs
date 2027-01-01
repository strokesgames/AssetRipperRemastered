using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using Srm = System.Reflection.Metadata;

namespace AssetRipper.Export.UnityProjects.Scripts;

partial class ScriptDecompiler
{
	private readonly Lock openersGate = new();
	private readonly Dictionary<string, CustomWholeProjectDecompiler> openers = new(StringComparer.Ordinal);

	/// <summary>
	/// Decompiles the types of one file again, the same way as <see cref="DecompileWholeProject(AssemblyDefinition, string, FileSystem)"/> does.
	/// </summary>
	/// <remarks>
	/// The settings of this decompiler have to be final before the first file is opened. Several threads can open files at the same time.
	/// </remarks>
	/// <param name="assembly">The assembly.</param>
	/// <param name="file">The file inside of the folder of the assembly, such as <c>Game/Door.cs</c>. Upper and lower case are the same.</param>
	/// <param name="relativePath">The same file, relative to the project.</param>
	/// <returns>
	/// The printed file, whose text the caller has to compare with the file on the disk. It is null if no type belongs to the file, as for
	/// <c>Properties/AssemblyInfo.cs</c>, or if the types cannot be decompiled.
	/// </returns>
	internal OpenedScript? OpenFile(AssemblyDefinition assembly, string file, string relativePath)
	{
		string name = assembly.Name!;
		CustomWholeProjectDecompiler? opener;
		lock (openersGate)
		{
			if (!openers.TryGetValue(name, out opener))
			{
				opener = CreateProjectDecompiler(assembly, LocalFileSystem.Instance);
				openers.Add(name, opener);
			}
		}
		try
		{
			return opener.OpenFile(assemblyResolver.Resolve(assembly), name, file, relativePath);
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			Logger.Error(LogCategory.Export, $"{relativePath} could not be decompiled again.", exception);
			return null;
		}
	}

	private sealed partial class CustomWholeProjectDecompiler
	{
		private readonly Lock filesGate = new();
		private DecompilerTypeSystem? typeSystem;
		private ILookup<string, Srm.TypeDefinitionHandle>? typesByFile;

		public OpenedScript? OpenFile(MetadataFile module, string assembly, string file, string relativePath)
		{
			lock (filesGate)
			{
				typeSystem ??= new DecompilerTypeSystem(module, AssemblyResolver, Settings);
				typesByFile ??= module.Metadata.GetTopLevelTypeDefinitions().ToLookup(type => GetFileName(module.Metadata, type), StringComparer.OrdinalIgnoreCase);
			}

			List<Srm.TypeDefinitionHandle> types = [.. typesByFile[WithSlashes(file)]];
			List<Srm.TypeDefinitionHandle> included = types.FindAll(type => IncludeTypeWhenDecompilingProject(module, type));
			if (types.Count == 0)
			{
				return null;
			}
			// A type that is left out gets a file of its own after all if other code uses it.
			SyntaxTree tree = CreateDecompiler(typeSystem).DecompileTypes(included.Count > 0 ? included : types);
			OpenedScript script = new(assembly, relativePath, tree, Settings.CSharpFormattingOptions);
			script.Print();
			return script;
		}

		private string GetFileName(Srm.MetadataReader metadata, Srm.TypeDefinitionHandle type)
		{
			Srm.TypeDefinition definition = metadata.GetTypeDefinition(type);
			return EditorFolderNames.Replace(assemblyName, WithSlashes(GetFileNameForType(metadata.GetString(definition.Namespace), metadata.GetString(definition.Name), ".cs")));
		}

		private static string WithSlashes(string path)
		{
			return path.Replace(Path.DirectorySeparatorChar, '/');
		}
	}
}
