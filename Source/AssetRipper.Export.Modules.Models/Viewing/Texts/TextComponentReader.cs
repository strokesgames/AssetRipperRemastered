using AssetRipper.SourceGenerated.Classes.ClassID_114;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Reads the components of TextMesh Pro.
/// </summary>
internal static class TextComponentReader
{
	/// <summary>
	/// How much smaller a text is that stands in the scene, so that sizes are the same numbers as on a canvas.
	/// </summary>
	private const float WorldScale = 0.1f;

	/// <summary>
	/// The value of the old field for the alignment after its two halves have their own ones.
	/// </summary>
	private const int NoAlignment = 0xFFFF;

	/// <summary>
	/// The field that took the place of a switch in the newer version.
	/// </summary>
	private const string WrappingMode = "m_TextWrappingMode";

	/// <summary>
	/// The number of the style that changes nothing.
	/// </summary>
	private const int NormalStyle = -1183493901;

	private const int LinesWrap = 1;
	private const int LinesWrapAndKeepSpaces = 2;
	private const int LinesKeepSpaces = 3;

	/// <summary>
	/// The name of the font feature for kerning as a number: the four letters kern.
	/// </summary>
	private const int KerningFeature = 'k' << 24 | 'e' << 16 | 'r' << 8 | 'n';

	/// <summary>
	/// Reads everything that the layout needs.
	/// </summary>
	/// <param name="fields">The fields of the component.</param>
	/// <param name="kind">The component.</param>
	/// <param name="rect">The rectangle of its object.</param>
	public static TextOptions Read(TextFields fields, TextKind kind, RectPlace rect)
	{
		(HorizontalAlignment horizontal, VerticalAlignment vertical) = ReadAlignment(fields);
		return new TextOptions()
		{
			Value = fields.GetText("m_text"),
			Size = fields.GetNumber("m_fontSize", 36),
			AutomaticSize = fields.GetFlag("m_enableAutoSizing") ? (fields.GetNumber("m_fontSizeMin"), fields.GetNumber("m_fontSizeMax")) : null,
			UnitScale = kind is TextKind.Canvas || fields.GetFlag("m_isOrthographic") ? 1 : WorldScale,
			Rect = rect,
			Margin = fields.GetVector("m_margin"),
			Style = (LetterStyles)fields.GetInteger("m_fontStyle"),
			NamedStyle = fields.GetInteger("m_TextStyleHashCode") is not NormalStyle and int style ? style : 0,
			Horizontal = horizontal,
			Vertical = vertical,
			LetterSpacing = fields.GetNumber("m_characterSpacing"),
			WordSpacing = fields.GetNumber("m_wordSpacing"),
			LineSpacing = fields.GetNumber("m_lineSpacing"),
			ParagraphSpacing = fields.GetNumber("m_paragraphSpacing"),
			Wraps = fields.Has(WrappingMode)
				? fields.GetInteger(WrappingMode) is LinesWrap or LinesWrapAndKeepSpaces
				: fields.GetFlag("m_enableWordWrapping"),
			KeepsSpaces = fields.GetInteger(WrappingMode) is LinesKeepSpaces,
			JustifiedLetters = fields.GetNumber("m_wordWrappingRatios", 0.4f),
			Overflow = (TextOverflow)fields.GetInteger("m_overflowMode"),
			Page = fields.GetInteger("m_pageToDisplay", 1),
			HasKerning = HasKerning(fields),
			IsRich = fields.GetFlag("m_isRichText", true),
			HasEscapes = fields.GetFlag("m_parseCtrlCharacters", true),
			Color = fields.GetColor("m_fontColor", Vector4.One),
			Gradient = ReadGradient(fields),
			IgnoresColorTags = fields.GetFlag("m_overrideHtmlColors"),
			LeansAroundCapitals = !IsOldVersion(fields),
			HasNewTags = !IsOldVersion(fields),
		};
	}

	/// <summary>
	/// Whether a component comes from the package before TextMesh Pro became a part of Unity's user interface.
	/// </summary>
	public static bool IsOldVersion(TextFields fields)
	{
		return !fields.Has(WrappingMode);
	}

	/// <summary>
	/// Whether a text uses something that the layout does not know, so that it would look finished and be wrong.
	/// </summary>
	public static bool IsUnsupported(TextFields fields)
	{
		// The game writes the rest of another text into this one.
		return fields.HasPointer("parentLinkedComponent")
			// It makes the letters or lines narrower to fit, and does not save how much.
			|| fields.GetFlag("m_enableAutoSizing") && (fields.GetNumber("m_charWidthMaxAdj") != 0 || fields.GetNumber("m_lineSpacingMax") != 0)
			|| fields.GetNumber("m_characterHorizontalScale", 1) != 1
			|| fields.GetFlag("m_isRightToLeft") && fields.GetText("m_text").AsSpan().Trim().Length > 0
			|| (TextOverflow)fields.GetInteger("m_overflowMode") is TextOverflow.Linked && fields.HasPointer("m_linkedTextComponent");
	}

	private static (HorizontalAlignment Horizontal, VerticalAlignment Vertical) ReadAlignment(TextFields fields)
	{
		int old = fields.GetInteger("m_textAlignment", NoAlignment);
		// Texts from an older version keep the old field until somebody opens them in the editor.
		return old is not (NoAlignment or 0)
			? ((HorizontalAlignment)(old & 0xFF), (VerticalAlignment)(old & 0xFF00))
			: ((HorizontalAlignment)fields.GetInteger("m_HorizontalAlignment", (int)HorizontalAlignment.Left), (VerticalAlignment)fields.GetInteger("m_VerticalAlignment", (int)VerticalAlignment.Top));
	}

	private static bool HasKerning(TextFields fields)
	{
		IReadOnlyList<int> features = fields.GetIntegers("m_ActiveFontFeatures");
		// A list with only a 0 is one that nobody has set, and the old field still counts.
		return features is [] or [0] ? fields.GetFlag("m_enableKerning", true) : features.Contains(KerningFeature);
	}

	private static TextColors? ReadGradient(TextFields fields)
	{
		if (!fields.GetFlag("m_enableVertexGradient"))
		{
			return null;
		}
		TextFields? colors = fields.GetAsset<IMonoBehaviour>("m_fontColorGradientPreset") is { } preset ? TextFields.TryRead(preset) : fields.GetFields("m_fontColorGradient");
		return colors is { } corners
			? new TextColors(
				corners.GetColor("bottomLeft", Vector4.One),
				corners.GetColor("topLeft", Vector4.One),
				corners.GetColor("topRight", Vector4.One),
				corners.GetColor("bottomRight", Vector4.One))
			: null;
	}
}
