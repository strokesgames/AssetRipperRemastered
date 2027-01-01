using AssetRipper.Assets;
using AssetRipper.Yaml;
using System.Text;

namespace AssetRipper.Export.UnityProjects.Project;

public abstract class YamlExporterBase : IAssetExporter
{
	public abstract bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection);

	public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem)
	{
		// The document is built before the file is created, so an asset that cannot be exported does not touch the file.
		YamlWriter writer = new();
		ProjectYamlWalker walker = new(container);
		YamlDocument doc = walker.ExportYamlDocument(asset);
		writer.AddDocument(doc);
		Stream fileStream = fileSystem.File.Create(path);
		using IncompleteFile file = new(path, fileSystem);
		using (InvariantStreamWriter streamWriter = new InvariantStreamWriter(fileStream, UTF8))
		{
			writer.Write(streamWriter);
		}
		file.Complete();
		return true;
	}

	public void Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem, Action<IExportContainer, IUnityObjectBase, string, FileSystem>? callback)
	{
		Export(container, asset, path, fileSystem);
		callback?.Invoke(container, asset, path, fileSystem);
	}

	public bool Export(IExportContainer container, IEnumerable<IUnityObjectBase> assets, string path, FileSystem fileSystem)
	{
		DocumentFactory documents = new(container, true);
		if (fileSystem.File.Exists(path))
		{
			// Another scene with the same path wrote this file. It is kept when one of these assets cannot be exported.
			DocumentFactory check = new(container, false);
			foreach (IUnityObjectBase asset in assets)
			{
				check.TryCreate(asset);
			}
		}
		Stream fileStream = fileSystem.File.Create(path);
		using IncompleteFile file = new(path, fileSystem);
		using (InvariantStreamWriter streamWriter = new InvariantStreamWriter(fileStream, UTF8))
		{
			YamlWriter writer = new();
			writer.WriteHead(streamWriter);
			foreach (IUnityObjectBase asset in assets)
			{
				if (documents.TryCreate(asset) is { } doc)
				{
					writer.WriteDocument(doc);
				}
			}
			writer.WriteTail(streamWriter);
		}
		file.Complete();
		return true;
	}

	public void Export(IExportContainer container, IEnumerable<IUnityObjectBase> assets, string path, FileSystem fileSystem, Action<IExportContainer, IUnityObjectBase, string, FileSystem>? callback)
	{
		throw new NotSupportedException("Yaml supports only single file export");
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

	private static readonly Encoding UTF8 = new UTF8Encoding(false);
}
