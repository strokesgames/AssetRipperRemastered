using AssetRipper.Export.UnityProjects.Textures;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// The reason the log gives for a texture without readable image data.
/// </summary>
internal class MissingImageDataTests
{
	private const string ResourceName = "sharedassets0.assets.resS";

	[Test]
	public async Task TextureWithImageDataHasNoReason()
	{
		FontTestGame game = new(UnityVersion.Parse("2022.3.62f3"));

		await Assert.That(MissingImageData.TryGetReason(game.AddTexture("Texture", 4, 4), out string? reason)).IsFalse();
		await Assert.That(reason).IsNull();
	}

	/// <summary>
	/// Unity 5.2 and older have no field for streamed image data.
	/// </summary>
	[Test]
	[Arguments("5.0.0f4")]
	[Arguments("2022.3.62f3")]
	public async Task TextureThatIsNotStreamedHasNoMissingFile(string version)
	{
		FontTestGame game = new(UnityVersion.Parse(version));
		ITexture2D texture = game.AddTexture("Texture", 4, 4);
		texture.ImageData_C28 = [];

		await Assert.That(MissingImageData.TryGetReason(texture, out string? reason)).IsTrue();
		await Assert.That(reason).IsEqualTo("the game stores no image data for it (4x4, Alpha8)");
	}

	[Test]
	public async Task StreamedTextureNamesTheMissingFile()
	{
		ITexture2D texture = AddStreamedTexture(new(UnityVersion.Parse("2022.3.62f3")));

		await Assert.That(MissingImageData.TryGetReason(texture, out string? reason)).IsTrue();
		await Assert.That(reason).IsEqualTo($"resources file '{ResourceName}' hasn't been found");
	}

	[Test]
	[Arguments(23, true)]
	[Arguments(24, false)]
	public async Task StreamedTextureDoesNotCallAShortFileMissing(int length, bool missing)
	{
		FontTestGame game = new(UnityVersion.Parse("2022.3.62f3"));
		ITexture2D texture = AddStreamedTexture(game);
		game.Bundle.AddResource(new ResourceFile(new byte[length], ResourceName, ResourceName));

		await Assert.That(MissingImageData.TryGetReason(texture, out string? reason)).IsEqualTo(missing);
		await Assert.That(reason).IsEqualTo(missing ? $"resources file '{ResourceName}' has 23 bytes, but its image data is 16 bytes at offset 8" : null);
	}

	private static ITexture2D AddStreamedTexture(FontTestGame game)
	{
		ITexture2D texture = game.AddTexture("Texture", 4, 4);
		texture.ImageData_C28 = [];
		texture.StreamData_C28!.SetValues(ResourceName, 8, 16);
		return texture;
	}
}
