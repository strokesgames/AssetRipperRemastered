using AssetRipper.Assets.Collections;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.StreamingInfo;

namespace AssetRipper.Export.Tests.Models.Viewing;

/// <summary>
/// A texture has bytes 100 to 149 of a file in which every byte is its own place.
/// </summary>
internal class StreamedRangeTests
{
	private const string ResourceName = "level0.resS";

	[Test]
	[Arguments(0L, 50, true)]
	[Arguments(10L, 4, true)]
	[Arguments(49L, 1, true)]
	[Arguments(50L, 1, false)]
	[Arguments(47L, 4, false)]
	[Arguments(-1L, 4, false)]
	[Arguments(long.MaxValue, 4, false)]
	public async Task OnlyTheDataOfTheAssetIsRead(long start, int length, bool expected)
	{
		ProcessedAssetCollection collection = CreateGame(out IStreamingInfo info);
		byte[] destination = new byte[length];

		bool found = info.TryReadRange(collection, start, destination);

		using (Assert.Multiple())
		{
			await Assert.That(found).IsEqualTo(expected);
			await Assert.That(destination[0]).IsEqualTo(expected ? (byte)(100 + start) : (byte)0);
			await Assert.That(destination[^1]).IsEqualTo(expected ? (byte)(100 + start + length - 1) : (byte)0);
		}
	}

	[Test]
	public async Task DataBehindTheEndOfTheFileIsNotThere()
	{
		ProcessedAssetCollection collection = CreateGame(out IStreamingInfo info);
		info.SetValues(ResourceName, 180, 50);
		byte[] destination = new byte[20];

		using (Assert.Multiple())
		{
			await Assert.That(info.TryReadRange(collection, 0, destination)).IsTrue();
			await Assert.That(info.TryReadRange(collection, 1, destination)).IsFalse();
			info.SetValues(ResourceName, ulong.MaxValue, 50);
			await Assert.That(info.TryReadRange(collection, 0, destination)).IsFalse();
		}
	}

	[Test]
	public async Task DataWithoutAFileIsNotThere()
	{
		ProcessedAssetCollection collection = CreateGame(out IStreamingInfo info);
		byte[] destination = new byte[4];

		info.SetValues("missing.resS", 0, 50);
		bool missing = info.TryReadRange(collection, 0, destination);
		info.ClearValues();
		bool empty = info.TryReadRange(collection, 0, destination);

		await Assert.That((missing, empty)).IsEqualTo((false, false));
	}

	private static ProcessedAssetCollection CreateGame(out IStreamingInfo info)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		collection.Bundle.AddResource(new ResourceFile(Enumerable.Range(0, 200).Select(i => (byte)i).ToArray(), ResourceName, ResourceName));
		ITexture2D texture = collection.CreateTexture2D();
		info = texture.StreamData_C28!;
		info.SetValues(ResourceName, 100, 50);
		return collection;
	}
}
