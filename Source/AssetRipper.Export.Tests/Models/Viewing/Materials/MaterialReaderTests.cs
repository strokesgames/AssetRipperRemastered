using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Numerics;
using SerializedPropertyType = AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader.SerializedPropertyType;

namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

internal class MaterialReaderTests
{
	private static readonly Vector4 Red = new(1, 0, 0, 1);
	private static readonly Vector4 Blue = new(0, 0, 1, 1);

	[Test]
	public async Task AnObjectWithoutAMaterialIsGrey()
	{
		await Assert.That(MaterialReader.Read(null)).IsEqualTo(ViewerMaterial.Default);
	}

	[Test]
	public async Task AValueOfAnOldShaderIsNotTheColor()
	{
		MaterialTestGame game = new();
		game.Declare("_Color", SerializedPropertyType.Color);
		game.SetColor("_BaseColor", Blue);
		game.SetColor("_Color", Red);

		ViewerMaterial look = MaterialReader.Read(game.Material);

		await Assert.That((look.ColorProperty, look.Color)).IsEqualTo(("_Color", Red));
	}

	[Test]
	public async Task AFlagIsStrongerThanAName()
	{
		MaterialTestGame game = new();
		game.Declare("_BaseColor", SerializedPropertyType.Color);
		game.Declare("_Paint", SerializedPropertyType.Color, SerializedPropertyFlag.MainColor);
		game.Declare("_BaseMap", SerializedPropertyType.Texture);
		game.Declare("_Bricks", SerializedPropertyType.Texture, SerializedPropertyFlag.MainTexture);
		game.SetColor("_BaseColor", Blue);
		game.SetColor("_Paint", Red);
		game.SetTexture("_BaseMap", game.CreateTexture("Other"));
		game.SetTexture("_Bricks", game.CreateTexture("Bricks"));

		ViewerMaterial look = MaterialReader.Read(game.Material);

		using (Assert.Multiple())
		{
			await Assert.That((look.ColorProperty, look.Color)).IsEqualTo(("_Paint", Red));
			await Assert.That((look.TextureProperty, look.Texture?.Texture.Name.String)).IsEqualTo(("_Bricks", "Bricks"));
		}
	}

	[Test]
	public async Task AHiddenPropertyForOldMaterialsIsNotThePicture()
	{
		MaterialTestGame game = new();
		game.Declare("_BaseMap", SerializedPropertyType.Texture, SerializedPropertyFlag.MainTexture);
		game.Declare("_MainTex", SerializedPropertyType.Texture, SerializedPropertyFlag.HideInInspector);
		game.SetTexture("_BaseMap", null);
		game.SetTexture("_MainTex", game.CreateTexture("Left over"));

		await Assert.That(MaterialReader.Read(game.Material).Texture).IsNull();
	}

	[Test]
	public async Task AnotherKnownNameIsThePictureWhenTheMarkedOneIsEmpty()
	{
		MaterialTestGame game = new();
		game.Declare("_BaseMap", SerializedPropertyType.Texture, SerializedPropertyFlag.MainTexture);
		game.Declare("_BaseMap_Atlas", SerializedPropertyType.Texture);
		game.SetTexture("_BaseMap", null);
		game.SetTexture("_BaseMap_Atlas", game.CreateTexture("Atlas"));

		await Assert.That(MaterialReader.Read(game.Material).TextureProperty).IsEqualTo("_BaseMap_Atlas");
	}

	[Test]
	public async Task ATextureThatNobodyKnowsIsNotThePicture()
	{
		MaterialTestGame game = new();
		foreach (string name in (string[])["_Noise", "_Detail", "_EdgeMask"])
		{
			game.Declare(name, SerializedPropertyType.Texture);
			game.SetTexture(name, game.CreateTexture(name));
		}

		ViewerMaterial look = MaterialReader.Read(game.Material);

		await Assert.That((look.Texture, look.TextureProperty)).IsEqualTo((null, null));
	}

