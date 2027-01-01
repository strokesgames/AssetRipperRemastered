using AsmResolver.DotNet;
using AssetRipper.Export.Scripts;
using AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;
using AssetRipper.Export.UnityProjects.Scripts.AssemblyDefinitions;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.ProjectDecompiler;

namespace AssetRipper.Export.UnityProjects.Scripts;

internal partial class ScriptDecompiler
{
	private readonly ILSpyAssemblyResolver assemblyResolver;
	public LanguageVersion LanguageVersion { get; set; } = LanguageVersion.CSharp7_3;
	public ScriptContentLevel ScriptContentLevel { get; set; } = ScriptContentLevel.Level2;
	public ScriptingBackend ScriptingBackend { get; set; } = ScriptingBackend.Unknown;
	public bool FullyQualifiedTypeNames { get; set; } = false;

	/// <summary>
	/// Assemblies whose methods were replaced by "Just Make It Compile". Their stub bodies are made safe to call.
	/// </summary>
	public IReadOnlySet<string> ShelledAssemblies { get; set; } = new HashSet<string>();

	/// <summary>
	/// Errors the decompiler recorded, by assembly. Methods it could not decompile contain an error comment instead of code.
	/// </summary>
	public List<string> Errors { get; } = [];

	/// <summary>
	/// Receives the assemblies that could not be decompiled completely. When null, they are only logged.
	/// </summary>
	public SkipReport? Skipped
	{
		get => assemblyResolver.Unreadable.Skipped;
		set => assemblyResolver.Unreadable.Skipped = value;
	}

	/// <summary>
	/// Whether an assembly, by name, is exported as decompiled source.
	/// </summary>
	/// <remarks>
	/// The accessibility an override needs depends on how the compiler sees the member it overrides. See <see cref="OverrideAccessibilityTransform"/>.
	/// </remarks>
	public Func<string, bool> IsDecompiledAssembly { get; set; } = _ => false;

	public ScriptDecompiler(IAssemblyManager assemblyManager) : this(new ILSpyAssemblyResolver(assemblyManager), assemblyManager.ScriptingBackend) { }
	private ScriptDecompiler(ILSpyAssemblyResolver assemblyResolver, ScriptingBackend scriptingBackend)
	{
		this.assemblyResolver = assemblyResolver;
		ScriptingBackend = scriptingBackend;
	}

	public void DecompileWholeProject(AssemblyDefinition assembly, string outputFolder, FileSystem fileSystem)
	{
		CustomWholeProjectDecompiler decompiler = CreateProjectDecompiler(assembly, fileSystem);
		DecompileWholeProject(decompiler, assembly, outputFolder);
		foreach (var error in decompiler.Errors)
		{
			Errors.Add($"{assembly.Name}: {error}");
		}
		if (Skipped is not null)
		{
			RecordedDecompilerErrors.Report(decompiler, assembly, ExportSteps.Decompiling, Skipped);
		}
	}

	private CustomWholeProjectDecompiler CreateProjectDecompiler(AssemblyDefinition assembly, FileSystem fileSystem)
	{
		DecompilerSettings settings = new();

		settings.SetLanguageVersion(LanguageVersion);

		settings.AlwaysShowEnumMemberValues = true;
		settings.ShowXmlDocumentation = true;

		settings.UseNestedDirectoriesForNamespaces = true;

		if (FullyQualifiedTypeNames)
		{
			settings.AlwaysUseGlobal = true;
			settings.UsingDeclarations = false;
		}

		bool shelled = assembly.Name is not null && ShelledAssemblies.Contains(assembly.Name.ToString());
		// Level 3 fills methods with code that names types of Unity, which games compiled with IL2CPP can have more than one of.
		bool hasStrippedNames = ScriptContentLevel is ScriptContentLevel.Level3 && ScriptingBackend is ScriptingBackend.IL2Cpp;
		if (hasStrippedNames)
		{
			// Without the arguments that equal the default values, a call can fit two overloads, and -0 would become 0.
			settings.OptionalArguments = false;
		}
		CustomWholeProjectDecompiler decompiler = new(settings, assemblyResolver, fileSystem, assembly.Name ?? "", shelled, hasStrippedNames, IsDecompiledAssembly);
		if (fileSystem is VirtualFileSystem)
		{
			// The decompiler writes files in parallel, and the in-memory file system is not thread-safe.
			decompiler.MaxDegreeOfParallelism = 1;
		}
		return decompiler;
	}

