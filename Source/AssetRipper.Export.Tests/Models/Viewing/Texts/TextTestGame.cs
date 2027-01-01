using AssetRipper.Assets;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// A game in memory with fonts and texts, as the files of TextMesh Pro have them.
/// </summary>
/// <remarks>
/// Every letter of its fonts is 40 pixels wide and 60 high, starts 5 to the right, and the next one follows after 50. The size of the fonts is 100.
/// </remarks>
internal sealed class TextTestGame
{
	public const int Distance = 4165;
	public const int Bitmap = 4118;

	private const int AtlasSize = 1024;
	private readonly Dictionary<string, IMonoScript> scripts = [];

	public ModelTestGame Game { get; } = new();

	/// <summary>
	/// Adds a texture with one byte for each pixel.
	/// </summary>
	public ITexture2D AddAtlas(string name, int size = AtlasSize)
	{
		ITexture2D texture = Game.Collection.CreateTexture2D();
		texture.Name = name;
		texture.Width_C28 = size;
		texture.Height_C28 = size;
		texture.Format_C28E = TextureFormat.Alpha8;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = 1;
		texture.ImageData_C28 = new byte[size * size];
		return texture;
	}

	/// <summary>
	/// Adds a material with one of the shaders of TextMesh Pro.
	/// </summary>
	public IMaterial AddMaterial(string name, ITexture2D? atlas, string shader = "TextMeshPro/Distance Field")
	{
		IMaterial material = Game.CreateMaterial(name);
		material.CustomRenderQueue_C21 = -1;
		IShader shaderAsset = Game.Collection.CreateShader();
		shaderAsset.ParsedForm!.Name = shader;
		material.Shader_C21P = shaderAsset;
		(_, UnityTexEnv_5 texture) = AddTexture(material);
		texture.Texture.SetAsset(Game.Collection, atlas);
		return material;

		static (string, UnityTexEnv_5) AddTexture(IMaterial material)
		{
			AssetRipper.Assets.Generics.AssetPair<AssetRipper.Primitives.Utf8String, UnityTexEnv_5> pair = material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew();
			pair.Key = "_MainTex";
			return ("_MainTex", pair.Value);
		}
	}

	/// <summary>
	/// Adds a font asset.
	/// </summary>
	/// <param name="name">The name.</param>
	/// <param name="letters">The letters that it has. A letter after the first ten is on the next line of the picture.</param>
	/// <param name="more">Fields that replace the usual ones.</param>
	public IMonoBehaviour AddFont(string name, string letters, ScriptFields? more = null, int renderMode = Distance, ITexture2D? atlas = null)
	{
		atlas ??= AddAtlas(name + " Atlas");
		ScriptFields fields = new()
		{
			{ "m_Material", AddMaterial(name + " Material", atlas, renderMode == Bitmap ? "TextMeshPro/Bitmap" : "TextMeshPro/Distance Field") },
			{ "m_AtlasRenderMode", renderMode },
			{ "m_AtlasWidth", atlas.Width_C28 },
			{ "m_AtlasHeight", atlas.Height_C28 },
			{ "m_AtlasPadding", 9 },
			{ "m_AtlasTextures", new IUnityObjectBase?[] { atlas } },
			{ "m_GlyphTable", letters.Select((_, i) => CreateGlyph(i)).ToArray() },
			{ "m_CharacterTable", letters.Select((letter, i) => new ScriptFields() { { "m_Unicode", (int)letter }, { "m_GlyphIndex", i + 1 }, { "m_Scale", 1f } }).ToArray() },
			{ "boldSpacing", 7f },
			{ "italicStyle", 35 },
			{ "tabSize", 10 },
			{ "m_FaceInfo", CreateFace() },
		};
		return AddScript("TMP_FontAsset", name, Merge(fields, more));
	}

	private static ScriptFields CreateFace()
	{
		return new()
		{
			{ "m_PointSize", 100f },
			{ "m_Scale", 1f },
			{ "m_LineHeight", 120f },
			{ "m_AscentLine", 90f },
			{ "m_CapLine", 70f },
			{ "m_DescentLine", -20f },
			{ "m_SuperscriptOffset", 90f },
			{ "m_SuperscriptSize", 0.5f },
			{ "m_SubscriptOffset", -20f },
			{ "m_SubscriptSize", 0.5f },
			{ "m_TabWidth", 25f },
		};
	}

	private static ScriptFields CreateGlyph(int index)
	{
		return new()
		{
			{ "m_Index", index + 1 },
			{ "m_Scale", 1f },
			{ "m_AtlasIndex", 0 },
			{
				"m_Metrics", new ScriptFields()
				{
					{ "m_Width", 40f },
					{ "m_Height", 60f },
					{ "m_HorizontalBearingX", 5f },
					{ "m_HorizontalBearingY", 60f },
					{ "m_HorizontalAdvance", 50f },
				}
			},
			{
				"m_GlyphRect", new ScriptFields()
				{
					{ "m_X", 10 + index % 10 * 60 },
					{ "m_Y", 10 + index / 10 * 80 },
					{ "m_Width", 40 },
					{ "m_Height", 60 },
				}
			},
		};
	}