	[Test]
	[Arguments(TextureFormat.BC4)]
	[Arguments(TextureFormat.R8)]
	[Arguments(TextureFormat.Alpha8)]
	[Arguments(TextureFormat.EAC_R)]
	public async Task ATextureWithOneChannelIsAMask(TextureFormat format)
	{
		MaterialTestGame game = new();
		game.Declare("_BaseMap", SerializedPropertyType.Texture);
		game.Declare("_MainTex", SerializedPropertyType.Texture);
		game.SetTexture("_BaseMap", game.CreateTexture("Mask", format));
		game.SetTexture("_MainTex", game.CreateTexture("Picture"));

		await Assert.That(MaterialReader.Read(game.Material).TextureProperty).IsEqualTo("_MainTex");
	}

	[Test]
	public async Task ANormalMapIsNotThePicture()
	{
		MaterialTestGame game = new();
		game.Declare("_BaseMap", SerializedPropertyType.Texture);
		game.Declare("_MainTex", SerializedPropertyType.Texture, SerializedPropertyFlag.Normal);
		ITexture2D bumps = game.CreateTexture("Bumps", TextureFormat.DXT5);
		bumps.LightmapFormat_C28E = TextureUsageMode.NormalmapDXT5nm;
		game.SetTexture("_BaseMap", bumps);
		game.SetTexture("_MainTex", game.CreateTexture("More bumps"));

		await Assert.That(MaterialReader.Read(game.Material).Texture).IsNull();
	}

	[Test]
	public async Task ACubeIsNotThePicture()
	{
		MaterialTestGame game = new();
		game.Declare("_MainTex", SerializedPropertyType.Texture);
		game.SetTexture("_MainTex", game.Collection.CreateCubemap());

		await Assert.That(MaterialReader.Read(game.Material).Texture).IsNull();
	}

	[Test]
	[Arguments(null, 0)]
	[Arguments(2f, 2)]
	[Arguments(7f, 2)]
	[Arguments(-1f, 0)]
	[Arguments(float.NaN, 0)]
	public async Task TheLayerOfATextureArrayComesFromTheMaterial(float? slice, int expected)
	{
		MaterialTestGame game = new();
		game.Declare("_BaseMap_Atlas", SerializedPropertyType.Texture);
		game.Declare("_BaseMap_AtlasSlice", SerializedPropertyType.Float);
		ITexture2DArray array = game.Collection.CreateTexture2DArray();
		array.Depth = 3;
		array.Format = (int)GraphicsFormat.RGBA_BC7_SRGB;
		game.SetTexture("_BaseMap_Atlas", array);
		if (slice is { } value)
		{
			game.SetNumber("_BaseMap_AtlasSlice", value);
		}

		ViewerTexture? texture = MaterialReader.Read(game.Material).Texture;

		await Assert.That(texture).IsEqualTo(new ViewerTexture(array, expected, false));
	}

	/// <summary>
	/// The material still has the number of a layer then, but its shader does not read it.
	/// </summary>
	[Test]
	[Arguments(0f, null)]
	[Arguments(1f, 0)]
	[Arguments(2f, null)]
	[Arguments(float.NaN, null)]
	public async Task TheShaderSaysWhetherTheMeshHasTheLayers(float source, int? expected)
	{
		MaterialTestGame game = new();
		ITexture2DArray array = game.SetAtlas(6, source);

		ViewerMaterial material = MaterialReader.Read(game.Material);

		using (Assert.Multiple())
		{
			await Assert.That(material.LayerCoordinate).IsEqualTo(expected);
			await Assert.That(material.Texture).IsEqualTo(new ViewerTexture(array, 6, false));
			await Assert.That(MaterialReader.Read(game.Material, 3).Texture).IsEqualTo(new ViewerTexture(array, 3, false));
			await Assert.That(MaterialReader.Read(game.Material, 2000).Texture).IsEqualTo(new ViewerTexture(array, 7, false)).Because("this is the last one");
		}
	}

