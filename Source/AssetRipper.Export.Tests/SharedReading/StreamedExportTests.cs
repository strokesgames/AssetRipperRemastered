using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Tests.ShaderRecovery;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.StreamingInfo;

namespace AssetRipper.Export.Tests.SharedReading;

/// <summary>
/// The export of a mesh or texture puts the data of another file into the asset while it writes it.
/// </summary>
internal class StreamedExportTests
{
	private const string ResourceName = "level0.resS";
	private const int Offset = 100;
	private const int Size = 50;

	/// <remarks>
	/// Without the lock, the asset has no other file at this moment, so there is nothing to read.
	/// </remarks>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task DataIsCompleteWhileTheAssetIsExported(bool isMesh)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		collection.Bundle.AddResource(new ResourceFile(Enumerable.Range(0, 200).Select(i => (byte)i).ToArray(), ResourceName, ResourceName));
		IUnityObjectBase asset = isMesh ? collection.CreateMesh() : collection.CreateTexture2D();
		IStreamingInfo info = isMesh ? ((IMesh)asset).StreamData! : ((ITexture2D)asset).StreamData_C28!;
		info.SetValues(ResourceName, Offset, Size);

		byte[] data = new byte[4];
		bool isFound = false;
		SecondThread? thread = null;
		InterruptedExporter exporter = new(() => thread = SecondThread.Interrupt(() =>
		{
			lock (asset)
			{
				isFound = info.TryReadRange(collection, 10, data);
			}
		}));

		bool isExported = new YamlStreamedAssetExportCollection(exporter, asset).Export(new TestExportContainer(collection, collection.Version), "/output", new VirtualFileSystem());
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(isExported).IsTrue();
			await Assert.That(exporter.ExportedLength).IsEqualTo(Size).Because("the data has to be in the file of the asset");
			await Assert.That(exception).IsNull();
			await Assert.That(isFound).IsTrue();
			await Assert.That(data.SequenceEqual(new byte[] { 110, 111, 112, 113 })).IsTrue();
		}
	}

	/// <summary>
	/// Stops in the middle of an export.
	/// </summary>
	private sealed class InterruptedExporter(Action interruption) : IAssetExporter
	{
		public int ExportedLength { get; private set; }

		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			throw new NotSupportedException();
		}

		public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem)
		{
			ExportedLength = asset is IMesh mesh ? mesh.VertexData.Data.Length : ((ITexture2D)asset).ImageData_C28.Length;
			interruption.Invoke();
			return true;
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
}
