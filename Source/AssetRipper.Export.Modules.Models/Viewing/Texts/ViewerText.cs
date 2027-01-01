using AssetRipper.Assets;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// One text of a scene, whether it is in the picture or not.
/// </summary>
/// <remarks>
/// It has what the details of the object say about it. All of it is from the files. A game often writes its texts while it runs, so this
/// can be an example or nothing.
/// </remarks>
/// <param name="Object">The number of its object.</param>
/// <param name="Kind">The component that shows it.</param>
/// <param name="Value">The characters as they are in the file, with the tags. Empty when they cannot be read.</param>
public sealed record class ViewerText(int Object, TextKind Kind, string Value)
{
	/// <summary>
	/// Why it is not in the picture. This only says something when the game shows it, see <see cref="IsShown"/>.
	/// </summary>
	public TextProblem Problem { get; init; }

	/// <summary>
	/// The characters that the fonts do not have, each one once, for <see cref="TextProblem.Letters"/>.
	/// </summary>
	public string MissingLetters { get; init; } = "";

	/// <summary>
	/// Whether the game shows it: the object, its component and its renderer or canvas are on, and it is not completely clear.
	/// </summary>
	public bool IsShown { get; init; }

	/// <summary>
	/// The font asset or font, or null when it is not in the loaded files.
	/// </summary>
	public IUnityObjectBase? Font { get; init; }

	/// <summary>
	/// The size of the letters as the component has it. With automatic size, it is the last one that the editor found.
	/// </summary>
	public float Size { get; init; }
}