	/// <summary>
	/// A shader with lamps always has some keywords for them, whether the game uses them or not.
	/// </summary>
	[Test]
	[Arguments("Game/Wall", "LIGHTMAP_ON _WATER", true)]
	[Arguments("Game/Wall", "LIGHTMAP_ON DIRLIGHTMAP_COMBINED INSTANCING_ON FOG_LINEAR", true)]
	[Arguments("Game/Wall", "LIGHTMAP_ON _MAIN_LIGHT_SHADOWS", false)]
	[Arguments("Game/Wall", "LIGHTMAP_ON _ADDITIONAL_LIGHTS", false)]
	[Arguments("Game/Wall", "LIGHTMAP_ON DIRECTIONAL SHADOWS_SCREEN", false)]
	[Arguments("Game/Wall", "_WATER", false)]
	[Arguments("Game/Wall", "", false)]
	[Arguments("Standard", "LIGHTMAP_ON", false)]
	public async Task AShaderThatKnowsLightMapsAndNoLampsOnlyHasBakedLight(string name, string keywords, bool expected)
	{
		MaterialTestGame game = new(name);
		foreach (string keyword in keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			game.Shader.ParsedForm!.KeywordNames!.Add(keyword);
		}

		await Assert.That(MaterialReader.Read(game.Material).HasOnlyBakedLight).IsEqualTo(expected);
	}

	/// <summary>
	/// Many of them calculate with the sun themselves, and nothing outside of their programs says so.
	/// </summary>
	[Test]
	[Arguments("Lit")]
	[Arguments("Unlit")]
	public async Task NothingIsSaidAboutTheLightOfAShaderGraph(string type)
	{
		MaterialTestGame game = new();
		game.AddTag("UniversalMaterialType", type);
		game.Shader.ParsedForm!.KeywordNames!.Add("LIGHTMAP_ON");

		await Assert.That(MaterialReader.Read(game.Material).HasOnlyBakedLight).IsFalse();
	}

	[Test]
	public async Task AMeshOnlyHasLayersForATextureArray()
	{
		MaterialTestGame game = new();
		game.Declare("_MainTex", SerializedPropertyType.Texture);
		game.Declare("_MainTexSliceSource", SerializedPropertyType.Float);
		game.SetTexture("_MainTex", game.CreateTexture("Bricks"));
		game.SetNumber("_MainTexSliceSource", 1);
		MaterialTestGame old = new();
		old.SetAtlas(6, 1);
		old.Shader.ParsedForm!.PropInfo.Props.RemoveAt(2);

		using (Assert.Multiple())
		{
			await Assert.That(MaterialReader.Read(game.Material).LayerCoordinate).IsNull();
			await Assert.That(MaterialReader.Read(old.Material).LayerCoordinate).IsNull().Because("the value is left from another shader");
		}
	}

	[Test]
	public async Task TheScaleAndPlaceOfThePictureAreRead()
	{
		MaterialTestGame game = new();
		game.Declare("_MainTex", SerializedPropertyType.Texture);
		UnityTexEnv_5 value = game.SetTexture("_MainTex", game.CreateTexture("Bricks"));
		value.Scale.X = 2;
		value.Scale.Y = 3;
		value.Offset.X = 0.25f;
		value.Offset.Y = float.NaN;

		await Assert.That(MaterialReader.Read(game.Material).TilingAndOffset).IsEqualTo(new Vector4(2, 3, 0.25f, 0));
	}

	[Test]
	public async Task AMissingValueIsTheOneOfTheShader()
	{
		MaterialTestGame game = new();
		ISerializedProperty color = game.Declare("_Color", SerializedPropertyType.Color);
		color.DefValue_0_ = 1;
		color.DefValue_3_ = 1;

		await Assert.That(MaterialReader.Read(game.Material).Color).IsEqualTo(Red);
	}

	[Test]
	public async Task EverythingCountsWithoutAShader()
	{
		MaterialTestGame game = new();
		game.SetColor("_Color", Red);
		game.SetTexture("_MainTex", game.CreateTexture("Bricks"));
		game.Material.Shader_C21P = null;

		ViewerMaterial look = MaterialReader.Read(game.Material);

		using (Assert.Multiple())
		{
			await Assert.That((look.ColorProperty, look.TextureProperty)).IsEqualTo(("_Color", "_MainTex"));
			await Assert.That((look.SourceBlend, look.DestinationBlend, look.Cull, look.WritesDepth)).IsEqualTo((1, 0, 2, true));
		}
	}

	[Test]
	public async Task AMaterialWithoutAColorIsWhite()
	{
		ViewerMaterial look = MaterialReader.Read(new MaterialTestGame().Material);

		await Assert.That((look.ColorProperty, look.Color)).IsEqualTo((null, Vector4.One));
	}

