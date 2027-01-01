namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The names of the reasons in the format.
/// </summary>
public static class TextProblems
{
	/// <summary>
	/// Gets the name that the page knows.
	/// </summary>
	/// <param name="problem">The reason.</param>
	/// <returns>The name, or null when there is no problem.</returns>
	public static string? GetName(TextProblem problem)
	{
		return problem switch
		{
			TextProblem.None => null,
			TextProblem.Script => "script",
			TextProblem.Font => "font",
			TextProblem.Picture => "picture",
			TextProblem.Letters => "letters",
			TextProblem.Rectangle => "rectangle",
			TextProblem.Limit => "limit",
			TextProblem.Unsupported => "unsupported",
			_ => "damaged",
		};
	}
}
