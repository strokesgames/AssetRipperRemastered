using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1034;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.Yaml;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// Exports the settings of a VR package as one file, the way the package itself saves them.
/// </summary>
/// <remarks>
/// As files of their own, the settings do not survive the first time a project is opened: XR Plug-in Management takes them for an older
/// format, moves them into a new file and drops the reference to the loader manager, because that is the main object of another file.
/// A build of the project then has no loader and no VR, although Unity reports that it succeeded.
/// </remarks>
internal sealed class PerBuildTargetExportCollection : AssetExportCollection<IMonoBehaviour>
{
	private readonly PerBuildTargetSettings settings;
	private readonly Dictionary<IUnityObjectBase, long> exportIDs = [];

	public PerBuildTargetExportCollection(IAssetExporter exporter, PerBuildTargetSettings settings) : base(exporter, settings.Value)
	{
		this.settings = settings;
		foreach (IMonoBehaviour asset in settings.Parts.Prepend(settings.Value))
		{
			exportIDs.Add(asset, ExportIdHandler.GetPseudoRandomExportId(asset, exportIDs.Count));
		}
	}

	private static long MainExportID { get; } = ExportIdHandler.GetMainExportID((int)ClassIDType.MonoBehaviour);

	/// <summary>
	/// The reference to the main object of the file, which is not an asset of the game.
	/// </summary>
	public MetaPtr MainPointer => new(MainExportID, GUID, AssetType.Serialized);

	public override string Name => settings.Format.Name;

	public override IEnumerable<IUnityObjectBase> Assets => exportIDs.Keys;

	public override bool Contains(IUnityObjectBase asset)
	{
		return exportIDs.ContainsKey(asset);
	}

	public override long GetExportID(IExportContainer container, IUnityObjectBase asset)
	{
		return exportIDs[asset];
	}

	public override bool Export(IExportContainer container, string projectDirectory, FileSystem fileSystem)
	{
		string folder = fileSystem.Path.Join(projectDirectory, settings.Format.Folder);
		fileSystem.Directory.Create(folder);
		string fileName = GetUniqueFileName(folder, $"{settings.Format.Name}.{AssetExtension}", fileSystem);
		string filePath = fileSystem.Path.Join(folder, fileName);

		// OpenXR looks for the file with the name of the main object.
		List<YamlDocument> documents = [CreateMainDocument(container, fileName[..^(AssetExtension.Length + 1)])];
		ProjectYamlWalker walker = new(container);
		foreach (IUnityObjectBase asset in exportIDs.Keys)
		{
			documents.Add(walker.ExportYamlDocument(asset));
		}

		using IncompleteFile assetFile = new(filePath, fileSystem);
		YamlDocumentFile.Write(filePath, fileSystem, documents);
		ExportMeta(container, new Meta(GUID, CreateImporter(container)), filePath, fileSystem);
		assetFile.Complete();
		return true;
	}

	protected override IUnityObjectBase CreateImporter(IExportContainer container)
	{
		INativeFormatImporter importer = (INativeFormatImporter)base.CreateImporter(container);
		importer.MainObjectFileID = MainExportID;
		return importer;
	}

	private YamlDocument CreateMainDocument(IExportContainer container, string name)
	{
		YamlDocument document = new();
		YamlMappingNode root = document.CreateMappingRoot();
		root.Tag = ((int)ClassIDType.MonoBehaviour).ToString();
		root.Anchor = MainExportID.ToString();

		YamlNode none = MetaPtr.NullPtr.ExportYaml(container.ExportVersion);
		YamlSequenceNode values = new(SequenceStyle.Block);
		values.Add(new MetaPtr(exportIDs[settings.Value]).ExportYaml(container.ExportVersion));

		YamlMappingNode node = new();
		node.Add("m_ObjectHideFlags", 0);
		node.Add("m_CorrespondingSourceObject", none);
		node.Add("m_PrefabInstance", none);
		node.Add("m_PrefabAsset", none);
		node.Add("m_GameObject", none);
		node.Add("m_Enabled", 1);
		node.Add("m_EditorHideFlags", 0);
		node.Add("m_Script", new MetaPtr(ExportIdHandler.GetMainExportID((int)ClassIDType.MonoScript), settings.Format.ScriptGuid, AssetType.Meta).ExportYaml(container.ExportVersion));
		node.Add("m_Name", name);
		node.Add("m_EditorClassIdentifier", "");
		node.Add("Keys", YamlScalarNode.CreateHex<int>([(int)settings.Platform]));
		node.Add("Values", values);
		root.Add(nameof(ClassIDType.MonoBehaviour), node);
		return document;
	}
}