	[Test]
	public async Task GlassBlendsBecauseItsShaderSaysSo()
	{
		MaterialTestGame game = new();
		ISerializedPass pass = game.AddPass("UniversalForward");
		pass.State.RtBlend0.SourceBlend.Value = 5;
		pass.State.RtBlend0.DestinationBlend.Value = 10;
		pass.State.ZWrite.Value = 0;
		pass.State.Culling.Value = 0;

		ViewerMaterial look = MaterialReader.Read(game.Material);

		await Assert.That((look.SourceBlend, look.DestinationBlend, look.Cull, look.WritesDepth)).IsEqualTo((5, 10, 0, false));
	}

	[Test]
	[Arguments("Game/Water", 5, 0f, 0.5f)]
	[Arguments("Game/Water", 5, 0.1f, 0.1f)]
	[Arguments("Game/Water", 1, 0f, 0f)]
	[Arguments("Universal Render Pipeline/Lit", 5, 0f, 0f)]
	public async Task WaterWithoutAlphaIsNotInvisible(string shader, int sourceBlend, float alpha, float expected)
	{
		MaterialTestGame game = new(shader);
		game.AddPass().State.RtBlend0.SourceBlend.Value = sourceBlend;
		game.Declare("_Color", SerializedPropertyType.Color);
		game.SetColor("_Color", new Vector4(0, 0, 1, alpha));

		await Assert.That(MaterialReader.Read(game.Material).Color).IsEqualTo(new Vector4(0, 0, 1, expected));
	}

	[Test]
	public async Task AStateCanBeTheNameOfAProperty()
	{
		MaterialTestGame game = new();
		ISerializedPass pass = game.AddPass();
		pass.State.RtBlend0.SourceBlend.Name = "_SrcBlend";
		pass.State.RtBlend0.DestinationBlend.Name = "_DstBlend";
		pass.State.Culling.Name = "_Cull";
		game.SetNumber("_SrcBlend", 5);
		game.Declare("_SrcBlend", SerializedPropertyType.Float).DefValue_0_ = 1;
		game.Declare("_DstBlend", SerializedPropertyType.Float).DefValue_0_ = 10;

		ViewerMaterial look = MaterialReader.Read(game.Material);

		// The first is saved in the material, the second is not, and nobody knows the third.
		await Assert.That((look.SourceBlend, look.DestinationBlend, look.Cull)).IsEqualTo((5, 10, 2));
	}

	[Test]
	public async Task ADamagedStateIsSolid()
	{
		MaterialTestGame game = new();
		ISerializedPass pass = game.AddPass();
		pass.State.RtBlend0.SourceBlend.Value = 99;
		pass.State.RtBlend0.DestinationBlend.Value = float.NaN;
		pass.State.Culling.Value = float.PositiveInfinity;

		ViewerMaterial look = MaterialReader.Read(game.Material);

		await Assert.That((look.SourceBlend, look.DestinationBlend, look.Cull)).IsEqualTo((1, 0, 0));
	}

	[Test]
	[Arguments("ShadowCaster")]
	[Arguments("DEPTHONLY")]
	[Arguments("DepthNormalsOnly")]
	[Arguments("Meta")]
	[Arguments("MotionVectors")]
	[Arguments("SceneSelectionPass")]
	[Arguments("GBuffer")]
	[Arguments("DistortionVectors")]
	[Arguments("TransparentDepthPrepass")]
	public async Task PassesForOtherThingsAreSkipped(string lightMode)
	{
		MaterialTestGame game = new();
		game.AddPass(lightMode).State.RtBlend0.DestinationBlend.Value = 1;
		game.AddPass("Forward").State.RtBlend0.DestinationBlend.Value = 10;

		await Assert.That(MaterialReader.Read(game.Material).DestinationBlend).IsEqualTo(10);
	}

	/// <summary>
	/// An outline is a larger copy of the object of which only the inside is drawn. Many shaders do that first.
	/// </summary>
	[Test]
	[Arguments(true, 2)]
	[Arguments(false, 1)]
	public async Task AnOutlineOnlyCountsWhenThereIsNothingElse(bool hasPicture, int expected)
	{
		MaterialTestGame game = new();
		game.SetNumber("_OutlineCull", 1);
		game.AddPass("DepthOnly");
		game.AddPass().State.Culling.Name = "_OutlineCull";
		if (hasPicture)
		{
			game.AddPass();
			game.AddPass().State.Culling.Value = 0;
		}

		await Assert.That(MaterialReader.Read(game.Material).Cull).IsEqualTo(expected);
	}

