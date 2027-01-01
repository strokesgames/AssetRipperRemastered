using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.GUI.Web.Pages.Assets;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The pages of single assets while an export writes the same asset. The export puts other values into it for that time, and holds its lock.
/// </summary>
internal class AssetPageThreadTests
{
	[Test]
	[Arguments("image of a texture")]
	[Arguments("image of a sprite")]
	[Arguments("data of a texture")]
	[Arguments("data of a sprite")]
	[Arguments("model of a mesh")]
	public async Task APageWaitsForTheExportOfItsAsset(string page)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		ITexture2D texture = CreateTexture(collection);
		ISprite sprite = collection.CreateSprite();
		sprite.RD.Texture.SetAsset(collection, texture);
		IUnityObjectBase asset = page.EndsWith("mesh", StringComparison.Ordinal) ? collection.CreateMesh() : page.EndsWith("sprite", StringComparison.Ordinal) ? sprite : texture;
		Exception? exception = null;
		Thread thread = new(() =>
		{
			try
			{
				Ask(page, asset);
			}
			catch (Exception ex)
			{
				exception = ex;
			}
		});
		thread.IsBackground = true;

		bool isOverTooEarly;
		lock (asset is ISprite ? texture : asset)
		{
			thread.Start();
			WaitUntilDoneOrBlocked(thread);
			isOverTooEarly = !thread.IsAlive;
		}
		thread.Join();

		using (Assert.Multiple())
		{
			await Assert.That(isOverTooEarly).IsFalse();
			await Assert.That(exception).IsNull();
		}
	}

	private static void Ask(string page, IUnityObjectBase asset)
	{
		if (page.StartsWith("image", StringComparison.Ordinal))
		{
			AssetAPI.GetImageBitmap(asset, default);
		}
		else if (page.StartsWith("data", StringComparison.Ordinal))
		{
			AssetAPI.GetRawImageData(asset);
		}
		else
		{
			AssetAPI.BuildModel((IMesh)asset);
		}
	}

	private static ITexture2D CreateTexture(ProcessedAssetCollection collection)
	{
		ITexture2D texture = collection.CreateTexture2D();
		texture.Width_C28 = 1;
		texture.Height_C28 = 1;
		texture.Format_C28E = TextureFormat.RGBA32;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = 1;
		texture.Dimension_C28 = 2;
		texture.ImageData_C28 = [1, 2, 3, 255];
		return texture;
	}

	private static void WaitUntilDoneOrBlocked(Thread thread)
	{
		// Only a thread that waits for a lock stays in this state.
		int blocked = 0;
		while (blocked < 20 && !thread.Join(5))
		{
			blocked = thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? blocked + 1 : 0;
		}
	}
}
