namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Takes apart the first argument of <see cref="string.Format(string, object)"/>.
/// </summary>
internal static class FormatString
{
	/// <summary>
	/// The texts and the numbered places of a format string in their order.
	/// </summary>
	/// <returns>For each part either a text, or a number with what stands behind it. Null if the format string is not valid.</returns>
	public static List<(string? Literal, int Number, string Format)>? Parse(string text)
	{
		List<(string?, int, string)> result = [];
		int start = 0;
		string literal = "";
		for (int i = 0; i < text.Length; i++)
		{
			if (text[i] is not ('{' or '}'))
			{
				continue;
			}
			literal += text[start..i];
			if (i + 1 < text.Length && text[i + 1] == text[i])
			{
				literal += text[i];
				start = ++i + 1;
				continue;
			}
			int end = text.IndexOf('}', i);
			int digits = i + 1;
			while (digits < text.Length && char.IsAsciiDigit(text[digits]))
			{
				digits++;
			}
			if (text[i] == '}' || end < 0 || !int.TryParse(text.AsSpan(i + 1, digits - i - 1), out int number) || text.IndexOf('{', i + 1, end - i - 1) >= 0)
			{
				return null;
			}
			result.Add((literal, 0, ""));
			result.Add((null, number, text[digits..end]));
			literal = "";
			i = end;
			start = end + 1;
		}
		result.Add((literal + text[start..], 0, ""));
		return result;
	}
}
