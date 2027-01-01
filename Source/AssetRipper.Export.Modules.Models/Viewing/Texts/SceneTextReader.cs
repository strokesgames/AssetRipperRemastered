using AssetRipper.Assets;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_102;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Finds the texts of a scene and puts their letters at their places.
/// </summary>
/// <remarks>
/// A canvas that covers the screen counts as a whole, so the texts on it are not here. One text that cannot be read never ends the others: it is
/// in the list with its <see cref="ViewerText.Problem"/>.
/// </remarks>
internal sealed class SceneTextReader
{
	private readonly SceneWalk walk;
	private readonly TextFontLibrary fonts;
	private readonly CanvasPlaces canvases;
	private readonly LayoutPlaces layouts;
	private readonly bool isLinear;
	private readonly Dictionary<IMonoScript, TextKind?> kinds = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<(IMaterial Material, TextFont Font), bool> matches = [];
	private readonly Dictionary<(IMaterial? Look, TextFont Font), (float Edge, float BoldEdge)> edges = [];
	private readonly Dictionary<(IMaterial? Look, TextFont Font, TextPart Part), int?> numbers = [];
	private readonly List<PlacedText> found = [];
	private int letterCount;
	private int damagedCount;

	/// <param name="walk">The objects of the scene.</param>
	public SceneTextReader(SceneWalk walk)
	{
		this.walk = walk;
		fonts = new TextFontLibrary(walk.Count > 0 ? walk.Objects[0].Collection.Bundle.GetRoot() : null);
		canvases = new CanvasPlaces(walk);
		layouts = new LayoutPlaces(walk);
		isLinear = walk.Count > 0 && !GameColorSpace.IsGamma(walk.Objects[0]);
	}

	/// <summary>
	/// Reads all texts at once.
	/// </summary>
	/// <param name="walk">The objects of the scene.</param>
	/// <param name="materials">Gets the numbers of the materials.</param>
	public static SceneTexts Read(SceneWalk walk, SceneMaterials materials)
	{
		SceneTextReader reader = new(walk);
		reader.PlaceLetters();
		return reader.Finish(materials);
	}

	/// <summary>
	/// Reads the texts and puts their letters at their places. This takes the most time, and changes nothing that anybody else uses, so it can
	/// happen while another thread reads the rest of the scene.
	/// </summary>
	public void PlaceLetters()
	{
		for (int i = 0; i < walk.Count; i++)
		{
			if (walk.IsOnScreen(i) || (walk.Flags[i] & (ViewerObjectFlags.Script | ViewerObjectFlags.Renderer)) == 0)
			{
				continue;
			}
			foreach (IComponent component in walk.Components[i])
			{
				if (GetKind(component) is { } kind)
				{
					found.Add(ReadOne(i, component, kind));
				}
			}
		}
	}

	/// <summary>
	/// Gives the letters their materials.
	/// </summary>
	/// <param name="materials">Gets the numbers of the materials.</param>
	public SceneTexts Finish(SceneMaterials materials)
	{
		if (found.Count == 0)
		{
			return SceneTexts.None;
		}

		// A picture with letters from a font file has its size when the last text has its letters. So everything with a place in it comes now.
		List<ViewerText> texts = [];
		List<TextDrawable> drawables = [];
		foreach (PlacedText placed in found)
		{
			ViewerText text = placed.Text;
			if (placed.Layout.Letters.Count > 0)
			{
				TextDrawable? drawable = null;
				try
				{
					drawable = CreateDrawable(placed, materials);
					text = drawable?.Text ?? text with { Problem = TextProblem.Unsupported };
				}
				catch (Exception ex)
				{
					text = Fail(text, ex);
				}
				if (drawable is not null)
				{
					drawables.Add(drawable);
				}
			}
			texts.Add(text);
		}
		if (damagedCount > 1)
		{
			Logger.Warning(LogCategory.General, $"The scene viewer could not read {damagedCount} texts. The first one is above.");
		}
		return new SceneTexts(texts, drawables);
	}

