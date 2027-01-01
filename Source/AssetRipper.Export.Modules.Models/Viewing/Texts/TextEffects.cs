using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The components <c>Shadow</c> and <c>Outline</c>, which draw a <c>Text</c> again behind itself.
/// </summary>
/// <remarks>
/// A shadow is one copy of the letters and an outline is four of them. Each component copies everything that is there already, also the copies of the
/// ones before it. The texts of TextMesh Pro do not listen to them.
/// </remarks>
internal static class TextEffects
{
	/// <summary>
	/// The game does not move a copy farther than this.
	/// </summary>
	private const float LargestDistance = 600;

	/// <summary>
	/// Adds the copies.
	/// </summary>
	/// <param name="layout">The letters.</param>
	/// <param name="components">The components of the object in their order.</param>
	/// <param name="limit">The most letters for the result.</param>
	public static TextLayoutResult Add(TextLayoutResult layout, IEnumerable<IComponent> components, int limit)
	{
		if (layout.Letters.Count == 0)
		{
			return layout;
		}
		IReadOnlyList<TextLetter> letters = layout.Letters;
		foreach (IMonoBehaviour component in components.OfType<IMonoBehaviour>())
		{
			if (component.Enabled == 0 || !component.TryGetScript(out IMonoScript? script))
			{
				continue;
			}
			bool isOutline = script.IsType("UnityEngine.UI", "Outline");
			if (!isOutline && !script.IsType("UnityEngine.UI", "Shadow"))
			{
				continue;
			}
			if (TextFields.TryRead(component) is not { } fields)
			{
				return TextLayoutResult.Fail(TextProblem.Script);
			}
			Vector4 offset = Vector4.Clamp(fields.GetVector("m_EffectDistance"), new Vector4(-LargestDistance), new Vector4(LargestDistance));
			(float x, float y) = (offset.X, offset.Y);
			Vector2[] moves = isOutline ? [new(x, y), new(x, -y), new(-x, y), new(-x, -y)] : [new(x, y)];
			if ((long)letters.Count * (moves.Length + 1) > limit)
			{
				return TextLayoutResult.Fail(TextProblem.Limit);
			}
			Vector4 color = fields.GetColor("m_EffectColor", new Vector4(0, 0, 0, 0.5f));
			bool keepsAlpha = fields.GetFlag("m_UseGraphicAlpha", true);
			IReadOnlyList<TextLetter> originals = letters;
			letters = [.. moves.SelectMany(move => originals.Select(letter => Copy(letter, move, color, keepsAlpha))), .. originals];
		}
		return layout with { Letters = letters };
	}

	private static TextLetter Copy(TextLetter letter, Vector2 move, Vector4 color, bool keepsAlpha)
	{
		Vector3 offset = new(move, 0);
		return letter with
		{
			BottomLeft = letter.BottomLeft + offset,
			TopLeft = letter.TopLeft + offset,
			TopRight = letter.TopRight + offset,
			BottomRight = letter.BottomRight + offset,
			Colors = new TextColors(GetColor(letter.Colors.BottomLeft), GetColor(letter.Colors.TopLeft), GetColor(letter.Colors.TopRight), GetColor(letter.Colors.BottomRight)),
		};

		Vector4 GetColor(Vector4 own)
		{
			return keepsAlpha ? color with { W = color.W * own.W } : color;
		}
	}
}
