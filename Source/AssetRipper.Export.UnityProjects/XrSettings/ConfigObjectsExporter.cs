using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.SourceGenerated.Classes.ClassID_1045;
using AssetRipper.Yaml;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// Exports the editor build settings with the settings files that packages find through them.
/// </summary>
/// <remarks>
/// <c>EditorBuildSettings.TryGetConfigObject</c> reads this list. A built game does not have it.
/// </remarks>
internal sealed class ConfigObjectsExporter : IAssetExporter
{
	private const string FieldName = "m_configObjects";

	private readonly SortedDictionary<string, Func<IExportContainer, MetaPtr>> configObjects = new(StringComparer.Ordinal);

	public int Count => configObjects.Count;

	/// <param name="key">The name that the package uses.</param>
	/// <param name="createPointer">Creates the reference to the settings.</param>
	public void Add(string key, Func<IExportContainer, MetaPtr> createPointer)
	{
		configObjects.Add(key, createPointer);
	}

	public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
	{
		exportCollection = asset is IEditorBuildSettings editorBuildSettings
			? new EditorBuildSettingsExportCollection(this, editorBuildSettings)
			: null;
		return exportCollection is not null;
	}

	public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem)
	{
		YamlDocument document = new ProjectYamlWalker(container).ExportYamlDocument(asset);
		AddConfigObjects(document, container);
		YamlDocumentFile.Write(path, fileSystem, [document]);
		return true;
	}

	private void AddConfigObjects(YamlDocument document, IExportContainer container)
	{
		if (document.Root is not YamlMappingNode { Children: [{ Value: YamlMappingNode settings }] })
		{
			return;
		}
		int index = settings.Children.FindIndex(child => child.Key.ToString() == FieldName);
		if (index < 0 || settings.Children[index].Value is not YamlMappingNode node)
		{
			// Unity has the list since 2018.
			return;
		}
		foreach ((string key, Func<IExportContainer, MetaPtr> createPointer) in configObjects)
		{
			node.Add(key, createPointer(container).ExportYaml(container.ExportVersion));
		}
	}

	public AssetType ToExportType(IUnityObjectBase asset)
	{
		return AssetType.Serialized;
	}

	public bool ToUnknownExportType(Type type, out AssetType assetType)
	{
		assetType = AssetType.Serialized;
		return true;
	}
}