	/// <summary>
	/// Adds an object with a <c>TextMeshPro</c> and a renderer, in a rectangle of 20 x 5 units.
	/// </summary>
	public ITransform AddText(string name, ITransform? parent, string text, IMonoBehaviour? font, ScriptFields? more = null, Vector2? size = null)
	{
		ITransform transform = Game.CreateRect(name, parent, default, size ?? new Vector2(20, 5));
		IMeshRenderer renderer = ModelTestGame.AddComponent(transform, ClassIDType.MeshRenderer, Game.Collection.CreateMeshRenderer());
		renderer.Enabled = true;
		AddTextComponent(transform, "TextMeshPro", text, font, more);
		return transform;
	}

	/// <summary>
	/// Adds an object with a <c>TextMeshProUGUI</c>, in a rectangle of 200 x 50 units.
	/// </summary>
	public ITransform AddCanvasText(string name, ITransform parent, string text, IMonoBehaviour? font, ScriptFields? more = null)
	{
		ITransform transform = Game.CreateRect(name, parent, default, new Vector2(200, 50));
		AddTextComponent(transform, "TextMeshProUGUI", text, font, more);
		return transform;
	}

	private void AddTextComponent(ITransform transform, string className, string text, IMonoBehaviour? font, ScriptFields? more)
	{
		ScriptFields fields = new()
		{
			{ "m_text", text },
			{ "m_fontAsset", font },
			{ "m_fontSize", 10f },
			{ "m_fontColor", Vector4.One },
			{ "m_HorizontalAlignment", 1 },
			{ "m_VerticalAlignment", 256 },
			{ "m_textAlignment", 65535 },
			{ "m_enableWordWrapping", true },
			{ "m_isRichText", true },
		};
		IMonoBehaviour behaviour = AddScript(className, "", Merge(fields, more));
		behaviour.Enabled = 1;
		ModelTestGame.AddComponent(transform, ClassIDType.MonoBehaviour, behaviour);
	}

	/// <summary>
	/// Adds a component of Unity's user interface to an object.
	/// </summary>
	public IMonoBehaviour AddInterfaceScript(ITransform transform, string className, ScriptFields fields)
	{
		IMonoBehaviour behaviour = AddScript(className, "", fields, "UnityEngine.UI");
		behaviour.Enabled = 1;
		return ModelTestGame.AddComponent(transform, ClassIDType.MonoBehaviour, behaviour);
	}

	/// <summary>
	/// Adds an object with a <c>Text</c> of the size 20 in a rectangle of 200 x 50 units.
	/// </summary>
	public ITransform AddOldText(string name, ITransform parent, string text, IFont? font)
	{
		ITransform transform = Game.CreateRect(name, parent, default, new Vector2(200, 50));
		AddInterfaceScript(transform, "Text", new()
		{
			{ "m_Text", text },
			{ "m_Color", Vector4.One },
			{ "m_Material", null },
			{
				"m_FontData", new ScriptFields()
				{
					{ "m_Font", font },
					{ "m_FontSize", 20 },
					{ "m_RichText", true },
					{ "m_HorizontalOverflow", 1 },
					{ "m_VerticalOverflow", 1 },
					{ "m_LineSpacing", 1f },
				}
			},
		});
		return transform;
	}

	/// <summary>
	/// Adds a font of Unity itself with a font file, whose letters are boxes that are 900 high and follow each other after 1000.
	/// </summary>
	public IFont AddFontFile(string letters)
	{
		FontFileBuilder builder = new();
		foreach (char letter in letters)
		{
			builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, -100, 900, 800)), 1000, 0, letter);
		}
		IFont font = Game.Collection.CreateFont();
		font.Name = "Font File";
		font.FontData = builder.Build();
		(font.FontSize, font.Ascent, font.Descent, font.LineSpacing) = (16, 14, -3, 18);
		font.TextureP = AddAtlas("Font Texture", 1);
		return font;
	}

	/// <summary>
	/// Adds the settings of TextMesh Pro.
	/// </summary>
	public void AddSettings(IMonoBehaviour? font, params IMonoBehaviour[] fallbacks)
	{
		AddScript("TMP_Settings", "TMP Settings", new()
		{
			{ "m_defaultFontAsset", font },
			{ "m_fallbackFontAssets", fallbacks.ToArray<IUnityObjectBase?>() },
		});
	}

	/// <summary>
	/// Adds a script of the namespace TMPro.
	/// </summary>
	/// <param name="className">The name of its class.</param>
	/// <param name="name">The name of the asset.</param>
	/// <param name="fields">Its fields, or null when they cannot be read.</param>
	/// <param name="namespaceName">Another namespace.</param>
	public IMonoBehaviour AddScript(string className, string name, ScriptFields? fields, string namespaceName = "TMPro")
	{
		if (!scripts.TryGetValue(className, out IMonoScript? script))
		{
			script = Game.Collection.CreateMonoScript();
			script.Namespace = namespaceName;
			script.ClassName_R = className;
			script.AssemblyName = namespaceName == "TMPro" ? "Unity.TextMeshPro" : "UnityEngine.UI";
			scripts.Add(className, script);
		}
		IMonoBehaviour behaviour = Game.Collection.CreateMonoBehaviour();
		behaviour.Name = name;
		behaviour.ScriptP = script;
		behaviour.Structure = fields?.Create(Game.Collection);
		return behaviour;
	}

	private static ScriptFields Merge(ScriptFields fields, ScriptFields? more)
	{
		return more is null ? fields : fields.Replace(more);
	}
}