	private TextKind? GetKind(IComponent component)
	{
		if (component is ITextMesh)
		{
			return TextKind.OldWorld;
		}
		if (component is not IMonoBehaviour behaviour || !behaviour.TryGetScript(out IMonoScript? script))
		{
			return null;
		}
		if (!kinds.TryGetValue(script, out TextKind? kind))
		{
			kind = script switch
			{
				_ when script.IsType("TMPro", "TextMeshPro") => TextKind.World,
				_ when script.IsType("TMPro", "TextMeshProUGUI") => TextKind.Canvas,
				_ when script.IsType("UnityEngine.UI", "Text") => TextKind.OldCanvas,
				_ => null,
			};
			kinds.Add(script, kind);
		}
		return kind;
	}

	private PlacedText ReadOne(int index, IComponent component, TextKind kind)
	{
		bool isOnCanvas = kind is TextKind.Canvas or TextKind.OldCanvas;
		IRenderer? renderer = isOnCanvas ? null : walk.Components[index].OfType<IMeshRenderer>().FirstOrDefault();
		CanvasPlace place = isOnCanvas
			? canvases.Get(index)
			: new CanvasPlace(renderer is { Enabled_C25: true }, 1, renderer?.SortingLayer_C25 ?? 0, renderer?.SortingOrder_C25 ?? 0);
		bool isShown = walk.IsActive(index) && place is { IsShown: true, Alpha: > 0 } && component is not IMonoBehaviour { Enabled: 0 };
		ViewerText text = new(index, kind, "") { IsShown = isShown };
		try
		{
			return kind is TextKind.World or TextKind.Canvas
				? ReadModern(text, (IMonoBehaviour)component, renderer, place)
				: ReadOld(text, component, renderer, place);
		}
		catch (Exception ex)
		{
			return new PlacedText(Fail(text, ex), renderer, place, TextLayoutResult.Fail(TextProblem.Damaged), null, null);
		}
	}

	private PlacedText ReadModern(ViewerText text, IMonoBehaviour component, IRenderer? renderer, CanvasPlace place)
	{
		if (TextFields.TryRead(component) is not { } fields)
		{
			return Miss(text, TextProblem.Script);
		}
		TextOptions options = TextComponentReader.Read(fields, text.Kind, walk.Places[text.Object].Rect);
		IMonoBehaviour? asset = fields.GetAsset<IMonoBehaviour>("m_fontAsset");
		text = text with
		{
			Value = options.Value,
			Size = options.Size,
			Font = asset,
			IsShown = text.IsShown && options.Color.W > 0,
		};
		if (options.Value.Length == 0)
		{
			return Miss(text, TextProblem.None);
		}
		letterCount += Math.Min(options.Value.Length, TextLimits.LettersPerText + 1);
		if (letterCount > TextLimits.LettersPerScene)
		{
			return Miss(text, TextProblem.Limit);
		}
		if (TextComponentReader.IsUnsupported(fields))
		{
			return Miss(text, TextProblem.Unsupported);
		}
		if (text.Kind is TextKind.Canvas && layouts.IsCalculated(text.Object))
		{
			return Miss(text, TextProblem.Rectangle);
		}
		if (asset is null && !fields.HasPointer("m_fontAsset"))
		{
			asset = fonts.Defaults.Font;
			text = text with { Font = asset };
		}
		if (fonts.Get(asset) is not { } font)
		{
			return Miss(text, TextProblem.Font);
		}
		if ((options.NamedStyle != 0 || options.Value.Contains("<style", StringComparison.OrdinalIgnoreCase)) && fields.HasPointer("m_StyleSheet"))
		{
			if (fields.GetAsset<IMonoBehaviour>("m_StyleSheet") is not { } sheet)
			{
				return Miss(text, TextProblem.Unsupported);
			}
			options = options with { Styles = fonts.GetStyles(sheet) };
		}

		IMaterial? look = GetLook(fields.GetAsset<IMaterial>("m_sharedMaterial"), font);
		(float edge, float boldEdge) = GetEdges(look, font);
		if (boldEdge > 0 && fields.GetFlag("m_enableExtraPadding"))
		{
			edge = Math.Max(edge, font.Padding + 1 - boldEdge);
		}
		TextLayoutResult layout = TextLayout.Create(options with { Edge = edge, BoldEdge = boldEdge }, font, fonts);
		text = text with { Problem = layout.Problem, MissingLetters = layout.MissingLetters };
		return new PlacedText(text, renderer, place, layout, font, look)
		{
			// The old package gives the shader the color as it is, and in a linear game that is a brighter one. The new one and every canvas turn it into light first.
			HasRawColors = isLinear && text.Kind is TextKind.World && TextComponentReader.IsOldVersion(fields),
			HasRawLines = isLinear && text.Kind is TextKind.World,
		};

		PlacedText Miss(ViewerText text, TextProblem problem)
		{
			return new PlacedText(text with { Problem = problem }, renderer, place, TextLayoutResult.Fail(problem), null, null);
		}
	}

