using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.ColorRGBAf;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Numerics;
using SerializedPropertyType = AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader.SerializedPropertyType;

namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

/// <summary>
/// A game in memory with one shader and one material. The shader has nothing at first, so each test adds what it is about.
/// </summary>
internal sealed class MaterialTestGame
{
	public MaterialTestGame(string shaderName = "Game/Wall") : this(AssetCreator.CreateCollection(UnityVersion.Parse("2022.3.62f3")), shaderName)
	{
	}

	/// <summary>
	/// Puts the shader and the material into another game.
	/// </summary>
	public MaterialTestGame(ProcessedAssetCollection collection, string shaderName = "Game/Wall")
	{
		Collection = collection;
		Shader = Collection.CreateShader();
		Shader.ParsedForm!.Name = shaderName;
		Shader.ParsedForm.SubShaders.AddNew();
		Material = Collection.CreateMaterial();
		Material.Name = "Wall";
		Material.CustomRenderQueue_C21 = -1;
		Material.Shader_C21P = Shader;
	}

	public ProcessedAssetCollection Collection { get; }

	public IShader Shader { get; }

	public IMaterial Material { get; }

	/// <summary>
	/// Declares a property in the shader.
	/// </summary>
	public ISerializedProperty Declare(string name, SerializedPropertyType type, SerializedPropertyFlag flags = SerializedPropertyFlag.None)
	{
		ISerializedProperty property = Shader.ParsedForm!.PropInfo.Props.AddNew();
		property.Name = name;
		property.Type = (int)type;
		property.Flags = (uint)flags;
		return property;
	}

	/// <summary>
	/// Adds a solid pass that writes all channels and depth, and does not draw the back.
	/// </summary>
	public ISerializedPass AddPass(string lightMode = "")
	{
		ISerializedPass pass = Shader.ParsedForm!.SubShaders[0].Passes.AddNew();
		pass.State.RtBlend0.ColMask.Value = 15;
		pass.State.RtBlend0.SourceBlend.Value = 1;
		pass.State.ZWrite.Value = 1;
		pass.State.Culling.Value = 2;
		if (lightMode.Length > 0)
		{
			pass.State.Tags.Tags.Add("LightMode", lightMode);
		}
		return pass;
	}

	/// <summary>
	/// Adds a tag to the sub-shader.
	/// </summary>
	public void AddTag(string name, string value)
	{
		Shader.ParsedForm!.SubShaders[0].Tags.Tags.Add(name, value);
	}

	/// <summary>
	/// Saves a number in the material.
	/// </summary>
	public void SetNumber(string name, float value)
	{
		Material.SavedProperties_C21.Floats_AssetDictionary_Utf8String_Single!.Add(name, value);
	}

	/// <summary>
	/// Saves a color in the material.
	/// </summary>
	public void SetColor(string name, Vector4 value)
	{
		AssetPair<Utf8String, ColorRGBAf> pair = Material.SavedProperties_C21.Colors_AssetDictionary_Utf8String_ColorRGBAf!.AddNew();
		pair.Key = name;
		pair.Value.R = value.X;
		pair.Value.G = value.Y;
		pair.Value.B = value.Z;
		pair.Value.A = value.W;
	}

	/// <summary>
	/// Saves a texture in the material.
	/// </summary>
	public UnityTexEnv_5 SetTexture(string name, IImageTexture? texture)
	{
		AssetPair<Utf8String, UnityTexEnv_5> pair = Material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew();
		pair.Key = name;
		pair.Value.Texture.SetAsset(Collection, texture);
		pair.Value.Scale.X = 1;
		pair.Value.Scale.Y = 1;
		return pair.Value;
	}

	/// <summary>
	/// Gives the material a texture array with 8 layers.
	/// </summary>
	/// <param name="layer">The layer that the material has.</param>
	/// <param name="source">Where the shader finds the layer: 0 in the material, 1 in the mesh.</param>
	public ITexture2DArray SetAtlas(int layer, float source)
	{
		ITexture2DArray array = Collection.CreateTexture2DArray();
		array.Name = "Atlas";
		array.Depth = 8;
		array.Format = (int)GraphicsFormat.RGBA_BC7_SRGB;
		Declare("_Pictures", SerializedPropertyType.Texture, SerializedPropertyFlag.MainTexture);
		Declare("_PicturesSlice", SerializedPropertyType.Float);
		Declare("_PicturesSliceSource", SerializedPropertyType.Float);
		SetTexture("_Pictures", array);
		SetNumber("_PicturesSlice", layer);
		SetNumber("_PicturesSliceSource", source);
		return array;
	}

	/// <summary>
	/// Makes a texture that only has a name and a format.
	/// </summary>
	public ITexture2D CreateTexture(string name, TextureFormat format = TextureFormat.DXT1)
	{
		ITexture2D texture = Collection.CreateTexture2D();
		texture.Name = name;
		texture.Format_C28E = format;
		return texture;
	}
}
