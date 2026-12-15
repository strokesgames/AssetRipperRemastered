using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Export.UnityProjects.Scripts;

public class ScriptExporter : IAssetExporter
{
	public ScriptExporter(IAssemblyManager assemblyManager, FullConfiguration configuration) : this(assemblyManager, configuration, null)
	{
	}

	/// <param name="packagePlan">The packages restored by "Restore Package Script References", or null.</param>
	/// <param name="shelledAssemblies">The assemblies "Just Make It Compile" turned into shells, or null.</param>
	/// <param name="compiledAssemblies">The assemblies "Just Make It Compile" exports as compiled DLLs in Decompiled mode, or null.</param>
	public ScriptExporter(IAssemblyManager assemblyManager, FullConfiguration configuration, PackageRestorationPlan? packagePlan, IReadOnlySet<string>? shelledAssemblies = null, IReadOnlySet<string>? compiledAssemblies = null)
	{
		PackagePlan = packagePlan ?? PackageRestorationPlan.Empty;
		CompiledAssemblies = compiledAssemblies ?? new HashSet<string>();
		AssemblyManager = assemblyManager;
		Decompiler = new ScriptDecompiler(AssemblyManager)
		{
			LanguageVersion = configuration.ExportSettings.ScriptLanguageVersion.ToCSharpLanguageVersion(configuration.Version),
			ScriptContentLevel = configuration.ImportSettings.ScriptContentLevel,
			FullyQualifiedTypeNames = configuration.ExportSettings.ScriptTypesFullyQualified,
			ShelledAssemblies = shelledAssemblies ?? new HashSet<string>(),
		};
		Decompiler.IsDecompiledAssembly = name => GetExportType(name) is AssemblyExportType.Decompile;
		ExportMode = configuration.ExportSettings.ScriptExportMode;
		ReferenceAssemblyDictionary = ReferenceAssemblies.GetReferenceAssemblies(AssemblyManager, configuration.Version);
		if (packagePlan is not null && AssemblyManager.IsSet && ReferenceAssemblyDictionary.TryGetValue("UnityEngine", out UnityGuid engineGuid))
		{
			// With the script recovery features, engine modules missing from the reference table and IL2CPP's generated
			// assembly are treated as the engine assemblies they are, instead of being exported as game code.
			foreach (AsmResolver.DotNet.AssemblyDefinition assembly in AssemblyManager.GetAssemblies())
			{
				if (assembly.Name?.ToString() is { } name && ScriptRecovery.ScriptAssemblyClassifier.IsEngineInternal(name))
				{
					ReferenceAssemblyDictionary.TryAdd(name, engineGuid);
				}
			}
		}
	}

	public IAssemblyManager AssemblyManager { get; }
	public PackageRestorationPlan PackagePlan { get; }
	public IReadOnlySet<string> CompiledAssemblies { get; }
	public ScriptExportMode ExportMode { get; }
	internal ScriptDecompiler Decompiler { get; }
	internal Dictionary<string, UnityGuid> ReferenceAssemblyDictionary { get; }
	private bool HasDecompiled { get; set; } = false;
	private static long MonoScriptDecompiledFileID { get; } = ExportIdHandler.GetMainExportID((int)ClassIDType.MonoScript);

	public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
	{
		if (asset is IMonoScript script)
		{
			if (HasDecompiled)
			{
				exportCollection = new SingleRedirectExportCollection(asset, CreateExportPointer(script));
			}
			else
			{
				HasDecompiled = true;
				if (AssemblyManager.IsSet)
				{
					exportCollection = new ScriptExportCollection(this, script);
				}
				else
				{
					exportCollection = new EmptyScriptExportCollection(this, script);
				}
			}
			return true;
		}
		else
		{
			exportCollection = null;
			return false;
		}
	}

	public AssemblyExportType GetExportType(IMonoScript script)
	{
		return GetExportType(script.GetAssemblyNameFixed());
	}

	public MetaPtr CreateExportPointer(IMonoScript script)
	{
		return GetExportType(script) switch
		{
			AssemblyExportType.Decompile => new(MonoScriptDecompiledFileID, ScriptHashing.CalculateScriptGuid(script), AssetType.Meta),
			AssemblyExportType.Skip => new(ScriptHashing.CalculateScriptFileID(script), ReferenceAssemblyDictionary[script.GetAssemblyNameFixed()], AssetType.Meta),
			AssemblyExportType.Package => CreatePackagePointer(script),
			_ => new(ScriptHashing.CalculateScriptFileID(script), ScriptHashing.CalculateAssemblyGuid(script), AssetType.Meta),
		};
	}

	/// <summary>
	/// The package's own MonoScript: the GUID of its .cs.meta file and the main object of a script, 11500000.
	/// </summary>
	private MetaPtr CreatePackagePointer(IMonoScript script)
	{
		if (PackagePlan.TryGetScriptGuid(script, out UnityGuid guid))
		{
			return new(MonoScriptDecompiledFileID, guid, AssetType.Meta);
		}
		// The plan maps the scripts that components use. Nothing refers to the others, so their pointers are never written.
		Logger.Verbose(LogCategory.Export, $"No package script mapped for unused script {script.Namespace}.{script.ClassName_R} in {script.GetAssemblyNameFixed()}");
		return MetaPtr.CreateMissingReference((int)ClassIDType.MonoScript, AssetType.Meta);
	}

	public AssemblyExportType GetExportType(string assemblyName)
	{
		if (ReferenceAssemblyDictionary.ContainsKey(assemblyName))
		{
			return AssemblyExportType.Skip;
		}
		else if (PackagePlan.IsRestored(assemblyName))
		{
			return AssemblyExportType.Package;
		}
		else if (CompiledAssemblies.Contains(assemblyName))
		{
			return AssemblyExportType.Save;
		}
		else if (!AssemblyManager.IsSet)
		{
			return AssemblyExportType.Decompile;
		}
		else if (ExportMode is ScriptExportMode.Decompiled)
		{
			return AssemblyExportType.Decompile;
		}
		else if (ExportMode is ScriptExportMode.Hybrid)
		{
			return ReferenceAssemblies.IsPredefinedAssembly(assemblyName)
				? AssemblyExportType.Decompile
				: AssemblyExportType.Save;
		}
		else
		{
			return AssemblyExportType.Save;
		}
	}

	AssetType IAssetExporter.ToExportType(IUnityObjectBase asset) => AssetType.Meta;

	bool IAssetExporter.ToUnknownExportType(Type type, out AssetType assetType)
	{
		assetType = AssetType.Meta;
		return true;
	}
}