	/// <summary>
	/// Reads a text of the time before TextMesh Pro.
	/// </summary>
	private PlacedText ReadOld(ViewerText text, IComponent component, IRenderer? renderer, CanvasPlace place)
	{
		OldTextOptions options;
		// Without a font, the game shows nothing.
		bool hasNoFont = false;
		IFont? asset;
		IMaterial? look;
		if (component is ITextMesh mesh)
		{
			asset = mesh.FontP;
			options = OldTextReader.Read(mesh, asset);
			look = renderer?.Materials_C25P.FirstOrDefault() ?? asset?.DefaultMaterialP;
		}
		else if (TextFields.TryRead((IMonoBehaviour)component) is { } fields)
		{
			asset = fields.GetFields("m_FontData")?.GetAsset<IFont>("m_Font");
			hasNoFont = fields.GetFields("m_FontData")?.HasPointer("m_Font") is false;
			options = OldTextReader.Read(fields, walk.Places[text.Object].Rect, place.PixelsPerUnit);
			look = fields.GetAsset<IMaterial>("m_Material");
		}
		else
		{
			return new PlacedText(text with { Problem = TextProblem.Script }, renderer, place, TextLayoutResult.Fail(TextProblem.Script), null, null);
		}

		text = text with { Value = options.Value, Size = options.Size, Font = asset, IsShown = text.IsShown && options.Color.W > 0 };
		TextFont? font = null;
		TextLayoutResult layout;
		letterCount += Math.Min(options.Value.Length, TextLimits.LettersPerText + 1);
		if (string.IsNullOrWhiteSpace(options.Value) || asset is null && hasNoFont)
		{
			layout = TextLayoutResult.Fail(TextProblem.None);
		}
		else if (letterCount > TextLimits.LettersPerScene)
		{
			layout = TextLayoutResult.Fail(TextProblem.Limit);
		}
		else if (text.Kind is TextKind.OldCanvas && layouts.IsCalculated(text.Object))
		{
			layout = TextLayoutResult.Fail(TextProblem.Rectangle);
		}
		else
		{
			font = fonts.Get(asset);
			layout = font is null ? TextLayoutResult.Fail(TextProblem.Font) : OldTextLayout.Create(options, font);
			if (text.Kind is TextKind.OldCanvas)
			{
				int count = layout.Letters.Count;
				layout = TextEffects.Add(layout, walk.Components[text.Object], Math.Min(TextLimits.LettersWithCopies, TextLimits.LettersPerScene - letterCount + count));
				letterCount += Math.Max(layout.Letters.Count - count, 0);
			}
		}
		return new PlacedText(text with { Problem = layout.Problem, MissingLetters = layout.MissingLetters }, renderer, place, layout, font, look)
		{
			// A canvas turns the colors into light, and a mesh in the scene does not.
			HasRawColors = isLinear && text.Kind is TextKind.OldWorld,
		};
	}

	private (float Edge, float BoldEdge) GetEdges(IMaterial? look, TextFont font)
	{
		if (!edges.TryGetValue((look, font), out (float, float) result))
		{
			result = TextLookReader.GetEdges(look, font);
			edges.Add((look, font), result);
		}
		return result;
	}

	/// <summary>
	/// The material of a text, or the one of its font when the text has the material of another font.
	/// </summary>
	private IMaterial? GetLook(IMaterial? material, TextFont font)
	{
		if (material is null || font.Atlas is null)
		{
			return font.Material;
		}
		if (!matches.TryGetValue((material, font), out bool isRight))
		{
			isRight = ReferenceEquals(new MaterialProperties(material).GetTexture("_MainTex"), font.Atlas);
			matches.Add((material, font), isRight);
		}
		return isRight ? material : font.Material;
	}

