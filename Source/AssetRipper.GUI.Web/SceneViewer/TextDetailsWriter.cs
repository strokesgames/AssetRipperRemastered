using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Writes what the panel says about the text of an object.
/// </summary>
/// <remarks>
/// The property <c>text</c> is null for an object without one. Else it has <c>value</c> (the characters in the file, cut like the fields),
/// <c>why</c> (the name of the reason when the picture does not have it, or null), <c>letters</c> (the ones that the font does not have),
/// <c>font</c> (a link, or null) and <c>size</c>.
/// </remarks>
internal static class TextDetailsWriter
{
	/// <summary>
	/// The most letters that are listed. More of them say nothing new.
	/// </summary>
	private const int MaxLetters = 100;

	/// <summary>
	/// The page shows the whole string of every text that it draws. Longer ones are not drawn.
	/// </summary>
	internal const int MaxText = 20_000;

	/// <summary>
	/// Finds the text of an object. When it has more than one, it is the one that the game shows.
	/// </summary>
	public static ViewerText? Find(ViewerScene scene, int index)
	{
		return scene.Texts.Where(text => text.Object == index).OrderByDescending(static text => text.IsShown).FirstOrDefault();
	}

	/// <summary>
	/// Writes the property.
	/// </summary>
	/// <param name="writer">The answer.</param>
	/// <param name="links">Writes the link to the font.</param>
	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	public static void Write(Utf8JsonWriter writer, AssetLinks links, ViewerScene scene, int index)
	{
		if (Find(scene, index) is not { } text)
		{
			writer.WriteNull("text"u8);
			return;
		}

		writer.WriteStartObject("text"u8);
		writer.WriteString("value"u8, AssetLinks.Shorten(text.Value, MaxText));
		writer.WriteString("why"u8, TextProblems.GetName(text.Problem));
		writer.WriteString("letters"u8, AssetLinks.Shorten(text.MissingLetters, MaxLetters));
		if (text.Font is { } font)
		{
			writer.WritePropertyName("font"u8);
			links.Write(writer, font);
		}
		else
		{
			writer.WriteNull("font"u8);
		}
		writer.WriteNumber("size"u8, ViewerFormat.Finite(text.Size));
		writer.WriteEndObject();
	}
}