	private void DecompileWholeProject(WholeProjectDecompiler decompiler, AssemblyDefinition assembly, string outputFolder)
	{
		try
		{
			decompiler.DecompileProject(assemblyResolver.Resolve(assembly), outputFolder, TextWriter.Null);
		}
		catch (Exception exception) when (Skipped is not null && SkippableFailure.IsSkippable(exception))
		{
			Skipped.Add(assembly, ExportSteps.Decompiling, exception);
		}
		catch (Exception exception) when (Skipped is null)
		{
			Logger.Error(exception);
		}
	}

	/// <summary>
	/// The names of the assemblies that the code and the attributes of an assembly use.
	/// </summary>
	/// <remarks>
	/// Cpp2IL does not add the assemblies a type uses to <see cref="ModuleDefinition.AssemblyReferences"/>, so for an IL2CPP game they come
	/// from the written module. Decompiling the assembly has already written it, and the resolver keeps the result. The written module
	/// lacks the assemblies that only attribute arguments refer to, see <see cref="AttributeArgumentReferences"/>.
	/// </remarks>
	public IReadOnlyCollection<string> GetUsedAssemblies(AssemblyDefinition assembly)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		try
		{
			names.UnionWith(assemblyResolver.Resolve(assembly).AssemblyReferences.Select(reference => reference.Name));
			names.UnionWith(AttributeArgumentReferences.Find(assembly));
		}
		catch (Exception exception)
		{
			Logger.Error(LogCategory.Export, $"The references of {assembly.Name} could not be read.", exception);
		}
		return names;
	}

	private sealed partial class CustomWholeProjectDecompiler(DecompilerSettings settings, ILSpyAssemblyResolver assemblyResolver, FileSystem fileSystem, string assemblyName, bool shelled, bool hasStrippedNames, Func<string, bool> isDecompiledAssembly) : ILSpyWholeProjectDecompiler(settings, assemblyResolver, NullProjectFileWriter.Instance, fileSystem)
	{
		protected override CSharpDecompiler CreateDecompiler(ICSharpCode.Decompiler.TypeSystem.DecompilerTypeSystem ts)
		{
			CSharpDecompiler decompiler = base.CreateDecompiler(ts);
			decompiler.AstTransforms.Add(new OverrideAccessibilityTransform(isDecompiledAssembly));
			decompiler.AstTransforms.Add(new ProtectedAccessTransform());
			if (hasStrippedNames)
			{
				RecoveredCodeStyle.AddTransforms(decompiler);
			}
			if (shelled)
			{
				decompiler.AstTransforms.Add(new ShellBodyTransform());
			}
			return decompiler;
		}

		protected override bool IncludeTypeWhenDecompilingProject(ICSharpCode.Decompiler.Metadata.MetadataFile module, System.Reflection.Metadata.TypeDefinitionHandle type)
		{
			// Unity 7 adds these registration types to every assembly it compiles, so decompiled copies would be defined twice.
			return !UnityRegeneratedTypes.IsRegeneratedByUnity(module.Metadata, type) && base.IncludeTypeWhenDecompilingProject(module, type);
		}

		protected override TextWriter CreateFile(string path)
		{
			if (FileSystem.Path.GetFileName(path) is "UnitySourceGeneratedAssemblyMonoScriptTypes_v1.cs")
			{
				// UnitySourceGeneratedAssemblyMonoScriptTypes_v1 is generated by Unity and should not be decompiled
				return TextWriter.Null;
			}

			return base.CreateFile(ReplaceEditorFolders(path));
		}

		protected override void CreateDirectory(string path)
		{
			base.CreateDirectory(ReplaceEditorFolders(path));
		}

		private string ReplaceEditorFolders(string path)
		{
			// The folders that lead to the project keep their names.
			return path.StartsWith(TargetDirectory, StringComparison.Ordinal)
				? $"{TargetDirectory}{EditorFolderNames.Replace(assemblyName, path[TargetDirectory.Length..])}"
				: path;
		}
	}
}
