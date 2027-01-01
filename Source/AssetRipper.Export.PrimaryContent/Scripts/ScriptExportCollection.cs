using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Export.Scripts;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using System.Xml;

namespace AssetRipper.Export.PrimaryContent.Scripts;

public sealed class ScriptExportCollection : ExportCollectionBase
{
	private static SkipStep Decompiling { get; } = new("could not be decompiled completely", "Some or all of its scripts are missing or incomplete in the export.");

	private readonly SkipReport skipped;

	public ScriptExportCollection(ScriptContentExtractor contentExtractor, SkipReport skipped, LanguageVersion languageVersion = LanguageVersion.Latest)
	{
		this.skipped = skipped;
		ContentExtractor = contentExtractor;
		LanguageVersion = languageVersion;
	}

	public override ScriptContentExtractor ContentExtractor { get; }

	public LanguageVersion LanguageVersion { get; }

	public override IEnumerable<IUnityObjectBase> Assets => [];

	public override string Name => nameof(ScriptExportCollection);

	public override bool Contains(IUnityObjectBase asset) => asset is IMonoScript;

	public override bool Export(string projectDirectory, FileSystem fileSystem)
	{
		IAssemblyManager assemblyManager = ContentExtractor.AssemblyManager;
		ILSpyAssemblyResolver assemblyResolver = new(assemblyManager);
		assemblyResolver.Unreadable.Skipped = skipped;

		string assemblyDirectory = fileSystem.Path.Join(projectDirectory, "Assemblies");
		fileSystem.Directory.Create(assemblyDirectory);

		//Export assemblies
		foreach (AssemblyDefinition assembly in assemblyManager.GetAssemblies().Where(a => a.HasName(skipped)))
		{
			//Write assembly
			string assemblyPath = fileSystem.Path.Join(assemblyDirectory, assembly.Name + ".dll");
			assemblyManager.TrySaveAssembly(assembly, assemblyPath, fileSystem, skipped);
		}

		//Decompile scripts
		string scriptDirectory = fileSystem.Path.Join(projectDirectory, "Scripts");
		List<string> assemblyNames = [];
		foreach (AssemblyDefinition assembly in assemblyManager.GetAssemblies().Where(a => a.Name is not null))
		{
			string assemblyName = assembly.Name!;
			Logger.Info(LogCategory.Export, $"Decompiling assembly {assemblyName}...");
			string outputDirectory = fileSystem.Path.Join(scriptDirectory, assemblyName);
			fileSystem.Directory.Create(outputDirectory);

			DecompilerSettings settings = new();

			settings.SetLanguageVersion(LanguageVersion);

			settings.AlwaysShowEnumMemberValues = true;
			settings.ShowXmlDocumentation = true;

			settings.UseNestedDirectoriesForNamespaces = true;

			if (CoreLibrary.IsCoreLibraryName(assemblyName))
			{
				// Disable tuple types (the "(int, string)" syntax) for mscorlib to avoid compilation issues.
				// System.Private.CoreLib doesn't seem to use tuple types, and trying to use them in mscorlib causes errors.
				settings.TupleTypes = false;
			}

			try
			{
				ILSpyWholeProjectDecompiler decompiler = new(settings, assemblyResolver, ProjectFileWriter.Instance, fileSystem);
				decompiler.DecompileProject(assemblyResolver.Resolve(assembly), outputDirectory);
				RecordedDecompilerErrors.Report(decompiler, assembly, Decompiling, skipped);
			}
			catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
			{
				skipped.Add(assembly, Decompiling, exception);
			}

			assemblyNames.Add(assemblyName);
		}

		// Write solution file
		if (assemblyNames.Count > 0)
		{
			assemblyNames.Sort(StringComparer.Ordinal);

			string solutionPath = fileSystem.Path.Join(scriptDirectory, "Scripts.slnx");
			using Stream stream = fileSystem.File.Create(solutionPath);
			using StreamWriter streamWriter = new(stream)
			{
				NewLine = "\n",
				AutoFlush = true
			};
			using XmlTextWriter xmlWriter = new(streamWriter)
			{
				Formatting = Formatting.Indented
			};

			xmlWriter.WriteStartElement("Solution");

			foreach (string assemblyName in assemblyNames)
			{
				xmlWriter.WriteStartElement("Project");
				xmlWriter.WriteAttributeString("Path", fileSystem.Path.Join(assemblyName, assemblyName + ".csproj"));
				xmlWriter.WriteEndElement();
			}

			xmlWriter.WriteEndElement();
		}

		return true;
	}
}
