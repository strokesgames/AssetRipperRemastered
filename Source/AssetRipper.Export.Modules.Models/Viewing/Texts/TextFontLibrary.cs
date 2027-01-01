using AssetRipper.Assets.Bundles;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Extensions;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The fonts of a game. Each one is read once, and only when a text needs it.
/// </summary>
/// <param name="game">All files of the game, for the settings of TextMesh Pro. Nobody looks into them before a letter is missing.</param>
internal sealed class TextFontLibrary(Bundle? game)
{
	/// <summary>
	/// The settings of each game that is open. Looking for them goes through all of its assets.
	/// </summary>
	private static readonly ConditionalWeakTable<Bundle, StrongBox<IMonoBehaviour?>> Settings = new();

	private readonly Dictionary<IMonoBehaviour, TextFont?> fonts = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<IFont, TextFont?> unityFonts = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<(TextFont Font, int Character), (TextProblem Problem, FoundLetter Letter)> found = [];
	private readonly Dictionary<IMonoBehaviour, TextStyleSheet> styles = new(ReferenceEqualityComparer.Instance);
	private TextDefaults? defaults;
	private int stepCount;

	/// <summary>
	/// What the game uses for texts that do not say it themselves.
	/// </summary>
	public TextDefaults Defaults => defaults ??= ReadDefaults();

	/// <summary>
	/// Gets a font.
	/// </summary>
	/// <returns>Null when there is none, or it cannot be read.</returns>
	public TextFont? Get(IMonoBehaviour? asset)
	{
		if (asset is null)
		{
			return null;
		}
		if (!fonts.TryGetValue(asset, out TextFont? font))
		{
			font = TextFontReader.TryRead(asset);
			fonts.Add(asset, font);
		}
		return font;
	}

	/// <summary>
	/// Gets a font of Unity itself.
	/// </summary>
	/// <returns>Null when there is none, or it cannot be read.</returns>
	public TextFont? Get(IFont? asset)
	{
		if (asset is null)
		{
			return null;
		}
		if (!unityFonts.TryGetValue(asset, out TextFont? font))
		{
			font = UnityFontReader.TryRead(asset);
			unityFonts.Add(asset, font);
		}
		return font;
	}

	/// <summary>
	/// Gets the own style sheet of a text.
	/// </summary>
	public TextStyleSheet GetStyles(IMonoBehaviour asset)
	{
		if (!styles.TryGetValue(asset, out TextStyleSheet? sheet))
		{
			sheet = TextStyleSheet.Read(asset);
			styles.Add(asset, sheet);
		}
		return sheet;
	}

	/// <summary>
	/// Looks for a letter like the game does: in the font and its font file, in each font that stands in for it, and at the end in the
	/// fonts of the settings.
	/// </summary>
	/// <remarks>
	/// The search ends at the first place where nobody can know whether the letter is there. A font after it could have the
	/// letter as well, but it would look different.
	/// </remarks>
	/// <param name="font">The font.</param>
	/// <param name="character">The Unicode number.</param>
	/// <param name="letter">The letter.</param>
	/// <returns><see cref="TextProblem.None"/> when it was found.</returns>
	public TextProblem Find(TextFont font, int character, out FoundLetter letter)
	{
		if (!found.TryGetValue((font, character), out (TextProblem Problem, FoundLetter Letter) result))
		{
			result.Problem = Search(font, character, out result.Letter);
			found.Add((font, character), result);
		}
		letter = result.Letter;
		return result.Problem;
	}

	/// <summary>
	/// Looks for a letter in the font for bold or italic text.
	/// </summary>
	/// <returns>False when there is no such font, or it does not have the letter.</returns>
	public bool TryFindTypeface(TextFont font, int character, bool isBold, bool isItalic, out FoundLetter letter)
	{
		IMonoBehaviour? asset = (isBold, isItalic) switch
		{
			(true, true) => font.Typefaces.BoldItalic,
			(true, false) => font.Typefaces.Bold,
			(false, true) => font.Typefaces.Italic,
			_ => null,
		};
		letter = default;
		return Get(asset) is { } typeface && typeface.Find(character, out letter) is TextProblem.None;
	}

	private TextProblem Search(TextFont font, int character, out FoundLetter letter)
	{
		HashSet<TextFont> visited = [];
		stepCount = 0;
		TextProblem problem = SearchFontAndFallbacks(font, character, visited, out letter);
		if (problem is not TextProblem.Letters)
		{
			return problem;
		}
		foreach (IMonoBehaviour? asset in Defaults.Fallbacks)
		{
			problem = SearchAsset(asset, character, visited, out letter);
			if (problem is not TextProblem.Letters)
			{
				return problem;
			}
		}
		return Defaults.Font is { } defaultFont ? SearchAsset(defaultFont, character, visited, out letter) : TextProblem.Letters;
	}

	private TextProblem SearchAsset(IMonoBehaviour? asset, int character, HashSet<TextFont> visited, out FoundLetter letter)
	{
		letter = default;
		if (++stepCount > TextLimits.StepsPerLetter)
		{
			return TextProblem.Limit;
		}
		// Nobody knows what is in a font that cannot be read or found.
		return Get(asset) is { } font ? SearchFontAndFallbacks(font, character, visited, out letter) : TextProblem.Font;
	}

	private TextProblem SearchFontAndFallbacks(TextFont font, int character, HashSet<TextFont> visited, out FoundLetter letter)
	{
		letter = default;
		if (visited.Count >= TextLimits.FontsPerText || !visited.Add(font))
		{
			return TextProblem.Letters;
		}
		TextProblem problem = font.Find(character, out letter);
		if (problem is not TextProblem.Letters)
		{
			return problem;
		}
		foreach (IMonoBehaviour? asset in font.Fallbacks)
		{
			problem = SearchAsset(asset, character, visited, out letter);
			if (problem is not TextProblem.Letters)
			{
				return problem;
			}
		}
		return TextProblem.Letters;
	}

	private static IMonoBehaviour? FindSettings(Bundle game)
	{
		return game.FetchAssets().OfType<IMonoBehaviour>().FirstOrDefault(static asset => asset.TryGetScript(out IMonoScript? script) && script.IsType("TMPro", "TMP_Settings"));
	}

	private TextDefaults ReadDefaults()
	{
		IMonoBehaviour? settings = game is null ? null : Settings.GetValue(game, static game => new StrongBox<IMonoBehaviour?>(FindSettings(game))).Value;
		return settings is not null && TextFields.TryRead(settings) is { } fields ? TextDefaults.Read(fields) : new TextDefaults();
	}
}