	/// <summary>
	/// Finds the colors that become these ones when somebody turns them into light.
	/// </summary>
	private static TextColors ToStored(TextColors colors)
	{
		return new TextColors(
			StoredColor.FromLight(colors.BottomLeft),
			StoredColor.FromLight(colors.TopLeft),
			StoredColor.FromLight(colors.TopRight),
			StoredColor.FromLight(colors.BottomRight));
	}

	/// <returns>Null when nobody knows what the pixels of the font are.</returns>
	private TextDrawable? CreateDrawable(PlacedText placed, SceneMaterials materials)
	{
		IReadOnlyList<TextPart> parts = placed.Layout.Parts;
		int[] partMaterials = new int[parts.Count];
		for (int i = 0; i < partMaterials.Length; i++)
		{
			if (GetMaterial(placed, parts[i], materials) is not { } material)
			{
				return null;
			}
			partMaterials[i] = material;
		}

		TextLetter[] letters = placed.Layout.Letters.Select(letter =>
		{
			Vector2 size = parts[letter.Part].Page.Size;
			return letter with
			{
				Picture = letter.Picture / new Vector4(size, size.X, size.Y),
				Colors = placed.HasRawColors || letter.Index < 0 && placed.HasRawLines ? ToStored(letter.Colors) : letter.Colors,
			};
		}).ToArray();
		TextGeometry geometry = new(walk.Objects[placed.Text.Object].Name.String, letters, parts.Count);
		return new TextDrawable(
			placed.Text,
			placed.Renderer,
			geometry,
			RendererParts.Create(Enumerable.Range(0, partMaterials.Length).ToArray(), partMaterials),
			placed.Place.Alpha,
			placed.Place.SortingLayer,
			placed.Place.SortingOrder);
	}

	/// <summary>
	/// Gets the number of the material for a part. Thousands of texts have the same one.
	/// </summary>
	private int? GetMaterial(PlacedText placed, TextPart part, SceneMaterials materials)
	{
		(IMaterial?, TextFont, TextPart) key = (placed.Look, placed.Font!, part);
		if (!numbers.TryGetValue(key, out int? number))
		{
			number = CreateMaterial(placed, part) is { } material ? materials.GetTextMaterial(material) : null;
			numbers.Add(key, number);
		}
		return number;
	}

	private TextMaterial? CreateMaterial(PlacedText placed, TextPart part)
	{
		IMaterial? look = placed.Look;
		IMaterial? own = part.Font == placed.Font ? look : part.Font.Material;
		if (part.Font != placed.Font && !(fonts.Defaults.KeepsLook && IsDistance(look, placed.Font!) && IsDistance(own, part.Font)))
		{
			look = own;
		}
		return TextLookReader.GetPicture(look, part.Font, part.Page) is { } picture ? new TextMaterial(look, own, part.Page, picture, part.Font.Padding, part.Font.HasHardPixels) : null;

		bool IsDistance(IMaterial? material, TextFont font)
		{
			return TextLookReader.GetPicture(material, font, part.Page) is TextPicture.Distance;
		}
	}

	private ViewerText Fail(ViewerText text, Exception ex)
	{
		if (damagedCount++ == 0)
		{
			Logger.Warning(LogCategory.General, $"The scene viewer could not read the text of '{walk.Objects[text.Object].Name}'. {ex.Message}");
		}
		return text with { Problem = TextProblem.Damaged };
	}

	/// <summary>
	/// A text with its letters, before the sizes of all pictures are known.
	/// </summary>
	private sealed record class PlacedText(ViewerText Text, IRenderer? Renderer, CanvasPlace Place, TextLayoutResult Layout, TextFont? Font, IMaterial? Look)
	{
		/// <summary>
		/// Whether the shader takes the colors of the letters as light.
		/// </summary>
		public bool HasRawColors { get; init; }

		/// <summary>
		/// Whether it does this for the lines below letters. The new version forgets to turn their colors into light, so they are brighter than
		/// the letters.
		/// </summary>
		public bool HasRawLines { get; init; }
	}
}
