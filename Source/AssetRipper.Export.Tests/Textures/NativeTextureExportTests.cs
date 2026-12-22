using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// Font atlases that a player build cleared are exported as native textures, so that the font asset can fill them again.
/// </summary>
internal class NativeTextureExportTests
{
	/// <summary>
	/// What Unity 2022.3 writes for the empty atlas of a dynamic font asset, with the fields it leaves out at their default value.
	/// </summary>
	private const string EmptyAtlasYaml = """
		%YAML 1.1
		%TAG !u! tag:unity3d.com,2011:
		--- !u!28 &2800000
		Texture2D:
		  serializedVersion: 2
		  m_ObjectHideFlags: 0
		  m_CorrespondingSourceObject: {fileID: 0}
		  m_PrefabInstance: {fileID: 0}
		  m_PrefabAsset: {fileID: 0}
		  m_Name: Font Atlas
		  m_ImageContentsHash:
		    serializedVersion: 2
		    Hash: 00000000000000000000000000000000
		  m_ForcedFallbackFormat: 4
		  m_DownscaleFallback: 0
		  m_IsAlphaChannelOptional: 0
		  m_Width: 0
		  m_Height: 0
		  m_CompleteImageSize: 0
		  m_MipsStripped: 0
		  m_TextureFormat: 1
		  m_MipCount: 1
		  m_IsReadable: 1
		  m_IsPreProcessed: 0
		  m_IgnoreMipmapLimit: 0
		  m_MipmapLimitGroupName:
		  m_StreamingMipmaps: 0
		  m_StreamingMipmapsPriority: 0
		  m_VTOnly: 0
		  m_AlphaIsTransparency: 0
		  m_ImageCount: 1
		  m_TextureDimension: 2
		  m_TextureSettings:
		    serializedVersion: 2
		    m_FilterMode: 1
		    m_Aniso: 1
		    m_MipBias: 0
		    m_WrapU: 0
		    m_WrapV: 0
		    m_WrapW: 0
		  m_LightmapFormat: 0
		  m_ColorSpace: 0
		  m_PlatformBlob:
		  image data: 0
		  _typelessdata:
		  m_StreamData:
		    serializedVersion: 2
		    offset: 0
		    size: 0
		    path:

		""";

	/// <summary>
	/// TextMesh Pro 3 resizes the atlas to 0x0 when it clears a font asset, the one in uGUI 2 resizes it to 1x1.
	/// </summary>
	[Test]
	[Arguments("2019.4.40f1", "TMP_FontAsset", FontTestGame.Dynamic, 0)]
	[Arguments("2020.3.48f1", "TMP_FontAsset", FontTestGame.Dynamic, 0)]
	[Arguments("2022.3.62f3", "TMP_FontAsset", FontTestGame.Dynamic, 0)]
	[Arguments("6000.0.79f1", "TMP_FontAsset", FontTestGame.Dynamic, 0)]
	[Arguments("6000.0.79f1", "TMP_FontAsset", FontTestGame.Dynamic, 1)]
	[Arguments("6000.0.79f1", "FontAsset", FontTestGame.DynamicOS, 1)]
	public async Task ClearedAtlasIsANativeTextureThatFontAssetAndMaterialReference(string version, string className, int populationMode, int size)
	{
		FontTestGame game = new(UnityVersion.Parse(version));
		ITexture2D atlas = game.AddTexture("Font Atlas", size, size);
		game.AddFontAsset("Font", className, populationMode, atlas);
		game.AddMaterial("Font Atlas Material", atlas);

		ExportedProject project = game.Export();

		await Assert.That(project.FindNames("Font Atlas")).IsEquivalentTo(["Font Atlas Material.mat", "Font Atlas.texture2D"]);
		string reference = $"{{fileID: 2800000, guid: {project.ReadGuid("Font Atlas.texture2D")}, type: 2}}";
		string yaml = project.ReadText("Font Atlas.texture2D");
		using (Assert.Multiple())
		{
			await Assert.That(project.ReadText("Font.asset")).Contains($"m_AtlasTextures:\n  - {reference}\n");
			await Assert.That(project.ReadText("Font Atlas Material.mat")).Contains($"m_Texture: {reference}\n");
			await Assert.That(project.ReadText("Font Atlas.texture2D.meta")).Contains("NativeFormatImporter:").And.Contains("mainObjectFileID: 2800000");
			await Assert.That(yaml).Contains($"  m_Width: {size}\n  m_Height: {size}\n  m_CompleteImageSize: {size}\n");
			await Assert.That(yaml).Contains("  m_TextureFormat: 1\n").Because("the font engine draws into an Alpha8 texture");
			await Assert.That(yaml).Contains("  m_IsReadable: 1\n").Because("a font asset does not add characters to an unreadable atlas");
			await Assert.That(yaml).Contains(size == 0 ? "  image data: 0\n  _typelessdata:\n" : "  image data: 1\n  _typelessdata: 80\n");
		}
	}

