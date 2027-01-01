using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;

namespace AssetRipper.Export.Tests.XrSettings;

/// <summary>
/// A made up game with the settings that a build with XR Plug-in Management contains.
/// </summary>
internal sealed class VrGame
{
	public const string ManagementNamespace = "UnityEngine.XR.Management";
	public const string OpenXrNamespace = "UnityEngine.XR.OpenXR";
	private const string GameAssembly = "Assembly-CSharp";
	private readonly MonoManager manager = new((_) => { });
	private readonly Dictionary<string, ModuleDefinition> modules = new(StringComparer.Ordinal);
	private readonly Dictionary<string, IMonoScript> scripts = new(StringComparer.Ordinal);
	private readonly ModuleDefinition unityEngine;
	private readonly UnityVersion version;

	public VrGame(BuildTarget platform, string unityVersion = "2022.3.62f3")
	{
		version = UnityVersion.Parse(unityVersion);
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		unityEngine = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!;
		Bundle = new GameBundle();
		Assets = Bundle.AddNewProcessedCollection("globalgamemanagers.assets", version);
		Assets.SetLayout(version, platform, TransferInstructionFlags.NoTransferInstructionFlags);
		Assets.CreateBuildSettings().Scenes.Add("Assets/First.unity");
	}

	public GameBundle Bundle { get; }

	public ProcessedAssetCollection Assets { get; }

	/// <summary>
	/// Adds the settings of XR Plug-in Management with one loader.
	/// </summary>
	public (IMonoBehaviour Settings, IMonoBehaviour Manager, IMonoBehaviour Loader) AddGeneralSettings(string name)
	{
		IMonoBehaviour loader = Add("Unity.XR.Oculus", "Unity.XR.Oculus", "OculusLoader", $"{name} Loader");
		IMonoBehaviour loaderManager = Add("Unity.XR.Management", ManagementNamespace, "XRManagerSettings", $"{name} Providers", ("m_Loaders", new IMonoBehaviour[] { loader }));
		IMonoBehaviour settings = Add("Unity.XR.Management", ManagementNamespace, "XRGeneralSettings", $"{name} Settings", ("m_LoaderManagerInstance", loaderManager));
		return (settings, loaderManager, loader);
	}

	/// <summary>
	/// Adds an asset of a script with references to other assets.
	/// </summary>
	/// <param name="fields">The fields with one reference or with an array of references.</param>
	public IMonoBehaviour Add(string assembly, string @namespace, string className, string name, params (string Name, object Value)[] fields)
	{
		IMonoBehaviour result = Assets.CreateMonoBehaviour();
		result.ScriptP = GetScript(assembly, @namespace, className);
		result.Name = name;
		SerializableStructure structure = new ReferencesType(className, fields.Select(f => (f.Name, f.Value is IMonoBehaviour[]))).CreateSerializableStructure();
		foreach ((string field, object value) in fields)
		{
			if (value is IMonoBehaviour[] array)
			{
				structure[field].AsAssetArray = array.Select(asset => (IUnityAssetBase)CreatePointer(asset)).ToArray();
			}
			else
			{
				structure[field].AsAsset = CreatePointer((IMonoBehaviour)value);
			}
		}
		result.Structure = structure;
		return result;
	}

	/// <summary>
	/// Adds an asset of one of the game's own scripts.
	/// </summary>
	public IMonoBehaviour AddGameAsset(string name, params (string Name, object Value)[] fields)
	{
		return Add(GameAssembly, "", "Probe", name, fields);
	}

	/// <summary>
	/// Adds player settings with the list of assets that a player loads before the first scene.
	/// </summary>
	public void SetPreloadedAssets(params IMonoBehaviour[] assets)
	{
		TypeTree tree = new();
		tree.Nodes.Add(new("PlayerSettings", "Base", 0, false));
		tree.Nodes.Add(new("vector", "preloadedAssets", 1, false));
		tree.Nodes.Add(new("Array", "Array", 2, false));
		tree.Nodes.Add(new("int", "size", 3, false));
		tree.Nodes.Add(new("PPtr<Object>", "data", 3, false));
		tree.Nodes.Add(new("int", "m_FileID", 4, false));
		tree.Nodes.Add(new("SInt64", "m_PathID", 4, false));
		if (!TypeTreeNodeStruct.TryMakeFromTypeTree(tree, out TypeTreeNodeStruct root))
		{
			throw new InvalidOperationException("The type tree of PlayerSettings is not valid.");
		}
		TypeTreeObject playerSettings = Assets.CreateAsset(129, (assetInfo) => TypeTreeObject.Create(assetInfo, root, ITypeResolver.Null));
		playerSettings.ReleaseFields["preloadedAssets"].AsAssetArray = assets.Select(CreatePointer).ToArray();
	}

	/// <summary>
	/// Exports the game into memory.
	/// </summary>
	public ExportedVrGame Export(bool restorePackages)
	{
		foreach (ModuleDefinition module in modules.Values)
		{
			MemoryStream stream = new();
			module.Write(stream);
			stream.Position = 0;
			manager.Read(stream, module.Name!);
		}
		FullConfiguration settings = new();
		settings.ExportSettings.RestorePackageScriptReferences = restorePackages;
		GameData gameData = new(Bundle, version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(gameData);
		VirtualFileSystem fileSystem = new();
		handler.Export(gameData, "/output", fileSystem);
		return new ExportedVrGame(fileSystem);
	}

	private IUnityAssetBase CreatePointer(IMonoBehaviour target)
	{
		IPPtr_Object pointer = (IPPtr_Object)SerializablePointerType.Shared.CreateInstance(0, version);
		pointer.SetAsset(Assets, target);
		return pointer;
	}

	private IMonoScript GetScript(string assembly, string @namespace, string className)
	{
		if (scripts.TryGetValue(className, out IMonoScript? script))
		{
			return script;
		}
		if (!modules.TryGetValue(assembly, out ModuleDefinition? module))
		{
			module = new ModuleDefinition(assembly + ".dll", unityEngine.AssemblyReferences.First(a => a.Name == "System.Runtime"));
			new AssemblyDefinition(assembly, new Version(0, 0, 0, 0)).Modules.Add(module);
			modules.Add(assembly, module);
		}
		// The engine assembly of the tests has no ScriptableObject. The export does not look at the base class of these scripts.
		TypeDefinition baseType = unityEngine.TopLevelTypes.Single(t => t.Name == "MonoBehaviour");
		module.TopLevelTypes.Add(new TypeDefinition(@namespace, className, TypeAttributes.Public | TypeAttributes.Class, module.DefaultImporter.ImportType(baseType)));

		script = Assets.CreateMonoScript();
		script.ClassName_R = className;
		script.Namespace = @namespace;
		script.AssemblyName = assembly;
		scripts.Add(className, script);
		return script;
	}

	/// <summary>
	/// A script that has only references.
	/// </summary>
	private sealed class ReferencesType : SerializableType
	{
		public ReferencesType(string name, IEnumerable<(string Name, bool IsArray)> fields) : base("Example", PrimitiveType.Complex, name)
		{
			Fields = fields.Select(f => new Field(SerializablePointerType.Shared, f.IsArray ? 1 : 0, f.Name, true)).ToArray();
			MaxDepth = 1;
		}
	}
}
