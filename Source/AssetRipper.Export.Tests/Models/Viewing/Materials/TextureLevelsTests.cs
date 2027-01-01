using AssetRipper.Export.Modules.Textures;
using AssetRipper.Export.Tests.SharedReading;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.StreamingInfo;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

internal class TextureLevelsTests
{
	/// <summary>
	/// The sizes are worked out by hand: 2048 x 1024 has 512 x 256 blocks, then 256 x 128 and so on.
	/// </summary>
	[Test]
	[Arguments(TextureFormat.DXT1, 1, 1048576)]
	[Arguments(TextureFormat.DXT1, 4, 1048576 + 262144 + 65536 + 16384)]
	[Arguments(TextureFormat.DXT1, 12, 1048576 + 262144 + 65536 + 16384 + 4096 + 1024 + 256 + 64 + 16 + 8 + 8 + 8)]
	[Arguments(TextureFormat.BC7, 1, 2097152)]
	[Arguments(TextureFormat.BC7, 4, 2097152 + 524288 + 131072 + 32768)]
	[Arguments(TextureFormat.BC7, 12, 2097152 + 524288 + 131072 + 32768 + 8192 + 2048 + 512 + 128 + 32 + 16 + 16 + 16)]
	[Arguments(TextureFormat.RGBA32, 1, 8388608)]
	[Arguments(TextureFormat.RGBA32, 4, 8388608 + 2097152 + 524288 + 131072)]
	[Arguments(TextureFormat.RGBA32, 12, 8388608 + 2097152 + 524288 + 131072 + 32768 + 8192 + 2048 + 512 + 128 + 32 + 8 + 4)]
	public async Task EveryLevelIsWhereItIsInTheWholeData(TextureFormat format, int count, int length)
	{
		byte[] data = TextureTestGame.CreateNoise(length);
		ITexture2D texture = new TextureTestGame().CreateStreamedTexture(format, 2048, 1024, count, data);

		await Assert.That(TextureLevels.TryCreate(texture, 0, out TextureLevels? levels, out _)).IsTrue();

		using (Assert.Multiple())
		{
			await Assert.That(levels!.Count).IsEqualTo(count);
			await Assert.That(levels.GetStart(count)).IsEqualTo(length);
			byte[] whole = texture.GetImageData();
			for (int i = 0; i < count; i++)
			{
				byte[] level = new byte[levels.GetLength(i)];
				bool found = levels.TryRead(i, 0, level);
				bool isEqual = whole.AsSpan((int)levels.GetStart(i), level.Length).SequenceEqual(level);
				await Assert.That((found, isEqual)).IsEqualTo((true, true)).Because($"of level {i}");
			}
		}
	}

	[Test]
	[Arguments(0)]
	[Arguments(1)]
	[Arguments(2)]
	public async Task OnlyTheWantedLayerOfAnArrayIsRead(int layer)
	{
		// 8 x 8 pixels are 32 bytes, 4 x 4 are 8.
		byte[] data = TextureTestGame.CreateNoise(3 * 40);
		ITexture2DArray texture = new TextureTestGame().CreateStreamedArray(GraphicsFormat.RGBA_DXT1_SRGB, 8, 8, 2, 3, data);
		byte[] level = new byte[8];

		bool created = TextureLevels.TryCreate(texture, layer, out TextureLevels? levels, out _);
		bool found = created && levels!.TryRead(1, 0, level);

		using (Assert.Multiple())
		{
			await Assert.That((created, found)).IsEqualTo((true, true));
			await Assert.That(level).IsEquivalentTo(data.Skip(layer * 40 + 32).Take(8), CollectionOrdering.Matching);
		}
	}

	[Test]
	[Arguments(-1)]
	[Arguments(3)]
	public async Task AnArrayHasNoOtherLayers(int layer)
	{
		ITexture2DArray texture = new TextureTestGame().CreateStreamedArray(GraphicsFormat.RGBA_DXT1_SRGB, 8, 8, 2, 3, new byte[3 * 40]);

		await Assert.That(TextureLevels.TryCreate(texture, layer, out _, out _)).IsFalse();
	}

	[Test]
	public async Task OldTextureArraysUseTheOldNumbers()
	{
		// 12 is DXT5 as a TextureFormat, and something without compression as a GraphicsFormat.
		ITexture2DArray texture = new TextureTestGame("2018.4.36f1").CreateStreamedArray((GraphicsFormat)TextureFormat.DXT5, 4, 4, 1, 2, new byte[32]);

		await Assert.That(TextureLevels.TryCreate(texture, 1, out TextureLevels? levels, out _)).IsTrue();
		await Assert.That(levels!.Format).IsEqualTo(TextureFormat.DXT5);
	}

	[Test]
	public async Task ALevelWithoutAllItsBytesDoesNotCount()
	{
		// 8 x 8 needs 32 bytes, 4 x 4 needs 8, and one byte is missing for 2 x 2.
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.DXT1, 8, 8, 4, new byte[47]);

