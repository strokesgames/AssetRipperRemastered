using AssetRipper.SourceGenerated.Classes.ClassID_102;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Reads the text components from the time before TextMesh Pro.
/// </summary>
internal static class OldTextReader
{
	/// <summary>
	/// The size of a pixel of a text in the scene whose letters have the size 1.
	/// </summary>
	private const float ScenePixel = 0.1f;

	private const int BoldStyle = 1;
	private const int ItalicStyle = 2;

	/// <summary>
	/// Reads a <c>Text</c> of a canvas.
	/// </summary>
	/// <param name="fields">The fields of the component.</param>
	/// <param name="rect">The rectangle of its object.</param>
	/// <param name="pixelsPerUnit">How many pixels the game makes for one unit of the canvas.</param>
	public static OldTextOptions Read(TextFields fields, RectPlace rect, float pixelsPerUnit)
	{
		TextFields data = fields.GetFields("m_FontData") ?? fields;
		int style = data.GetInteger("m_FontStyle");
		Vector2 anchor = GetAnchor(data.GetInteger("m_Alignment"));
		return new OldTextOptions()
		{
			Value = fields.GetText("m_Text"),
			Size = Math.Clamp(data.GetInteger("m_FontSize", 14), 1, 1000),
			PixelsPerUnit = pixelsPerUnit,
			Rect = rect,
			IsBold = (style & BoldStyle) != 0,
			IsItalic = (style & ItalicStyle) != 0,
			Anchor = anchor,
			LineAnchor = anchor.X,
			LineSpacing = data.GetNumber("m_LineSpacing", 1),
			Wraps = data.GetInteger("m_HorizontalOverflow") == 0,
			CutsLines = data.GetInteger("m_VerticalOverflow") == 0,
			IsRich = data.GetFlag("m_RichText", true),
			Color = fields.GetColor("m_Color", Vector4.One),
			HasWholePixels = true,
			BestFit = data.GetFlag("m_BestFit") ? (data.GetInteger("m_MinSize", 1), data.GetInteger("m_MaxSize", 40)) : null,
		};
	}

	/// <summary>
	/// Reads a <c>TextMesh</c>.
	/// </summary>
	/// <param name="mesh">The component.</param>
	/// <param name="font">Its font, which gives a text without a size its own one.</param>
	public static OldTextOptions Read(ITextMesh mesh, IFont? font)
	{
		Vector2 anchor = GetAnchor(mesh.Anchor);
		int size = mesh.FontSize > 0 ? mesh.FontSize : ShaderState.ToInt32(font?.FontSize ?? 0);
		return new OldTextOptions()
		{
			Value = mesh.Text.String,
			Size = Math.Clamp(size, 1, 1000),
			PixelSize = ViewerFormat.Finite(mesh.CharacterSize) * ScenePixel,
			IsBold = (mesh.FontStyle & BoldStyle) != 0,
			IsItalic = (mesh.FontStyle & ItalicStyle) != 0,
			Anchor = anchor,
			LineAnchor = Math.Clamp((int)mesh.Alignment, 0, 2) / 2f,
			LineSpacing = ViewerFormat.Finite(mesh.LineSpacing),
			IsRich = mesh.RichText,
			Color = mesh.Color is { } color ? GetColor(color.Rgba) : Vector4.One,
			Depth = ViewerFormat.Finite(mesh.OffsetZ),
			TabSize = ViewerFormat.Finite(mesh.TabSize),
		};
	}

	/// <summary>
	/// The nine anchors go from left to right, and then from top to bottom.
	/// </summary>
	private static Vector2 GetAnchor(int number)
	{
		number = Math.Clamp(number, 0, 8);
		return new Vector2(number % 3, number / 3) / 2;
	}

	private static Vector4 GetColor(uint rgba)
	{
		return new Vector4(rgba & 0xFF, rgba >> 8 & 0xFF, rgba >> 16 & 0xFF, rgba >> 24) / byte.MaxValue;
	}
}