	[Test]
	public async Task APassWithoutColorIsSkipped()
	{
		MaterialTestGame game = new();
		ISerializedPass depth = game.AddPass();
		depth.State.RtBlend0.ColMask.Value = 0;
		depth.State.RtBlend0.DestinationBlend.Value = 1;
		ISerializedPass alpha = game.AddPass();
		alpha.State.RtBlend0.ColMask.Value = 1;
		alpha.State.RtBlend0.DestinationBlend.Value = 1;
		ISerializedPass grab = game.AddPass();
		grab.Type = (int)SerializedPassType.GrabPass;
		grab.State.RtBlend0.DestinationBlend.Value = 1;
		game.AddPass().State.RtBlend0.DestinationBlend.Value = 10;

		await Assert.That(MaterialReader.Read(game.Material).DestinationBlend).IsEqualTo(10);
	}

	[Test]
	[Arguments("nothing is known", true)]
	[Arguments("color", true)]
	[Arguments("only stencil", false)]
	[Arguments("only alpha", false)]
	[Arguments("stencil and color", true)]
	[Arguments("stencil and a pass of another shader", true)]
	[Arguments("the material switches it off", false)]
	[Arguments("only color for shadows", true)]
	public async Task AMaterialWithoutAnyColorIsNotVisible(string shader, bool expected)
	{
		MaterialTestGame game = new();
		if (shader is not "nothing is known")
		{
			ISerializedPass pass = game.AddPass(shader is "only color for shadows" ? "ShadowCaster" : "");
			pass.State.RtBlend0.ColMask.Value = shader is "color" or "only color for shadows" ? 15 : shader is "only alpha" ? 1 : 0;
			if (shader is "the material switches it off")
			{
				pass.State.RtBlend0.ColMask.Name = "_ColorMask";
				pass.State.RtBlend0.ColMask.Value = 15;
				game.SetNumber("_ColorMask", 0);
			}
			if (shader is "stencil and color" or "stencil and a pass of another shader")
			{
				ISerializedPass second = game.AddPass();
				second.Type = (int)(shader is "stencil and color" ? SerializedPassType.Pass : SerializedPassType.UsePass);
				second.State.RtBlend0.ColMask.Value = shader is "stencil and color" ? 15 : 0;
			}
		}

		await Assert.That(MaterialReader.IsVisible(game.Material)).IsEqualTo(expected);
	}