		await Assert.That(TextureLevels.TryCreate(texture, 0, out TextureLevels? levels, out _)).IsTrue();

		using (Assert.Multiple())
		{
			await Assert.That(levels!.Count).IsEqualTo(2);
			await Assert.That(levels.TryRead(1, 0, new byte[15])).IsTrue();
			await Assert.That(levels.TryRead(1, 0, new byte[16])).IsFalse();
			await Assert.That(levels.TryRead(0, -1, new byte[1])).IsFalse();
		}
	}

	/// <summary>
	/// An export puts the data of the other file into the texture, writes it, and takes it out again. Meanwhile it holds the lock.
	/// </summary>
	[Test]
	public async Task AnExportOfTheTextureDoesNotDisturb()
	{
		byte[] data = TextureTestGame.CreateNoise(32);
		ITexture2D texture = new TextureTestGame().CreateStreamedTexture(TextureFormat.DXT1, 8, 8, 1, data);
		await Assert.That(TextureLevels.TryCreate(texture, 0, out TextureLevels? levels, out _)).IsTrue();
		IStreamingInfo info = texture.StreamData_C28!;
		info.GetValues(out Utf8String path, out ulong offset, out uint size);

		byte[] whileItMoves = new byte[32];
		Task<bool> reader;
		lock (texture)
		{
			info.ClearValues();
			reader = Task.Run(() => levels!.TryRead(0, 0, whileItMoves));
			reader.Wait(TimeSpan.FromMilliseconds(300));
			texture.ImageData_C28 = data;
		}
		bool found = await reader;
		texture.ImageData_C28 = [];
		info.SetValues(path, offset, size);
		byte[] afterwards = new byte[32];

		using (Assert.Multiple())
		{
			await Assert.That((found, levels!.TryRead(0, 0, afterwards))).IsEqualTo((true, true));
			await Assert.That(whileItMoves).IsEquivalentTo(data, CollectionOrdering.Matching);
			await Assert.That(afterwards).IsEquivalentTo(data, CollectionOrdering.Matching);
		}
	}

	/// <summary>
	/// In that moment, the data is not where the texture says, so nobody may even look how much there is.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task EverythingElseWaitsForTheExportToo(bool isPreparation)
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.DXT1Crunched, 8, 8, 1, TextureTestGame.CreateNoise(64));
		await Assert.That(TextureLevels.TryCreate(texture, 0, out TextureLevels? levels, out _)).IsTrue();

		SecondThread thread;
		bool isOverTooEarly;
		lock (texture)
		{
			thread = SecondThread.Interrupt(() => _ = isPreparation ? levels!.TryPrepare(out _) : TextureLevels.TryCreate(texture, 0, out _, out _));
			isOverTooEarly = thread.IsOver;
		}
		Exception? exception = thread.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(isOverTooEarly).IsFalse();
			await Assert.That(exception).IsNull();
		}
	}

	[Test]
	public async Task AHeaderCanPromiseMoreThanThereIs()
	{
		ITexture2D texture = new TextureTestGame().CreateTexture(TextureFormat.RGBA32, 16384, 16384, 15, new byte[64]);

		bool created = TextureLevels.TryCreate(texture, 0, out _, out string? problem);

		using (Assert.Multiple())
		{
			await Assert.That(created).IsFalse();
			await Assert.That(problem).IsEqualTo("A RGBA32 picture with 16384 x 16384 pixels needs 1073741824 bytes, but there are 64.");
		}
	}

	[Test]
	[Arguments(TextureFormat.DXT1, 254, 230, 8 * 64 * 58)]
	[Arguments(TextureFormat.ASTC_RGBA_6x6, 254, 230, 16 * 43 * 39)]
	[Arguments(TextureFormat.PVRTC_RGB4, 4, 4, 32)]
	[Arguments(TextureFormat.PVRTC_RGB2, 256, 128, 32 * 32 * 8)]
	[Arguments(TextureFormat.RGB24, 5, 3, 45)]
	[Arguments(TextureFormat.EAC_R, 1, 1, 8)]
	public async Task HalfFilledBlocksAreWholeBlocks(TextureFormat format, int width, int height, int expected)
	{
		bool found = TextureBlock.TryGet(format, out TextureBlock block);

		await Assert.That((found, block.GetLength(width, height))).IsEqualTo((true, expected));
	}

	[Test]
	public async Task EveryFormatThatCanBeDecodedHasABlock()
	{
		TextureFormat[] unknown = Enum.GetValues<TextureFormat>().Distinct().Where(format => !TextureBlock.TryGet(format, out _)).ToArray();

		await Assert.That(unknown).IsEquivalentTo((TextureFormat[])
		[
			TextureFormat.ATF_RGB_DXT1,
			TextureFormat.ATF_RGBA_JPG,
			TextureFormat.ATF_RGB_JPG,
			TextureFormat.DXT1Crunched,
			TextureFormat.DXT5Crunched,
			TextureFormat.ETC_RGB4Crunched,
			TextureFormat.ETC2_RGBA8Crunched,
		]);
	}
}