	[Test]
	public async Task EmptyAtlasIsWrittenLikeUnityWritesIt()
	{
		FontTestGame game = new(UnityVersion.Parse("2022.3.62f3"));
		ITexture2D atlas = game.AddTexture("Font Atlas", 0, 0);
		atlas.ForcedFallbackFormat_C28 = 4;
		atlas.TextureSettings_C28.FilterMode = 1;
		atlas.TextureSettings_C28.Aniso = 1;
		game.AddFontAsset("Font", "TMP_FontAsset", FontTestGame.Dynamic, atlas);

		await Assert.That(game.Export().ReadText("Font Atlas.texture2D")).IsEqualTo(EmptyAtlasYaml.ReplaceLineEndings("\n"));
	}

	[Test]
	public async Task EveryAtlasOfAFontAssetResolves()
	{
		FontTestGame game = new(UnityVersion.Parse("6000.0.79f1"));
		ITexture2D full = game.AddTexture("Atlas Full", 4, 4);
		ITexture2D second = game.AddTexture("Atlas Second", 1, 1);
		ITexture2D third = game.AddTexture("Atlas Third", 0, 0);
		game.AddFontAsset("Font", "TMP_FontAsset", FontTestGame.Dynamic, full, second, third);

		ExportedProject project = game.Export();

		await Assert.That(project.FindNames("Atlas")).IsEquivalentTo(["Atlas Full.tga", "Atlas Second.texture2D", "Atlas Third.texture2D"]);
		await Assert.That(project.ReadText("Font.asset")).Contains(
			$"  - {{fileID: 2800000, guid: {project.ReadGuid("Atlas Full.tga")}, type: 3}}\n"
			+ $"  - {{fileID: 2800000, guid: {project.ReadGuid("Atlas Second.texture2D")}, type: 2}}\n"
			+ $"  - {{fileID: 2800000, guid: {project.ReadGuid("Atlas Third.texture2D")}, type: 2}}\n");
	}

	[Test]
	public async Task OtherTexturesWithPixelsStayImages()
	{
		FontTestGame game = new(UnityVersion.Parse("6000.0.79f1"));
		game.AddTexture("Pixel", 1, 1);
		game.AddFontAsset("Static Font", "TMP_FontAsset", FontTestGame.Static, game.AddTexture("Static Atlas", 1, 1));
		game.AddFontAsset("Unreadable Font", "TMP_FontAsset", FontTestGame.Dynamic, game.AddTexture("Unreadable Atlas", 1, 1, false));
		game.AddFontAsset("Filled Font", "TMP_FontAsset", FontTestGame.Dynamic, game.AddTexture("Filled Atlas", 4, 4));
		game.AddFontAsset("Other", "SpriteLibrary", FontTestGame.Dynamic, game.AddTexture("Library Texture", 1, 1));

		ExportedProject project = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(project.FindNames("Pixel")).IsEquivalentTo(["Pixel.tga"]);
			await Assert.That(project.FindNames("Static Atlas")).IsEquivalentTo(["Static Atlas.tga"]);
			await Assert.That(project.FindNames("Unreadable Atlas")).IsEquivalentTo(["Unreadable Atlas.tga"]);
			await Assert.That(project.FindNames("Filled Atlas")).IsEquivalentTo(["Filled Atlas.tga"]);
			await Assert.That(project.FindNames("Library Texture")).IsEquivalentTo(["Library Texture.tga"]);
		}
	}

	[Test]
	public async Task EmptyTextureWithoutAFontAssetIsANativeTexture()
	{
		FontTestGame game = new(UnityVersion.Parse("2022.3.62f3"));
		game.AddMaterial("Material", game.AddTexture("Empty", 0, 0, false));

		ExportedProject project = game.Export();

		await Assert.That(project.FindNames("Empty")).IsEquivalentTo(["Empty.texture2D"]);
		await Assert.That(project.ReadText("Material.mat")).Contains($"m_Texture: {{fileID: 2800000, guid: {project.ReadGuid("Empty.texture2D")}, type: 2}}\n");
	}

	/// <summary>
	/// A texture that has a size but no image data lost its pixels, so an empty one would hide the problem.
	/// </summary>
	[Test]
	public async Task TextureThatLostItsPixelsIsNotExported()
	{
		FontTestGame game = new(UnityVersion.Parse("2022.3.62f3"));
		ITexture2D lost = game.AddTexture("Lost", 4, 4);
		lost.ImageData_C28 = [];

		await Assert.That(game.Export().FindNames("Lost")).IsEmpty();
	}

	/// <summary>
	/// The texture of a legacy font is a part of the font file. Without the font file it is an asset of its own.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task EmptyTextureOfALegacyFontIsOnlyWrittenWithoutTheFontFile(bool hasFontFile)
	{
		FontTestGame game = new(UnityVersion.Parse("2022.3.62f3"));
		IFont font = game.Collection.CreateFont();
		font.Name = "Legacy";
		font.FontData = hasFontFile ? [0, 1, 0, 0] : [];
		font.TextureP = game.AddTexture("Font Texture", 0, 0, false);

		ExportedProject project = game.Export();

		string[] expected = hasFontFile ? [] : ["Font Texture.texture2D"];
		await Assert.That(project.FindNames("Font Texture")).IsEquivalentTo(expected);
		if (!hasFontFile)
		{
			await Assert.That(project.ReadText("Legacy.asset")).Contains($"guid: {project.ReadGuid("Font Texture.texture2D")}, type: 2}}");
		}
	}
}