	[Test]
	public async Task HolesNeedASwitchAndAPictureWithAlpha()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ReadCutoff(TextureFormat.DXT5, game => game.AddTag("RenderType", "TransparentCutout"))).IsEqualTo(0.3f);
			await Assert.That(ReadCutoff(TextureFormat.BC7, game => game.AddTag("Queue", "AlphaTest+10"))).IsEqualTo(0.3f);
			await Assert.That(ReadCutoff(TextureFormat.DXT5, game => game.Material.CustomRenderQueue_C21 = 2499)).IsEqualTo(0.3f);
			await Assert.That(ReadCutoff(TextureFormat.DXT5, game => Switch(game, "_AlphaClip", true))).IsEqualTo(0.3f);
			await Assert.That(ReadCutoff(TextureFormat.DXT5, game => Switch(game, "_AlphaCutoffEnable", true))).IsEqualTo(0.3f);
			await Assert.That(ReadCutoff(TextureFormat.DXT5, game => Switch(game, "_AlphaClip", false))).IsEqualTo(0f).Because("the value is from an old shader");
			await Assert.That(ReadCutoff(TextureFormat.DXT1, game => game.AddTag("RenderType", "TransparentCutout"))).IsEqualTo(0f).Because("the picture has no alpha");
			await Assert.That(ReadCutoff(TextureFormat.DXT5, game => game.Material.CustomRenderQueue_C21 = 2500)).IsEqualTo(0f);
			await Assert.That(ReadCutoff(TextureFormat.DXT5, _ => { })).IsEqualTo(0f);
		}

		static void Switch(MaterialTestGame game, string name, bool isDeclared)
		{
			game.SetNumber(name, 1);
			if (isDeclared)
			{
				game.Declare(name, SerializedPropertyType.Float);
			}
		}

		static float ReadCutoff(TextureFormat format, Action<MaterialTestGame> change)
		{
			MaterialTestGame game = new();
			game.AddPass();
			game.Declare("_MainTex", SerializedPropertyType.Texture);
			game.Declare("_Cutoff", SerializedPropertyType.Range);
			game.SetTexture("_MainTex", game.CreateTexture("Leaves", format));
			game.SetNumber("_Cutoff", 0.3f);
			change(game);
			return MaterialReader.Read(game.Material).Cutoff;
		}
	}

	[Test]
	[Arguments("Universal Render Pipeline/Unlit", true)]
	[Arguments("Universal Render Pipeline/Lit", false)]
	[Arguments("Unlit/Texture", true)]
	[Arguments("Game/Unlit", false)]
	[Arguments("Legacy Shaders/Particles/Additive", true)]
	public async Task OnlyUnitysOwnUnlitShadersAreUnlit(string shader, bool expected)
	{
		await Assert.That(MaterialReader.Read(new MaterialTestGame(shader).Material).IsUnlit).IsEqualTo(expected);
	}

	[Test]
	[Arguments("", 2000)]
	[Arguments("Geometry+1", 2001)]
	[Arguments("Transparent-50", 2950)]
	[Arguments("transparent", 3000)]
	[Arguments("Background", 1000)]
	[Arguments("AlphaTest + 5", 2455)]
	[Arguments("Overlay+99999999999", 4000)]
	public async Task TheQueueOfTheShaderIsANumber(string text, int expected)
	{
		MaterialTestGame game = new();
		game.AddTag("Queue", text);
		int own = MaterialReader.Read(game.Material).Queue;
		game.Material.CustomRenderQueue_C21 = 2700;

		await Assert.That((own, MaterialReader.Read(game.Material).Queue)).IsEqualTo((expected, 2700));
	}

	[Test]
	public async Task TheNamesOfShaderAndPipelineAreThere()
	{
		MaterialTestGame game = new();
		game.AddTag("RenderPipeline", "UniversalPipeline");

		ViewerMaterial look = MaterialReader.Read(game.Material);

		await Assert.That((look.Name, look.Shader, look.Pipeline)).IsEqualTo(("Wall", "Game/Wall", "UniversalPipeline"));
	}

	[Test]
	public async Task ASpriteKeepsItsPictureAndBlendsLikeTheMaterial()
	{
		MaterialTestGame game = new("Game/Ghost");
		ISerializedPass pass = game.AddPass();
		pass.State.RtBlend0.SourceBlend.Value = 5;
		pass.State.RtBlend0.DestinationBlend.Value = 1;
		game.Declare("_MainTex", SerializedPropertyType.Texture);
		game.SetTexture("_MainTex", game.CreateTexture("Of the material"));
		ITexture2D picture = game.CreateTexture("Of the sprite", TextureFormat.DXT5);

		ViewerMaterial look = MaterialReader.ReadForSprite(game.Material, picture);

		using (Assert.Multiple())
		{
			await Assert.That(look.Texture).IsEqualTo(new ViewerTexture(picture, 0, false));
			await Assert.That((look.SourceBlend, look.DestinationBlend, look.IsUnlit)).IsEqualTo((5, 1, true));
			await Assert.That(look.TilingAndOffset).IsEqualTo(new Vector4(1, 1, 0, 0));
		}
	}

	[Test]
	public async Task ASpriteWithoutAReadableShaderBlendsLikeUnitysSprites()
	{
		MaterialTestGame game = new();
		ITexture2D picture = game.CreateTexture("Of the sprite", TextureFormat.DXT5);
		ViewerMaterial[] looks = [MaterialReader.ReadForSprite(null, picture), MaterialReader.ReadForSprite(game.Material, picture)];

		using (Assert.Multiple())
		{
			foreach (ViewerMaterial look in looks)
			{
				await Assert.That((look.SourceBlend, look.DestinationBlend, look.Cull, look.WritesDepth, look.Color)).IsEqualTo((1, 10, 0, false, Vector4.One));
			}
			await Assert.That((looks[1].Name, looks[1].Shader)).IsEqualTo(("Wall", "Game/Wall"));
		}
	}
}
