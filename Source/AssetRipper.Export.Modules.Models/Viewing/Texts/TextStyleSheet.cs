using AssetRipper.SourceGenerated.Classes.ClassID_114;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The styles that a style sheet gives a name. A style stands for the tags at its start and at its end.
/// </summary>
internal sealed class TextStyleSheet
{
	private readonly Dictionary<string, (string Opening, string Closing)> names = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<int, (string Opening, string Closing)> numbers = [];

	/// <summary>
	/// Reads a style sheet. The result is empty when its fields cannot be read.
	/// </summary>
	public static TextStyleSheet Read(IMonoBehaviour sheet)
	{
		TextStyleSheet result = new();
		if (TextFields.TryRead(sheet) is { } fields)
		{
			foreach (TextFields style in fields.GetList("m_StyleList"))
			{
				result.Add(style.GetText("m_Name"), style.GetInteger("m_HashCode"), style.GetText("m_OpeningDefinition"), style.GetText("m_ClosingDefinition"));
			}
		}
		return result;
	}

	/// <summary>
	/// Adds a style. The first one with a name counts.
	/// </summary>
	/// <param name="name">The name in the tag.</param>
	/// <param name="number">The number that a text has when the style is for all of it.</param>
	/// <param name="opening">The tags at its start.</param>
	/// <param name="closing">The tags at its end.</param>
	public void Add(string name, int number, string opening, string closing)
	{
		names.TryAdd(name, (opening, closing));
		numbers.TryAdd(number, (opening, closing));
	}

	/// <summary>
	/// Finds the style that a tag names.
	/// </summary>
	public (string Opening, string Closing)? Find(string name)
	{
		return names.TryGetValue(name, out (string, string) style) ? style : null;
	}

	/// <summary>
	/// Finds the style of a whole text.
	/// </summary>
	public (string Opening, string Closing)? Find(int number)
	{
		return numbers.TryGetValue(number, out (string, string) style) ? style : null;
	}
}
