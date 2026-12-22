using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_83;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.StreamedResource;

namespace AssetRipper.Export.UnityProjects.Audio;

public sealed class YamlAudioExportCollection : AssetExportCollection<IAudioClip>
{
	/// <summary>
	/// The file with the audio data. It is deleted together with an asset file that could not be exported.
	/// </summary>
	private IncompleteFile? resourceFile;

	public YamlAudioExportCollection(IAssetExporter assetExporter, IAudioClip asset) : base(assetExporter, asset)
	{
	}

	public override bool Export(IExportContainer container, string projectDirectory, FileSystem fileSystem)
	{
		try
		{
			bool result = base.Export(container, projectDirectory, fileSystem);
			if (result)
			{
				resourceFile?.Complete();
			}
			return result;
		}
		finally
		{
			resourceFile?.Dispose();
			resourceFile = null;
		}
	}

	protected override bool ExportInner(IExportContainer container, string filePath, string dirPath, FileSystem fileSystem)
	{
		IStreamedResource? resource = Asset.Resource;
		if (resource is not null)
		{
			Utf8String originalSource = resource.Source;
			ulong originalOffset = resource.Offset;
			ulong originalSize = resource.Size;
			if (resource.TryGetContent(Asset.Collection, out byte[]? data))
			{
				string resPath = filePath + ".resS";
				resourceFile = new(resPath, fileSystem);
				fileSystem.File.WriteAllBytes(resPath, data);
				resource.Source = fileSystem.Path.GetRelativePath(dirPath, resPath);
			}
			else
			{
				resource.Source = Utf8String.Empty;
				resource.Offset = 0;
				resource.Size = 0;
			}
			bool result = base.ExportInner(container, filePath, dirPath, fileSystem);
			resource.Source = originalSource;
			resource.Offset = originalOffset;
			resource.Size = originalSize;
			return result;
		}
		else
		{
			return base.ExportInner(container, filePath, dirPath, fileSystem);
		}
	}

	protected override string GetExportExtension(IUnityObjectBase asset) => "audioclip";
}
