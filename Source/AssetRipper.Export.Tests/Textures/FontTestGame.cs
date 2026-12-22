using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Textures;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using PrimitiveType = AssetRipper.SerializationLogic.PrimitiveType;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// A small in-memory game with font assets and their atlas textures, stored the way a player build stores them.
/// </summary>
internal sealed class FontTestGame
{
	public const int Static = 0;
	public const int Dynamic = 1;
	public const int DynamicOS = 2;

	public ProcessedAssetCollection Collection { get; }

	public GameBundle Bundle => (GameBundle)Collection.Bundle;

	public FontTestGame(UnityVersion version)
	{
		Collection = AssetCreator.CreateCollection(version);
	}

	/// <summary>
	/// Add an Alpha8 texture without mipmaps whose pixels are all 0x80.
	/// </summary>
	public ITexture2D AddTexture(string name, int width, int height, bool readable = true)
	{
		ITexture2D texture = Collection.CreateTexture2D();
		texture.Name = name;
		texture.Width_C28 = width;
		texture.Height_C28 = height;
		texture.Format_C28E = TextureFormat.Alpha8;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = 1;
		texture.Dimension_C28 = 2;
		texture.IsReadable_C28 = readable;
		byte[] pixels = new byte[width * height];
		pixels.AsSpan().Fill(0x80);
		texture.ImageData_C28 = pixels;
		if (texture.Has_CompleteImageSize_C28_UInt32())
		{
			texture.CompleteImageSize_C28_UInt32 = (uint)pixels.Length;
		}
		else
		{
			texture.CompleteImageSize_C28_Int32 = pixels.Length;
		}
		return texture;
	}

	/// <summary>
	/// Add a font asset with the fields that <c>TMP_FontAsset</c> and UI Toolkit's <c>FontAsset</c> share.
	/// </summary>
	public IMonoBehaviour AddFontAsset(string name, string className, int populationMode, params ITexture2D[] atlases)
	{
		IMonoScript script = Collection.CreateMonoScript();
		script.Name = className;
		script.ClassName_R = className;
		script.AssemblyName = "Unity.TextMeshPro";

		SerializableStructure structure = new FontAssetType().CreateSerializableStructure();
		structure.InitializeFields(Collection.Version);
		structure["m_AtlasPopulationMode"].AsInt32 = populationMode;
		structure["m_AtlasTextures"].AsAssetArray = atlases.Select(atlas =>
		{
			IUnityAssetBase pptr = SerializablePointerType.Shared.CreateInstance(1, Collection.Version);
			((IPPtr_Object)pptr).SetAsset(Collection, atlas);
			return pptr;
		}).ToArray();

		IMonoBehaviour fontAsset = Collection.CreateMonoBehaviour();
		fontAsset.Name = name;
		fontAsset.ScriptP = script;
		fontAsset.Structure = structure;
		return fontAsset;
	}

	/// <summary>
	/// Add a material that shows the texture, like the one every font asset has.
	/// </summary>
	public IMaterial AddMaterial(string name, ITexture2D texture)
	{
		IMaterial material = Collection.CreateMaterial();
		material.Name = name;
		(_, UnityTexEnv_5 textureParameter) = material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew();
		textureParameter.Texture.SetAsset(Collection, texture);
		return material;
	}

	/// <summary>
	/// Process and export the game, with images as TGA files.
	/// </summary>
	/// <remarks>
	/// The PNG encoder fails for the rest of the process when two tests use it for the first time at the same moment.
	/// </remarks>
	public ExportedProject Export()
	{
		GameData gameData = new(Bundle, Collection.Version, new BaseManager((s) => { }), null);
		new MainAssetProcessor().Process(gameData);
		new SpriteProcessor().Process(gameData);

		FullConfiguration settings = new();
		settings.ExportSettings.ImageExportFormat = ImageExportFormat.Tga;
		VirtualFileSystem fileSystem = new();
		new ExportHandler(settings).Export(gameData, "/output", fileSystem);
		return new ExportedProject(fileSystem);
	}

	private sealed class FontAssetType : SerializableType
	{
		public FontAssetType() : base("TMPro", PrimitiveType.Complex, "TMP_FontAsset")
		{
			Fields =
			[
				new(new IntType(), 0, "m_AtlasPopulationMode", false),
				new(SerializablePointerType.Shared, 1, "m_AtlasTextures", false),
			];
			MaxDepth = 1;
		}
	}

	private sealed class IntType : SerializableType
	{
		public IntType() : base(null, PrimitiveType.Int, "int")
		{
			MaxDepth = 0;
		}
	}
}
