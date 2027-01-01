using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The lines below and through the letters, and the colored bars over them. All of them are made from the picture of the underscore.
/// </summary>
/// <remarks>
/// The game only looks for the underscore in the font of the text. Without it, the letters have no lines, also when another font has one.
/// </remarks>
/// <param name="font">The font of the text.</param>
/// <param name="parts">The pictures of the text.</param>
/// <param name="letters">Gets the lines.</param>
internal sealed class TextLines(TextFont font, NumberedList<TextPart> parts, List<TextLetter> letters)
{
	private const int Underscore = '_';

	/// <summary>
	/// The pixels at the ends and sides of a line that it needs for a soft edge.
	/// </summary>
	private const float SoftEdge = 1.25f;

	private static readonly LetterStyles[] Kinds = [LetterStyles.Highlight, LetterStyles.Underline, LetterStyles.Strikethrough];

	private readonly Run?[] runs = new Run?[3];

	/// <summary>
	/// Why the lines cannot be drawn, or <see cref="TextProblem.None"/>.
	/// </summary>
	public TextProblem Problem { get; private set; }

	/// <summary>
	/// Adds a letter that can have a line.
	/// </summary>
	/// <param name="style">The style of the letter.</param>
	/// <param name="face">Its font.</param>
	/// <param name="scale">What turns a pixel of its font into the space of the object.</param>
	/// <param name="left">The left side of its picture.</param>
	/// <param name="right">The right side of its picture.</param>
	/// <param name="baseline">The height of its line.</param>
	/// <param name="ascent">How far its line reaches up.</param>
	/// <param name="descent">How far its line reaches down, below 0.</param>
	public void Add(LetterStyle style, FontFace face, float scale, float left, float right, float baseline, float ascent, float descent)
	{
		for (int i = 0; i < Kinds.Length; i++)
		{
			Vector4? color = !style.Has(Kinds[i])
				? null
				: Kinds[i] switch
				{
					LetterStyles.Underline => style.UnderlineColor ?? style.Color,
					LetterStyles.Strikethrough => style.StrikethroughColor ?? style.Color,
					_ => style.MarkColor,
				};
			// A line through the letters keeps the color of its start.
			if (runs[i] is { } run && (color is null || run.Color != color && Kinds[i] is not LetterStyles.Strikethrough))
			{
				Finish(i);
			}
			if (color is { } known)
			{
				runs[i] = runs[i] is { } open
					? open with { Right = right, Scale = Math.Max(open.Scale, scale) }
					: new Run(known, face, scale, left, right, baseline, ascent, descent);
			}
		}
	}

	/// <summary>
	/// Ends all lines, because the next letter is in another line of the text.
	/// </summary>
	public void EndLine()
	{
		for (int i = 0; i < Kinds.Length; i++)
		{
			Finish(i);
		}
	}

	private void Finish(int kind)
	{
		if (runs[kind] is not { } run)
		{
			return;
		}
		runs[kind] = null;
		TextProblem problem = font.Find(Underscore, out FoundLetter underscore);
		if (problem is not TextProblem.None || underscore.Page is null)
		{
			Problem = problem is TextProblem.None or TextProblem.Letters ? Problem : problem;
			return;
		}

		FontLetter letter = underscore.Letter;
		Vector2 size = underscore.PictureSize;
		int part = parts.GetNumber(new TextPart(underscore.Font, underscore.Page));
		if (Kinds[kind] is LetterStyles.Highlight)
		{
			// The bar is one color, so all of it comes from the middle of the picture.
			Vector2 middle = new Vector2(letter.X, letter.Y) + size / 2;
			AddPiece(run.Left, run.Right, run.Baseline + run.Descent, run.Baseline + run.Ascent, new Vector4(middle - Vector2.One, middle.X + 1, middle.Y + 1));
			return;
		}

		(float offset, float thickness) = Kinds[kind] is LetterStyles.Underline
			? (run.Face.UnderlineOffset, run.Face.UnderlineThickness)
			: (run.Face.StrikethroughOffset, run.Face.StrikethroughThickness);
		float top = run.Baseline + (offset + SoftEdge) * run.Scale;
		float bottom = run.Baseline + (offset - thickness - SoftEdge) * run.Scale;
		float end = Math.Min(letter.Width / 2 * run.Scale, (run.Right - run.Left) / 2);
		(float low, float high) = (letter.Y - SoftEdge, letter.Y + size.Y + SoftEdge);
		float center = letter.X - SoftEdge + size.X / 2;
		float otherCenter = letter.X + SoftEdge + size.X / 2;
		// Both ends keep their shape, and the middle gets longer.
		AddPiece(run.Left, run.Left + end, bottom, top, new Vector4(letter.X - SoftEdge, low, center, high));
		AddPiece(run.Left + end, run.Right - end, bottom, top, new Vector4(center, low, center, high));
		AddPiece(run.Right - end, run.Right, bottom, top, new Vector4(otherCenter, low, letter.X + size.X + SoftEdge, high));

		void AddPiece(float left, float right, float bottom, float top, Vector4 picture)
		{
			letters.Add(new TextLetter(-1, part, new(left, bottom, 0), new(left, top, 0), new(right, top, 0), new(right, bottom, 0), picture, new TextColors(run.Color, run.Color, run.Color, run.Color), false));
		}
	}

	/// <summary>
	/// A line that is not at its end yet.
	/// </summary>
	private sealed record class Run(Vector4 Color, FontFace Face, float Scale, float Left, float Right, float Baseline, float Ascent, float Descent);
}
