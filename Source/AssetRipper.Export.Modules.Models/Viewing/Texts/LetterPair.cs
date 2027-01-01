using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// How a font moves two letters when one follows the other, in pixels at the size in which the font has its letters.
/// </summary>
/// <param name="First">How the first letter moves.</param>
/// <param name="FirstAdvance">How much farther away the next letter is after the first one.</param>
/// <param name="Second">How the second letter moves.</param>
/// <param name="SecondAdvance">How much farther away the next letter is after the second one.</param>
internal readonly record struct LetterPair(Vector2 First, float FirstAdvance, Vector2 Second, float SecondAdvance);
