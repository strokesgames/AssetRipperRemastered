using AssetRipper.SourceGenerated.Classes.ClassID_114;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// What the settings of TextMesh Pro say for all texts of a game.
/// </summary>
internal sealed class TextDefaults
{
	/// <summary>
	/// The font for a text that has none, and the last one that is searched for a letter.
	/// </summary>
	public IMonoBehaviour? Font { get; init; }

	/// <summary>
	/// The fonts that stand in for all others. Null is one that is not in the loaded files.
	/// </summary>
	public IReadOnlyList<IMonoBehaviour?> Fallbacks { get; init; } = [];

	/// <summary>
	/// Whether a letter of another font looks like the material of the text, and not like the one of its font.
	/// </summary>
	public bool KeepsLook { get; init; } = true;

	/// <summary>
	/// The styles for all texts. A text can have an own sheet, and its styles come first.
	/// </summary>
	public TextStyleSheet Styles { get; init; } = new();

	/// <summary>
	/// Reads the settings.
	/// </summary>
	public static TextDefaults Read(TextFields fields)
	{
		return new TextDefaults()
		{
			Font = fields.GetAsset<IMonoBehaviour>("m_defaultFontAsset"),
			Fallbacks = fields.GetNamedAssets<IMonoBehaviour>("m_fallbackFontAssets"),
			KeepsLook = fields.GetFlag("m_matchMaterialPreset", true),
			Styles = fields.GetAsset<IMonoBehaviour>("m_defaultStyleSheet") is { } sheet ? TextStyleSheet.Read(sheet) : new(),
		};
	}
}
